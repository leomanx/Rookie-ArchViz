using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RevitBridge;

internal static class RibbonIcons
{
    internal const string Capture = "M8,12 H13 L15,9 H20 L22,12 H25 V23 H8 Z M19.5,17.5 A3,3 0 1 1 13.5,17.5 A3,3 0 1 1 19.5,17.5 Z";
    internal const string Folder = "M7,10 H14 L17,13 H25 V23 H7 Z M7,16 H25";
    internal const string Receive = "M8,17 V24 H24 V17 M16,8 V19 M12,15 L16,19 20,15";
    internal const string Studio = "M16,7 L24,12 V21 L16,26 8,21 V12 Z M8,12 L16,17 24,12 M16,17 V26";

    internal static BitmapSource Render(string glyph, int pixels)
    {
        var visual = new DrawingVisual();
        using (var canvas = visual.RenderOpen())
        {
            var scale = pixels / 32.0;
            canvas.PushTransform(new ScaleTransform(scale, scale));
            var background = new SolidColorBrush(Color.FromRgb(16, 23, 34));
            var outline = new Pen(new SolidColorBrush(Color.FromRgb(58, 101, 113)), 1);
            var foreground = new Pen(new SolidColorBrush(Color.FromRgb(229, 236, 245)), 2.2)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            canvas.DrawRoundedRectangle(background, outline, new System.Windows.Rect(2, 2, 28, 28), 6, 6);
            canvas.DrawGeometry(null, foreground, Geometry.Parse(glyph));
            if (glyph == Studio)
            {
                var accent = foreground.Clone();
                accent.Brush = new SolidColorBrush(Color.FromRgb(57, 198, 181));
                canvas.DrawGeometry(null, accent, Geometry.Parse("M8,21 L16,16 24,21"));
            }
            canvas.Pop();
        }

        var image = new RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        return image;
    }
}
