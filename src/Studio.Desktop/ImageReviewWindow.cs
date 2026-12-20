using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Studio.Core;

namespace Studio.Desktop;

internal sealed class ImageReviewWindow : StudioWindow
{
    private readonly string root;
    private readonly BitmapSource initial;
    private BitmapSource basis;
    private readonly Image image = new() { Stretch = Stretch.Uniform };
    private readonly Image candidate = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private readonly Slider compare = new() { Minimum = 0, Maximum = 100, Value = 100, IsEnabled = false };
    private readonly Canvas overlay = new() { IsHitTestVisible = false };
    private readonly ListBox comments = new() { Height = 150, DisplayMemberPath = nameof(ImageComment.Instruction) };
    private readonly ComboBox tool = new() { ItemsSource = new[] { "Pin", "Rectangle", "Polygon" }, SelectedIndex = 1, Width = 125 };
    private readonly TextBox instruction = new() { MaxLength = 2000, Height = 84, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox tone = new() { ItemsSource = new[] { "Highlights", "Shadows", "Brightness", "Temperature" }, SelectedIndex = 0 };
    private readonly Slider amount = new() { Minimum = -100, Maximum = 100, Value = -30, IsSnapToTickEnabled = true, TickFrequency = 1 };
    private readonly CheckBox showDraft = new() { Content = "Show draft" };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly List<ReviewPoint> points = [];
    private ReviewPoint? start;
    private ReviewPoint? end;
    private bool working;
    private CancellationTokenSource? request;
    private ImageComment? Selected => comments.SelectedItem as ImageComment;

    internal ImageReviewWindow(string root, BitmapSource initial)
    {
        this.root = root;
        this.initial = basis = initial;
        Title = "Comment & Refine";
        Width = 1180; Height = 790; MinWidth = 800; MinHeight = 600;
        var layout = new DockPanel { Margin = new Thickness(16) };
        Content = layout;
        var panel = new StackPanel { Width = 305, Margin = new Thickness(0, 0, 14, 0) };
        var inspector = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        DockPanel.SetDock(inspector, Dock.Left);
        layout.Children.Add(inspector);
        panel.Children.Add(new Label { Content = "Comments", Target = comments });
        panel.Children.Add(comments);
        Button("New on editor image", () => { ClearSelection(initial); return Task.CompletedTask; });
        panel.Children.Add(new Label { Content = "Mark a point or area", Target = tool });
        panel.Children.Add(tool);
        panel.Children.Add(new TextBlock { Text = "Pin: click · Rectangle: drag · Polygon: click corners, then save", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new Label { Content = "What should change?", Target = instruction });
        panel.Children.Add(instruction);
        Button("Save comment", () =>
        {
            if (Selected != null) throw new InvalidOperationException("Choose New before adding another comment.");
            var comment = ImageReview.Add(root, ReviewPatch.Encode(basis), Shape, points.ToArray(), instruction.Text);
            Reload(comment.Id);
            status.Text = "Comment saved with its image version.";
            return Task.CompletedTask;
        });
        panel.Children.Add(new Label { Content = "Local tone adjustment", Target = tone });
        panel.Children.Add(tone);
        var value = new TextBlock { Text = "-30" };
        panel.Children.Add(value);
        panel.Children.Add(amount);
        amount.ValueChanged += (_, _) => value.Text = amount.Value.ToString("0");
        Button("Create tone draft", CreateDraft);
        Button("Create AI draft", CreateAiDraft);
        panel.Children.Add(showDraft);
        panel.Children.Add(new Label { Content = "Before / after split", Target = compare });
        panel.Children.Add(compare);
        compare.ValueChanged += (_, _) => UpdateSplit();
        Button("Accept draft", () =>
        {
            var current = Selected ?? throw new InvalidOperationException("Select a comment first.");
            Reload(ImageReview.Accept(root, current).Id);
            status.Text = "Accepted. Use this version as a new base or export its PNG.";
            return Task.CompletedTask;
        });
        Button("New on accepted draft", () =>
        {
            ClearSelection(Decode(AcceptedDraft()));
            return Task.CompletedTask;
        });
        Button("Export accepted PNG", () =>
        {
            var asset = AcceptedDraft();
            var dialog = new SaveFileDialog { Filter = "PNG image|*.png", DefaultExt = ".png", FileName = "refined.png", InitialDirectory = Path.GetFullPath(root) };
            if (dialog.ShowDialog(this) == true)
            {
                File.Copy(ProjectStore.Resolve(root, asset.Path), dialog.FileName, overwrite: true);
                status.Text = "Accepted image exported: " + dialog.FileName;
            }
            return Task.CompletedTask;
        });
        Button("Send accepted draft to Revit", () =>
        {
            var asset = AcceptedDraft();
            var dialog = new RevitNameDialog(this, ProjectStore.Load(root).Name, "Refine");
            if (dialog.ShowDialog() != true) return Task.CompletedTask;
            var comment = Selected!;
            var naming = new RevitImageNaming("Refine", dialog.IncludeDate, RunId: comment.RunId,
                ParentRunId: AiHistory.Load(root).OriginRunId, Model: comment.Model);
            var folder = RevitReturn.Enqueue(root, asset.Path, dialog.Label, naming: naming);
            status.Text = $"Queued for Revit · {RevitReturn.ViewName(RevitReturn.Load(folder))} · Saved in {Path.GetDirectoryName(folder)}";
            return Task.CompletedTask;
        });
        panel.Children.Add(status);

        showDraft.IsEnabled = false;
        image.Source = initial;
        var surface = new Grid { Background = Brushes.Transparent };
        surface.Children.Add(image);
        surface.Children.Add(candidate);
        surface.Children.Add(overlay);
        layout.Children.Add(new ZoomViewport(surface));
        image.SizeChanged += (_, _) => { Draw(); UpdateSplit(); };
        image.MouseLeftButtonDown += BeginArea;
        image.MouseMove += (_, e) =>
        {
            if (start != null)
            {
                end = Pixel(e.GetPosition(image));
                Draw();
            }
        };
        image.MouseLeftButtonUp += (_, e) =>
        {
            if (start is not { } from) return;
            points.Clear();
            points.Add(from);
            points.Add(Pixel(e.GetPosition(image)));
            start = end = null;
            image.ReleaseMouseCapture();
            Draw();
        };
        image.LostMouseCapture += (_, _) => { start = end = null; Draw(); };
        tool.SelectionChanged += (_, _) => { if (Selected == null) { points.Clear(); Draw(); } };
        comments.SelectionChanged += (_, _) => SelectComment();
        showDraft.Checked += (_, _) => ShowImage();
        showDraft.Unchecked += (_, _) => ShowImage();
        Closing += (_, e) => { if (working) { request?.Cancel(); e.Cancel = true; } };
        Reload();

        void Button(string label, Func<Task> action)
        {
            var button = new Button { Content = label, Margin = new Thickness(0, 4, 0, 4) };
            panel.Children.Add(button);
            button.Click += async (_, _) =>
            {
                if (working) return;
                working = true;
                layout.IsEnabled = false;
                try { await action(); }
                catch (OperationCanceledException) { status.Text = "Refinement cancelled."; }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
                    or InvalidOperationException or NotSupportedException or ArgumentException or System.Net.Http.HttpRequestException
                    or System.Text.Json.JsonException or System.ComponentModel.Win32Exception or KeyNotFoundException or FormatException)
                { status.Text = error is ArgumentException ? "Check the marked area and image." : error is System.Net.Http.HttpRequestException or System.ComponentModel.Win32Exception or FormatException ? "Could not verify the OpenRouter key or connection." : error.Message; }
                finally { layout.IsEnabled = true; working = false; }
            };
        }
    }

    private string Shape => (string)tool.SelectedItem;

    private void Reload(string? id = null)
    {
        var items = ImageReview.Load(root).Reverse().ToArray();
        comments.ItemsSource = items;
        comments.SelectedItem = items.FirstOrDefault(c => c.Id == id);
    }

    private void SelectComment()
    {
        if (Selected is not { } item) return;
        try
        {
            basis = Decode(item.Basis);
            instruction.Text = item.Instruction;
            instruction.IsReadOnly = true;
            tool.SelectedItem = item.Shape;
            tool.IsEnabled = false;
            showDraft.IsChecked = item.Draft != null;
            showDraft.IsEnabled = item.Draft != null;
            status.Text = item.Accepted ? "Accepted version" : item.Draft != null ? "Draft awaiting review" : "Saved comment";
            ShowImage();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        { status.Text = "Could not open the saved review image."; }
    }

    private void ClearSelection(BitmapSource newBasis)
    {
        comments.SelectedIndex = -1;
        basis = newBasis;
        points.Clear();
        instruction.Clear();
        instruction.IsReadOnly = false;
        tool.IsEnabled = true;
        showDraft.IsChecked = false;
        showDraft.IsEnabled = false;
        status.Text = "Mark a point or area on this image.";
        ShowImage();
    }

    private void ShowImage()
    {
        image.Source = basis;
        candidate.Source = showDraft.IsChecked == true && Selected?.Draft is { } draft ? Decode(draft) : null;
        compare.IsEnabled = candidate.Source != null;
        UpdateSplit();
        Draw();
    }

    private void UpdateSplit()
    {
        var bounds = Bounds();
        candidate.Clip = new RectangleGeometry(new Rect(bounds.Left, bounds.Top, bounds.Width * compare.Value / 100, bounds.Height));
    }

    private async Task CreateDraft()
    {
        var item = Selected ?? throw new InvalidOperationException("Select a saved comment first.");
        if (item.Accepted) throw new InvalidOperationException("Start a new comment to work from an accepted image.");
        var source = new FormatConvertedBitmap(basis, PixelFormats.Bgra32, null, 0);
        int width = source.PixelWidth, height = source.PixelHeight;
        var pixels = new byte[width * height * 4];
        source.CopyPixels(pixels, width * 4, 0);
        int change = (int)amount.Value;
        var adjustment = tone.SelectedItem switch
        {
            "Highlights" => new ImageAdjustment(Highlights: change),
            "Shadows" => new ImageAdjustment(Shadows: change),
            "Temperature" => new ImageAdjustment(Temperature: change),
            _ => new ImageAdjustment(Brightness: change)
        };
        status.Text = "Preparing tone draft…";
        var saved = await Task.Run(() =>
        {
            var edited = ImageReview.ApplyTone(pixels, width, height, item, adjustment);
            var draft = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, edited, width * 4);
            return ImageReview.SaveDraft(root, item, ReviewPatch.Encode(draft));
        });
        Reload(saved.Id);
        status.Text = "Compare with the base using Show draft, then accept if the edit works.";
    }

    private Studio.Contracts.ImageAsset AcceptedDraft() => Selected is { Accepted: true, Draft: { } draft }
        ? draft : throw new InvalidOperationException("Select an accepted draft first.");

    private BitmapSource Decode(Studio.Contracts.ImageAsset asset) => PresentationRenderer.Decode(ProjectStore.Resolve(root, asset.Path));

    private async Task CreateAiDraft()
    {
        var item = Selected ?? throw new InvalidOperationException("Select a saved comment first.");
        if (item.Accepted) throw new InvalidOperationException("Start a new comment to work from an accepted image.");
        var patch = new ReviewPatch(basis, item);
        var model = AiOptions.Get("bytedance-seed/seedream-5-0-flash");
        using var http = new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromMinutes(3) };
        using var stop = new CancellationTokenSource();
        request = stop;
        try
        {
            var key = StudioKey.ForCurrentUser.Load();
            if (!StudioKey.IsValidInput(key)) throw new InvalidOperationException("Configure an OpenRouter key first.");
            var client = new OpenRouterImageClient(http, model.Id);
            status.Text = "Checking AI crop price…";
            var estimate = await client.Estimate(stop.Token);
            if (estimate > .20m) throw new InvalidOperationException("This crop exceeds the $0.20 planning limit.");
            if (MessageBox.Show(this, $"Send one {patch.Width} × {patch.Height} crop with surrounding context and your comment to OpenRouter via {model.Label}? Estimated ${estimate:0.####}.",
                "Confirm AI refinement", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            { status.Text = "AI request not sent."; return; }
            status.Text = "Waiting for the AI crop. Close the window to request cancellation.";
            var source = new FormatConvertedBitmap(basis, PixelFormats.Bgra32, null, 0);
            int width = source.PixelWidth, height = source.PixelHeight;
            var original = ReviewPatch.ReadPixels(source);
            var saved = await Task.Run(async () =>
            {
                var (region, run) = await patch.RenderAsync(client, key, item.Instruction, estimate, stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                var pixels = ImageReview.ApplyPatch(original, width, height, item, region);
                var draft = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
                return ImageReview.SaveDraft(root, item, ReviewPatch.Encode(draft), run);
            });
            Reload(saved.Id);
            status.Text = "AI draft ready for review. Toggle Show draft to compare the mask edges.";
        }
        finally { request = null; }
    }

    private Rect Bounds()
    {
        var scale = Math.Min(image.ActualWidth / basis.PixelWidth, image.ActualHeight / basis.PixelHeight);
        double w = basis.PixelWidth * scale, h = basis.PixelHeight * scale;
        return new((image.ActualWidth - w) / 2, (image.ActualHeight - h) / 2, w, h);
    }

    private ReviewPoint Pixel(Point position)
    {
        var bounds = Bounds();
        return new(Math.Clamp((int)Math.Round((position.X-bounds.Left) / bounds.Width * basis.PixelWidth), 0, basis.PixelWidth),
            Math.Clamp((int)Math.Round((position.Y-bounds.Top) / bounds.Height * basis.PixelHeight), 0, basis.PixelHeight));
    }

    private void BeginArea(object sender, MouseButtonEventArgs e)
    {
        var position = e.GetPosition(image);
        var bounds = Bounds();
        if (Selected != null || bounds.Width == 0 || !bounds.Contains(position)) return;
        var point = Pixel(position);
        if (Shape == "Rectangle")
        {
            start = end = point;
            image.CaptureMouse();
        }
        else
        {
            if (Shape == "Pin") points.Clear();
            if (points.Count < 128) points.Add(point);
        }
        e.Handled = true;
        Draw();
    }

    private void Draw()
    {
        overlay.Children.Clear();
        var bounds = Bounds();
        if (bounds.Width <= 0) return;
        var markers = Selected?.Points ?? (start is { } a && end is { } b ? [a, b] : points.ToArray());
        var coordinates = markers.Select(p => new Point(bounds.Left + p.X * bounds.Width / basis.PixelWidth,
            bounds.Top + p.Y * bounds.Height / basis.PixelHeight)).ToArray();
        if (coordinates.Length == 0) return;
        if (coordinates.Length == 2 && Shape == "Rectangle")
        {
            var rect = new Rect(coordinates[0], coordinates[1]);
            var outline = new System.Windows.Shapes.Rectangle { Width = rect.Width, Height = rect.Height, Stroke = Brushes.Turquoise, StrokeThickness = 2 };
            Canvas.SetLeft(outline, rect.Left); Canvas.SetTop(outline, rect.Top);
            overlay.Children.Add(outline);
            return;
        }
        if (coordinates.Length >= 2)
            overlay.Children.Add(new System.Windows.Shapes.Polygon { Points = new PointCollection(coordinates), Stroke = Brushes.Turquoise, StrokeThickness = 2 });
        foreach (var coordinate in coordinates)
        {
            var mark = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = Brushes.Turquoise, Stroke = Brushes.Black };
            Canvas.SetLeft(mark, coordinate.X - 4.5); Canvas.SetTop(mark, coordinate.Y - 4.5);
            overlay.Children.Add(mark);
        }
    }
}
