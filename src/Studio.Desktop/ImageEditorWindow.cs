using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Studio.Core;

namespace Studio.Desktop;

public sealed class ImageEditorWindow : StudioWindow
{
    private readonly string root;
    private ImageEditDocument document;
    private readonly byte[] pixels;
    private byte[] editedPixels = [];
    private readonly int pixelWidth, pixelHeight;
    private readonly Image preview = new() { Stretch = Stretch.Uniform };
    private readonly TextBox brightness = new() { Text = "0", Width = 45, Margin = new Thickness(8, 0, 8, 0) };
    private readonly TextBox contrast = new() { Name="ContrastInput",Text="0",Width=45,Margin=new Thickness(8,0,8,0) };
    private readonly TextBox saturation = new() { Name="SaturationInput",Text="0",Width=45,Margin=new Thickness(8,0,8,0) };
    private readonly ComboBox effect = new() { ItemsSource=new[] { "none", "pixelate", "cover" }, SelectedIndex=0,Width=110 };
    private readonly TextBox pixelSize = new() { Text="12",Width=45,Margin=new Thickness(8,0,8,0) };
    private readonly CheckBox original = new() { Content="Show original",Margin=new Thickness(10,0,10,0) };
    private readonly ZoomViewport viewport;
    private readonly ComboBox look = new() { Name="ToneLook", ItemsSource=new[] { "Natural", "Grayscale", "Sepia", "Cyanotype", "Warm film" }, Width=125 };
    private readonly TextBox temperature = ToneInput();
    private readonly TextBox shadows = ToneInput();
    private readonly TextBox highlights = ToneInput();
    private static TextBox ToneInput() => new() { Text="0", Width=45, Margin=new Thickness(8,0,8,0) };
    private readonly CheckBox drawMask = new() { Content = "Draw rectangle mask", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
    private readonly StackPanel controls = new();
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock maskLabel = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly Canvas overlay = new() { IsHitTestVisible = false };
    private readonly System.Windows.Shapes.Rectangle selection = new() { Stroke = Brushes.Orange, StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(35, 255, 180, 0)) };
    private Point? dragStart;
    private bool busy, syncingTone;
    private ImageAdjustment? requestedTone;
    private ImageEditDocument? gestureBase;
    private Task liveWork = Task.CompletedTask;
    private readonly ComboBox presets = new() { Margin = new Thickness(0, 0, 0, 6), DisplayMemberPath = "Label" };
    private readonly TextBox presetName = new() { Text = "My local style", MaxLength = 100, Margin = new Thickness(0, 0, 0, 6) };

    public ImageEditorWindow(string projectRoot)
    {
        root = projectRoot;
        document = ImageEdits.Load(root);
        var project = ProjectStore.Load(root);
        var bitmap = new BitmapImage(); bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(ProjectStore.Resolve(root, project.Source.Path)); bitmap.EndInit();
        var source = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        pixelWidth = source.PixelWidth; pixelHeight = source.PixelHeight;
        pixels = new byte[pixelWidth * pixelHeight * 4]; source.CopyPixels(pixels, pixelWidth * 4, 0);
        Title = "Local image editor — " + project.Name;
        Width = 1380; Height = 920; MinWidth = 1000; MinHeight = 720;
        var tabs=new TabControl { Margin=new Thickness(12) };
        var toneTab=new TabItem { Header="Image adjustments" }; var objectsTab=new TabItem { Header="Objects & markup" };
        tabs.Items.Add(toneTab); tabs.Items.Add(objectsTab);Content=tabs;
        tabs.SelectionChanged += async (_,e)=>
        {
            if(e.Source!=tabs) return;
            // Rebuild on entering: latest saved pixel recipe and board layers are shared by both workspaces.
            if(objectsTab.IsSelected)
            {
                await liveWork;
                if (!objectsTab.IsSelected) return;
                if(busy) { toneTab.IsSelected=true;return; }
                try { objectsTab.Content=new PresentationWorkspace(root); }
                catch { objectsTab.Content=new TextBlock { Text="Cannot load markup. Check saved layers and assets.",Margin=new Thickness(20) }; }
            }
            else objectsTab.Content=null;
        };
        var layout = new DockPanel { Margin = new Thickness(8), Background = (Brush?)TryFindResource("StudioBackground") ?? Brushes.White }; toneTab.Content = layout;
        var tone = new StackPanel();
        var history = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        AddButton(history, "Undo", async () => await Commit(ImageEdits.Undo(document)), compact:true);
        AddButton(history, "Redo", async () => await Commit(ImageEdits.Redo(document)), compact:true);
        AddButton(history, "Reset", async () => await Commit(ImageEdits.Apply(document, new())), compact:true);
        tone.Children.Add(history);
        var lookBar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        lookBar.Children.Add(new TextBlock { Text="Look", VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,8,0) });
        look.HorizontalAlignment = HorizontalAlignment.Stretch;
        look.Width = double.NaN;
        lookBar.Children.Add(look); tone.Children.Add(lookBar);
        var bar = new StackPanel(); tone.Children.Add(bar);
        bar.Children.Add(ToneField("Brightness",brightness)); bar.Children.Add(ToneField("Shadows",shadows));
        bar.Children.Add(ToneField("Highlights",highlights)); bar.Children.Add(ToneField("Contrast",contrast));
        var saturationControl = ToneField("Saturation",saturation);
        var temperatureControl = ToneField("Temperature",temperature);
        bar.Children.Add(saturationControl); bar.Children.Add(temperatureControl);
        look.SelectionChanged += (_, _) => saturationControl.IsEnabled = temperatureControl.IsEnabled = !Equals(look.SelectedItem,"Grayscale");
        controls.Children.Add(PanelSection("EDIT / TONE", "EditAccent", tone, expanded: true));

