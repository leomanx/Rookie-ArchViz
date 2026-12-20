using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Studio.Core;

namespace Studio.Desktop;

public static class PresentationRenderer
{
    public static BitmapSource Decode(string path)
    {
        ImageInfo.Read(path);
        var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(Path.GetFullPath(path)); image.EndInit(); image.Freeze(); return image;
    }
    public static BitmapSource Background(string root)
    {
        var project = ProjectStore.Load(root); var recipe = ImageEdits.Load(root);
        var bitmap = new FormatConvertedBitmap(Decode(ProjectStore.Resolve(root, project.Source.Path)), PixelFormats.Bgra32, null, 0);
        var bytes = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4]; bitmap.CopyPixels(bytes, bitmap.PixelWidth * 4, 0);
        var edited = ImageEdits.Render(bytes, bitmap.PixelWidth, bitmap.PixelHeight, recipe.States[recipe.Cursor]);
        var result = BitmapSource.Create(bitmap.PixelWidth, bitmap.PixelHeight, 96, 96, PixelFormats.Bgra32, null, edited, bitmap.PixelWidth * 4);
        result.Freeze(); return result;
    }
    internal static Typeface LayerTypeface(PresentationLayer layer) => new(StudioFonts.Resolve(layer.FontFamily),
        layer.Italic ? FontStyles.Italic : FontStyles.Normal,
        layer.FontWeight == "Bold" ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);

    internal static TextAlignment LayerTextAlignment(PresentationLayer layer) => layer.TextAlign switch
    {
        "Center" => TextAlignment.Center,
        "Right" => TextAlignment.Right,
        _ => TextAlignment.Left
    };

    private static FormattedText FormatText(PresentationLayer layer, Brush brush) => new(
        layer.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, LayerTypeface(layer), layer.FontSize, brush, 1)
    {
        MaxTextWidth = layer.Width, MaxTextHeight = layer.Height,
        Trimming = TextTrimming.None, TextAlignment = LayerTextAlignment(layer)
    };

    internal static Rect SelectionBounds(PresentationLayer layer)
    {
        var box = new Rect(0, 0, layer.Width, layer.Height);
        if (layer.Kind != "text") return box;
        var ink = FormatText(layer, Brushes.Black).BuildGeometry(new Point()).Bounds;
        ink.Intersect(box);
        return ink.IsEmpty ? new Rect(0, 0, Math.Min(12, layer.Width), Math.Min(layer.FontSize, layer.Height)) : ink;
    }


    public static BitmapSource Render(string root, PresentationDocument document, BitmapSource? background = null, string? editingLayerId = null)
    {
        Presentation.Validate(root, document);
        background ??= Background(root);
        int width = background.PixelWidth, height = background.PixelHeight;
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
            context.DrawDrawing(Draw(document.States[document.Cursor].Layers.Where(l => l.Id != editingLayerId), background,
                path => Decode(ProjectStore.Resolve(root, path))));
        var result = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual); result.Freeze(); return result;
    }

    internal static DrawingGroup Draw(IEnumerable<PresentationLayer> layers, BitmapSource background, Func<string, BitmapSource> asset)
    {
        int width = background.PixelWidth, height = background.PixelHeight;
        var drawing = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0, 0, width, height)) };
        using (var context = drawing.Open())
        {
            context.DrawImage(background, new Rect(0, 0, width, height));
            foreach (var layer in layers.Where(l => l.Visible))
            {
                context.PushOpacity(layer.Opacity);
                context.PushTransform(new TranslateTransform(layer.X, layer.Y));
                context.PushTransform(new RotateTransform(layer.Rotation, layer.Width / 2, layer.Height / 2));
                var bounds = new Rect(0, 0, layer.Width, layer.Height);
                context.PushClip(new RectangleGeometry(bounds));
                if (layer.Kind == "image") context.DrawImage(asset(layer.Asset!.Path), bounds);
                else if (layer.Kind == "text")
                {
                    var text = FormatText(layer, new SolidColorBrush((Color)ColorConverter.ConvertFromString(layer.Color)));
                    context.DrawText(text, new Point(0, 0));
                }
                else
                {
                    var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(layer.Color));
                    var pen = new Pen(brush,layer.StrokeWidth)
                    {
                        DashStyle = layer.LineStyle switch { "Dash" => DashStyles.Dash, "Dot" => DashStyles.Dot,
                            "Dash-dot" => DashStyles.DashDot, _ => DashStyles.Solid },
                        LineJoin = PenLineJoin.Round, DashCap = PenLineCap.Round
                    };
                    var inset = Math.Min(layer.StrokeWidth/2, Math.Min(layer.Width,layer.Height)/2);
                    var shape = new Rect(inset,inset,Math.Max(0,layer.Width-2*inset),Math.Max(0,layer.Height-2*inset));
                    if(layer.Kind == "rectangle") context.DrawRectangle(layer.Filled ? brush : null,pen,shape);
                    if(layer.Kind is "ellipse" or "number") context.DrawEllipse(layer.Filled || layer.Kind == "number" ? brush : null,pen,new Point(layer.Width/2,layer.Height/2),shape.Width/2,shape.Height/2);
                    if (layer.Kind == "triangle")
                    {
                        var triangle = new StreamGeometry();
                        using (var path = triangle.Open())
                        {
                            path.BeginFigure(new Point(layer.Width/2, shape.Top), layer.Filled, true);
                            path.LineTo(shape.BottomRight, true, false);
                            path.LineTo(shape.BottomLeft, true, false);
                        }
                        context.DrawGeometry(layer.Filled ? brush : null, pen, triangle);
                    }
                    if (layer.Kind is "line" or "arrow" or "double arrow")
                    {
                        var mid = layer.Height / 2;
                        context.DrawLine(pen, new Point(shape.Left, mid), new Point(shape.Right, mid));
                        if (layer.Kind != "line")
                        {
                            var head = Math.Min(shape.Width * .4, Math.Min(layer.Height * .8, layer.StrokeWidth * 4));
                            var solid = new Pen(brush, layer.StrokeWidth);
                            void DrawHead(double tip, double offset)
                            {
                                context.DrawLine(solid, new Point(tip + offset, mid - head/2), new Point(tip, mid));
                                context.DrawLine(solid, new Point(tip + offset, mid + head/2), new Point(tip, mid));
                            }
                            DrawHead(shape.Right, -head);
                            if (layer.Kind == "double arrow") DrawHead(shape.Left, head);
                        }
                    }
                    if(layer.Kind == "number")
                    {
                        var text = new FormattedText(layer.Text, CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface(StudioFonts.Resolve(layer.FontFamily),layer.Italic ? FontStyles.Italic : FontStyles.Normal,layer.FontWeight=="Bold" ? FontWeights.Bold : FontWeights.Normal,FontStretches.Normal),layer.FontSize,Brushes.White,1);
                        context.DrawText(text,new Point((layer.Width-text.Width)/2,(layer.Height-text.Height)/2));
                    }
                }
                context.Pop(); context.Pop(); context.Pop(); context.Pop();
            }
        }
        return drawing;
    }
    public static void ExportPng(string root, PresentationDocument document, string destination)
    {
        var rendered = OutputImageRenderer.Render(Render(root, document),OutputSizes.Load(root));
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(rendered)); encoder.Save(output);
    }
}
