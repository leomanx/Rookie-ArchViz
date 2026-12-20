using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Studio.Desktop;

internal sealed class BeforeAfterCompare : DockPanel
{
    private readonly Grid viewport = new() { Background = new SolidColorBrush(Color.FromRgb(11, 17, 27)), Cursor = Cursors.SizeWE, ClipToBounds = true };
    private readonly Image original = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private readonly Image result = new() { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
    private readonly Canvas overlay = new() { IsHitTestVisible = false };
    private readonly Border divider = new() { Width = 2, Background = Brushes.White };
    private readonly Border handle = new() { Width = 34, Height = 34, CornerRadius = new CornerRadius(17),
        BorderBrush = Brushes.White, BorderThickness = new Thickness(2), Background = new SolidColorBrush(Color.FromRgb(28, 43, 57)),
        Child = new TextBlock { Text = "↔", Foreground = Brushes.White, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
    private readonly Border beforeBadge = CreateBadge("ORIGINAL");
    private readonly Border afterBadge = CreateBadge("AI RESULT");
    private readonly TextBlock emptyHint = new()
    {
        Text = "Run an AI render or select a completed entry in History to compare Before / After.",
        Foreground = new SolidColorBrush(Color.FromRgb(147, 167, 192)),
        FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(12, 0, 12, 12), IsHitTestVisible = false
    };
    private readonly Slider position = new() { Minimum = 0, Maximum = 100, Value = 50, TickFrequency = 1,
        IsSnapToTickEnabled = true, IsEnabled = false, VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(10, 0, 10, 0),
        ToolTip = "Move the before/after divider; arrow keys also work" };
    private readonly Button snapBefore = QuickButton("Original");
    private readonly Button snapSplit = QuickButton("50 / 50");
    private readonly Button snapAfter = QuickButton("AI result");

    internal BeforeAfterCompare()
    {
        var topBar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var quickButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        snapBefore.Margin = new Thickness(0, 0, 4, 0);
        snapSplit.Margin = new Thickness(0, 0, 4, 0);
        quickButtons.Children.Add(snapBefore);
        quickButtons.Children.Add(snapSplit);
        quickButtons.Children.Add(snapAfter);
        DockPanel.SetDock(quickButtons, Dock.Right);
        topBar.Children.Add(quickButtons);
        topBar.Children.Add(new TextBlock
        {
            Text = "BEFORE  ← drag divider →  AFTER · result center-cropped to source frame if aspect ratios differ",
            Foreground = new SolidColorBrush(Color.FromRgb(147, 167, 192)),
            FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        SetDock(topBar, Dock.Top); Children.Add(topBar);

        position.Margin = new Thickness(0, 8, 0, 0);
        SetDock(position, Dock.Bottom); Children.Add(position);

        snapBefore.Click += (_, _) => Position = 100;
        snapSplit.Click += (_, _) => Position = 50;
        snapAfter.Click += (_, _) => Position = 0;

        Children.Add(viewport);
        viewport.Children.Add(original);
        viewport.Children.Add(result);
        overlay.Children.Add(divider);
        overlay.Children.Add(handle);
        viewport.Children.Add(overlay);
        beforeBadge.HorizontalAlignment = HorizontalAlignment.Left;
        beforeBadge.VerticalAlignment = VerticalAlignment.Top;
        afterBadge.HorizontalAlignment = HorizontalAlignment.Right;
        afterBadge.VerticalAlignment = VerticalAlignment.Top;
        afterBadge.Visibility = Visibility.Collapsed;
        viewport.Children.Add(beforeBadge);
        viewport.Children.Add(afterBadge);
        viewport.Children.Add(emptyHint);
        viewport.Children.Add(new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(45, 64, 87)),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false
        });

        viewport.SizeChanged += (_, _) => UpdateView();
        position.ValueChanged += (_, _) => UpdateView();
        viewport.MouseLeftButtonDown += (_, e) => { if (!position.IsEnabled) return; viewport.CaptureMouse(); SetFromPointer(e); };
        viewport.MouseMove += (_, e) => { if (viewport.IsMouseCaptured) SetFromPointer(e); };
        viewport.MouseLeftButtonUp += (_, _) => viewport.ReleaseMouseCapture();
        viewport.LostMouseCapture += (_, _) => { };
    }

    internal void SetImages(BitmapSource source, BitmapSource? selected)
    {
        original.Source = source;
        result.Source = selected;
        var hasResult = selected != null;
        position.IsEnabled = snapBefore.IsEnabled = snapSplit.IsEnabled = snapAfter.IsEnabled = hasResult;
        afterBadge.Visibility = hasResult ? Visibility.Visible : Visibility.Collapsed;
        emptyHint.Visibility = hasResult ? Visibility.Collapsed : Visibility.Visible;
        UpdateView();
    }

    internal double Position { get => position.Value; set => position.Value = Math.Clamp(value, 0, 100); }

    private void SetFromPointer(MouseEventArgs e)
    {
        var rect = ImageRect();
        if (rect.Width > 0) Position = (e.GetPosition(viewport).X - rect.Left) / rect.Width * 100;
    }

    private Rect ImageRect()
    {
        if (original.Source is not BitmapSource image || viewport.ActualWidth <= 0 || viewport.ActualHeight <= 0)
            return Rect.Empty;
        var scale = Math.Min(viewport.ActualWidth / image.PixelWidth, viewport.ActualHeight / image.PixelHeight);
        var width = image.PixelWidth * scale;
        var height = image.PixelHeight * scale;
        return new Rect((viewport.ActualWidth - width) / 2, (viewport.ActualHeight - height) / 2, width, height);
    }

    private void UpdateView()
    {
        var rect = ImageRect();
        if (rect.IsEmpty) return;
        result.Width = rect.Width;
        result.Height = rect.Height;
        result.HorizontalAlignment = HorizontalAlignment.Left;
        result.VerticalAlignment = VerticalAlignment.Top;
        result.Margin = new Thickness(rect.Left, rect.Top, 0, 0);
        var cut = rect.Width * Position / 100;
        result.Clip = new RectangleGeometry(new Rect(cut, 0, rect.Width - cut, rect.Height));
        divider.Height = rect.Height;
        Canvas.SetLeft(divider, rect.Left + rect.Width * Position / 100 - 1);
        Canvas.SetTop(divider, rect.Top);
        Canvas.SetLeft(handle, rect.Left + rect.Width * Position / 100 - handle.Width / 2);
        Canvas.SetTop(handle, rect.Top + rect.Height / 2 - handle.Height / 2);
        overlay.Visibility = position.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private static Border CreateBadge(string text) => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(185, 16, 23, 34)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(180, 57, 198, 181)),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(8, 3, 8, 3),
        Margin = new Thickness(10),
        IsHitTestVisible = false,
        Child = new TextBlock { Text = text, Foreground = new SolidColorBrush(Color.FromRgb(229, 236, 245)), FontSize = 10, FontWeight = FontWeights.SemiBold }
    };

    private static Button QuickButton(string text) => new()
    {
        Content = text, Padding = new Thickness(8, 3, 8, 3), FontSize = 11, IsEnabled = false
    };
}