        var maskPanel = new StackPanel();
        drawMask.Margin = new Thickness(0, 0, 0, 6);
        maskPanel.Children.Add(drawMask);
        var maskButtons = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        AddButton(maskButtons, "Invert mask", async () =>
        {
            if (Current.Region is { } region) await Commit(ImageEdits.Apply(document, Current with { Region = region with { Inverted = !region.Inverted } }));
        }, compact: true);
        AddButton(maskButtons, "Clear mask", async () => await Commit(ImageEdits.Apply(document, Current with { Region = null,RegionEffect="none" })), compact: true);
        maskPanel.Children.Add(maskButtons);
        var effectRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        effectRow.Children.Add(new TextBlock { Text="Region effect",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0) });
        effectRow.Children.Add(effect);
        effectRow.Children.Add(new TextBlock { Text="Block px",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0) });
        effectRow.Children.Add(pixelSize);
        maskPanel.Children.Add(effectRow);
        maskPanel.Children.Add(maskLabel);
        controls.Children.Add(PanelSection("SELECTION / MASK", "EditAccent", maskPanel, expanded: true));

        var presetPanel = new StackPanel();
        presetPanel.Children.Add(new TextBlock { Text = "Saved presets", Margin = new Thickness(0, 0, 0, 4) });
        presetPanel.Children.Add(presets);
        presetPanel.Children.Add(new TextBlock { Text = "Preset name", Margin = new Thickness(0, 2, 0, 4) });
        presetPanel.Children.Add(presetName);
        var presetButtons = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        AddButton(presetButtons, "Save copy", () => SavePreset(false), compact: true);
        AddButton(presetButtons, "New revision", () => SavePreset(true), compact: true);
        AddButton(presetButtons, "Use preset", async () => { if (presets.SelectedItem is LocalPreset p) await Commit(ImageEdits.Apply(document, LocalPresets.Apply(p, Current))); }, compact: true);
        AddButton(presetButtons, "Import preset", ImportPreset, compact: true);
        AddButton(presetButtons, "Export preset", ExportPreset, compact: true);
        presetPanel.Children.Add(presetButtons);
        controls.Children.Add(PanelSection("PRESET LIBRARY", "ProjectAccent", presetPanel, expanded: true));

        controls.Children.Add(new Border
        {
            Background = (Brush?)TryFindResource("StudioSurface") ?? Brushes.DimGray,
            CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 8),
            Child = new Expander { Header = "Export size · pixels / ratio", Content = new OutputSizeControl(root), Foreground = (Brush?)TryFindResource("StudioText") ?? Brushes.White }
        });
        presets.SelectionChanged += (_, _) => { if (presets.SelectedItem is LocalPreset p) presetName.Text = p.Name; };
        RefreshPresets();

        var canvas = new Grid(); canvas.Children.Add(preview); canvas.Children.Add(overlay); overlay.Children.Add(selection);
        viewport = new ZoomViewport(canvas);

        var toolsColumn = new ColumnDefinition { Width = new GridLength(320), MinWidth = 240, MaxWidth = 560 };
        var splitterColumn = new ColumnDefinition { Width = new GridLength(8) };
        var savedPanelWidth = toolsColumn.Width;
        var panelCollapsed = false;

        var viewBar = new WrapPanel();
        var toggleTools = new Button { Content = "Hide tools", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        ActionVisual.Apply(toggleTools, "Project", "M2,3 L16,3 M2,9 L16,9 M2,15 L16,15");
        viewBar.Children.Add(toggleTools);
        viewBar.Children.Add(original);
        AddButton(viewBar, "Fit view", () => viewport.Fit());
        AddButton(viewBar, "Comment & Refine", () =>
        {
            try
            {
                var review = new ImageReviewWindow(root, (BitmapSource)preview.Source) { Owner = this };
                review.ShowDialog();
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            { status.Text = "Could not open the review. Check project files and access."; }
        });
        viewBar.Children.Add(new TextBlock { Text="Ctrl+wheel zoom · middle-drag pan",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,0,0) });
        var toolbar = new DockPanel { Margin = new Thickness(0,0,0,8) };
        var output = new WrapPanel();
        AddButton(output, "Export image", Export);
        DockPanel.SetDock(output, Dock.Right); toolbar.Children.Add(output);
        toolbar.Children.Add(viewBar);
        DockPanel.SetDock(toolbar, Dock.Top); layout.Children.Add(toolbar);
        DockPanel.SetDock(status, Dock.Bottom); layout.Children.Add(status);

        var workspace = new Grid();
        workspace.ColumnDefinitions.Add(toolsColumn);
        workspace.ColumnDefinitions.Add(splitterColumn);
        workspace.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 300 });
        layout.Children.Add(workspace);

        var tools = new ScrollViewer
        {
            Content = controls,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 6, 0)
        };
        Grid.SetColumn(tools, 0); workspace.Children.Add(tools);

        var splitter = new GridSplitter
        {
            Width = 8, HorizontalAlignment = HorizontalAlignment.Stretch,
            ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            Background = (Brush?)TryFindResource("StudioSurface") ?? Brushes.DimGray,
            ToolTip = "Drag to resize the adjustments panel"
        };
        Grid.SetColumn(splitter, 1); workspace.Children.Add(splitter);
        Grid.SetColumn(viewport, 2); workspace.Children.Add(viewport);

        toggleTools.Click += (_, _) =>
        {
            panelCollapsed = !panelCollapsed;
            if (panelCollapsed)
            {
                if (toolsColumn.Width.Value > 0) savedPanelWidth = toolsColumn.Width;
                toolsColumn.MinWidth = 0;
                toolsColumn.Width = new GridLength(0);
                splitterColumn.Width = new GridLength(0);
                tools.Visibility = splitter.Visibility = Visibility.Collapsed;
                toggleTools.Content = "Show tools";
            }
            else
            {
                tools.Visibility = splitter.Visibility = Visibility.Visible;
                toolsColumn.MinWidth = 240;
                toolsColumn.Width = savedPanelWidth;
                splitterColumn.Width = new GridLength(8);
                toggleTools.Content = "Hide tools";
            }
        };
        original.Checked += (_,_)=>ShowPixels(pixels);
        original.Unchecked += (_,_)=>ShowPixels(editedPixels);
        PreviewKeyDown += async (_,e)=>
        {
            if(!toneTab.IsSelected) return;
            if(e.Key==Key.Escape && dragStart != null) { dragStart=null;preview.ReleaseMouseCapture();DrawRegion();e.Handled=true;return; }
            if(e.OriginalSource is TextBoxBase or ComboBox or ComboBoxItem || busy || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
            if(e.Key is Key.Z or Key.Y) { e.Handled=true; await liveWork; await Commit(e.Key==Key.Z ? ImageEdits.Undo(document) : ImageEdits.Redo(document)); }
        };
        preview.LostMouseCapture += (_,_)=> { if(dragStart != null) { dragStart=null; DrawRegion(); } };
        preview.MouseLeftButtonDown += BeginMask;
        preview.MouseMove += MoveMask;
        preview.MouseLeftButtonUp += EndMask;
        preview.SizeChanged += (_, _) => DrawRegion();
        Closing += async (_, e) => { if (!liveWork.IsCompleted) { e.Cancel = true; await liveWork; await Dispatcher.InvokeAsync(Close); return; } if (busy) { e.Cancel = true; status.Text = "Finishing edit; close again after it saves."; } };
        editedPixels=ImageEdits.Render(pixels, pixelWidth, pixelHeight, Current); ShowPixels(editedPixels);
        SyncControls();
        foreach (var input in new[] { brightness, contrast, saturation, temperature, shadows, highlights, pixelSize })
            input.TextChanged += (_, _) => RequestTone();
        look.SelectionChanged += (_, _) => RequestTone();
        effect.SelectionChanged += (_, _) => RequestTone();
        controls.AddHandler(Mouse.GotMouseCaptureEvent, new MouseEventHandler((_, _) => gestureBase ??= document), true);
        controls.AddHandler(Mouse.LostMouseCaptureEvent, new MouseEventHandler((_, _) => gestureBase = null), true);
        status.Text = $"Ready · Adjustments save automatically in {Path.GetFullPath(root)}";
    }

    private UIElement PanelSection(string title, string accentKey, UIElement content, bool expanded)
    {
        var header = new TextBlock
        {
            Text = title,
            Foreground = (Brush?)TryFindResource(accentKey) ?? Brushes.DeepSkyBlue,
            FontSize = 11, FontWeight = FontWeights.SemiBold
        };
        var body = new ContentPresenter { Content = content, Margin = new Thickness(0, 8, 0, 0) };
        return new Border
        {
            Background = (Brush?)TryFindResource("StudioSurface") ?? Brushes.DimGray,
            CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 8),
            Child = new Expander { Header = header, Content = body, IsExpanded = expanded }
        };
    }

    private static UIElement ToneField(string label,TextBox input)
    {
        var group=new StackPanel { Margin=new Thickness(0,0,0,8) };group.Children.Add(new TextBlock { Text=label });
        var row=new DockPanel(); group.Children.Add(row); DockPanel.SetDock(input, Dock.Right); row.Children.Add(input);
        var slider=new Slider { Name=label+"Slider",Minimum=-100,Maximum=100,TickFrequency=1,IsSnapToTickEnabled=true,VerticalAlignment=VerticalAlignment.Center };row.Children.Add(slider);
        bool sync=false;
        slider.ValueChanged += (_,_)=> { if(sync) return;sync=true;input.Text=((int)slider.Value).ToString();sync=false; };
        input.TextChanged += (_,_)=> { if(!sync && int.TryParse(input.Text,out var n) && n is >= -100 and <=100) { sync=true;slider.Value=n;sync=false; } };
        return group;
    }
    private ImageAdjustment Current => document.States[document.Cursor];
    private void RefreshPresets(LocalPreset? selected = null)
    {
        var entries = LocalPresets.Load(root).Presets.Reverse().ToArray();
        presets.ItemsSource = entries;
        presets.SelectedItem = entries.FirstOrDefault(p => p.Id == selected?.Id && p.Revision == selected.Revision) ?? entries.FirstOrDefault();
    }
    private void SavePreset(bool revise)
    {
        try
        {
            if (revise && presets.SelectedItem is not LocalPreset) { status.Text = "Select a preset to create its next revision."; return; }
            var saved = LocalPresets.Save(root, presetName.Text, Current, revise ? ((LocalPreset)presets.SelectedItem).Id : null);
            RefreshPresets(saved); status.Text = "Saved applied tone settings; presets keep the destination image's mask.";
        }
        catch { status.Text = "Preset could not be saved. Check name, library limit and project permissions."; }
    }
    private void ImportPreset()
    {
        var dialog = new OpenFileDialog { Filter = "Local tone preset|*.arpreset" };
        if (dialog.ShowDialog(this) != true) return;
        try { RefreshPresets(LocalPresets.Import(root, dialog.FileName)); status.Text = "Preset imported as a new copy. Choose Use preset to apply it."; }
        catch { status.Text = "Unsupported or invalid preset. This build accepts local-tone bundles only."; }
    }
    private void ExportPreset()
    {
        if (presets.SelectedItem is not LocalPreset preset) { status.Text = "Save or select a preset first."; return; }
        var dialog = new SaveFileDialog { Filter = "Local tone preset|*.arpreset", FileName = "Studio-style.arpreset", DefaultExt = ".arpreset" };
        if (dialog.ShowDialog(this) != true) return;
        try { LocalPresets.Export(preset, dialog.FileName); status.Text = "Preset exported: " + dialog.FileName; }
        catch { status.Text = "Export failed. Choose a new filename and writable folder."; }
    }
    private void AddButton(Panel panel, string text, Action action, bool compact = false)
    {
        var button = new Button { Content = text, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6) };
        button.VerticalAlignment = VerticalAlignment.Center;
        if (compact) button.Padding = new Thickness(6, 2, 6, 2);
        var group = text.StartsWith("Export") ? "Export" : text is "Save copy" or "New revision" or "Import preset" ? "Project" : "Edit";
        ActionVisual.Apply(button,group,group == "Export" ? ActionVisual.Export : group == "Project" ? ActionVisual.Save : text == "Undo" ? ActionVisual.Undo : text == "Redo" ? ActionVisual.Redo : text == "Reset" ? "M3,7 A7,7 0 1 1 3,12 M2,2 L2,8 8,8" : ActionVisual.Edit);
        button.Click += async (_, _) => { await liveWork; action(); }; panel.Children.Add(button);
    }

    private void RequestTone()
    {
        if (syncingTone || busy) return;
        if (!int.TryParse(temperature.Text, out var warmth) || warmth is < -100 or > 100 ||
            !int.TryParse(shadows.Text, out var darks) || darks is < -100 or > 100 ||
            !int.TryParse(highlights.Text, out var lights) || lights is < -100 or > 100 ||
            !int.TryParse(brightness.Text, out var value) || value is < -100 or > 100 || !int.TryParse(contrast.Text,out var c) || c is < -100 or > 100 || !int.TryParse(saturation.Text,out var s) || s is < -100 or > 100 || !int.TryParse(pixelSize.Text,out var block) || block is < 2 or > 100)
        { status.Text="Tone fields: −100…100. Pixel blocks: 2…100 px."; return; }
        var regionEffect=(string)effect.SelectedItem;
        pixelSize.IsEnabled = regionEffect == "pixelate";
        if(regionEffect != "none" && Current.Region == null) { status.Text="Draw a rectangle mask before applying a region effect."; return; }
        requestedTone = Current with { Brightness = value, Grayscale = Equals(look.SelectedItem, "Grayscale"), Contrast = c,
            Look = Equals(look.SelectedItem, "Grayscale") ? "Natural" : (string)look.SelectedItem,
            Temperature = warmth, Shadows = darks, Highlights = lights,
            Saturation = s, RegionEffect = regionEffect, PixelSize = block };
        requestedBase = gestureBase ?? document;
        original.IsChecked = false;
        if (liveWork.IsCompleted) liveWork = RenderRequestedTone();
    }

    private ImageEditDocument? requestedBase;

    private async Task RenderRequestedTone()
    {
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        while (requestedTone is { } adjustment)
        {
            var baseline = requestedBase!;
            requestedTone = null;
            try
            {
                var pixelsOut = await Task.Run(() => ImageEdits.Render(pixels, pixelWidth, pixelHeight, adjustment));
                if (requestedTone != null)
                {
                    if (original.IsChecked != true) ShowPixels(pixelsOut);
                    continue;
                }
                var next = ImageEdits.Apply(baseline, adjustment);
                ImageEdits.Save(root, next);
                document = next;
                editedPixels = pixelsOut;
                if (original.IsChecked != true) ShowPixels(pixelsOut);
                status.Text = $"Saved · revision {document.Cursor + 1}/{document.States.Length}";
            }
            catch
            {
                SyncControls();
                status.Text = "Could not save the adjustment. Check project access.";
            }
        }
    }

    private async Task Commit(ImageEditDocument next)
    {
        if (busy) return;
        original.IsChecked=false;
        busy = true; controls.IsEnabled = false; preview.IsEnabled = false;
        status.Text = "Applying local edit…";
        try
        {
            var result = await Task.Run(() =>
            {
                var rendered = ImageEdits.Render(pixels, pixelWidth, pixelHeight, next.States[next.Cursor]);
                ImageEdits.Save(root, next);
                return rendered;
            });
            document = next; editedPixels=result; ShowPixels(result); SyncControls();
            status.Text = $"Saved • revision {document.Cursor + 1}/{document.States.Length} • original unchanged";
        }
        catch { status.Text = "Edit could not be saved. Check the project lock and permissions; previous saved edit retained."; }
        finally { busy = false; controls.IsEnabled = true; preview.IsEnabled = true; }
    }

    private void ShowPixels(byte[] data)
    {
        var image = BitmapSource.Create(pixelWidth, pixelHeight, 96, 96, PixelFormats.Bgra32, null, data, pixelWidth * 4);
        image.Freeze(); preview.Source = image;
    }
    private void SyncControls()
    {
        syncingTone = true;
        brightness.Text = Current.Brightness.ToString(); look.SelectedItem = Current.Grayscale ? "Grayscale" : Current.Look;
        temperature.Text = Current.Temperature.ToString(); shadows.Text = Current.Shadows.ToString(); highlights.Text = Current.Highlights.ToString();
        contrast.Text=Current.Contrast.ToString(); saturation.Text=Current.Saturation.ToString(); effect.SelectedItem=Current.RegionEffect; pixelSize.Text=Current.PixelSize.ToString();
        syncingTone = false;
        effect.IsEnabled = Current.Region != null;
        pixelSize.IsEnabled = Current.Region != null && (string)effect.SelectedItem == "pixelate";
        maskLabel.Text = Current.Region is { } r ? $"Mask: ({r.X}, {r.Y}) {r.Width} × {r.Height} px • {(r.Inverted ? "outside" : "inside")} is editable. Originals remain in the project; share flattened PNG for redaction." : "Whole image • draw a rectangle to protect pixels outside it";
        DrawRegion();
    }

    private Rect ImageBounds()
    {
        double scale = Math.Min(preview.ActualWidth / pixelWidth, preview.ActualHeight / pixelHeight);
        return new Rect((preview.ActualWidth - pixelWidth * scale) / 2, (preview.ActualHeight - pixelHeight * scale) / 2, pixelWidth * scale, pixelHeight * scale);
    }
    private Point ToPixel(Point point)
    {
        var bounds = ImageBounds();
        return new Point(Math.Clamp((point.X - bounds.X) / bounds.Width * pixelWidth, 0, pixelWidth), Math.Clamp((point.Y - bounds.Y) / bounds.Height * pixelHeight, 0, pixelHeight));
    }
    private void BeginMask(object sender, MouseButtonEventArgs e)
    {
        if (busy || !liveWork.IsCompleted || original.IsChecked == true || e.ChangedButton != MouseButton.Left || drawMask.IsChecked != true || !ImageBounds().Contains(e.GetPosition(preview))) return;
        dragStart = ToPixel(e.GetPosition(preview)); preview.CaptureMouse(); e.Handled = true;
    }
    private ImageRegion? DragRegion(Point end)
    {
        if (dragStart is not { } start) return null;
        int x = (int)Math.Floor(Math.Min(start.X, end.X)), y = (int)Math.Floor(Math.Min(start.Y, end.Y));
        int w = (int)Math.Ceiling(Math.Max(start.X, end.X)) - x, h = (int)Math.Ceiling(Math.Max(start.Y, end.Y)) - y;
        return w > 0 && h > 0 ? new(x, y, w, h) : null;
    }
    private void MoveMask(object sender, MouseEventArgs e)
    { if (dragStart != null) DrawRegion(DragRegion(ToPixel(e.GetPosition(preview)))); }
    private async void EndMask(object sender, MouseButtonEventArgs e)
    {
        if (dragStart == null) return;
        var region = DragRegion(ToPixel(e.GetPosition(preview)));
        dragStart = null; preview.ReleaseMouseCapture();
        if (region != null) await Commit(ImageEdits.Apply(document, Current with { Region = region })); else DrawRegion();
    }
    private void DrawRegion(ImageRegion? region = null)
    {
        region ??= Current.Region;
        selection.Visibility = region == null ? Visibility.Collapsed : Visibility.Visible;
        if (region == null) return;
        var bounds = ImageBounds(); double scale = bounds.Width / pixelWidth;
        var origin = preview.TranslatePoint(new Point(bounds.X, bounds.Y), overlay);
        Canvas.SetLeft(selection, origin.X + region.X * scale); Canvas.SetTop(selection, origin.Y + region.Y * scale);
        selection.Width = region.Width * scale; selection.Height = region.Height * scale;
    }

    private void Export()
    {
        var dialog = ImageExports.Dialog(root,"Studio-local-edit");
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var bitmap=BitmapSource.Create(pixelWidth,pixelHeight,96,96,PixelFormats.Bgra32,null,editedPixels,pixelWidth*4);
            var size=OutputSizes.Load(root);ImageExports.Save(OutputImageRenderer.Render(bitmap,size),dialog.FileName,size.JpegQuality);
            status.Text = "Saved edited image: " + dialog.FileName;
        }
        catch { status.Text = "Export failed. Choose a new filename and writable folder."; }
    }
}
