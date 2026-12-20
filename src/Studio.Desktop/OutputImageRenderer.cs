using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Studio.Core;

namespace Studio.Desktop;

public static class OutputImageRenderer
{
    public static BitmapSource Render(BitmapSource source,OutputSize size)
    {
        OutputSizes.Validate(size);
        if(source.PixelWidth==size.Width && source.PixelHeight==size.Height && size.Background=="transparent") return source;
        double sx=(double)size.Width/source.PixelWidth,sy=(double)size.Height/source.PixelHeight;
        double scale=size.Fit=="cover" ? Math.Max(sx,sy) : Math.Min(sx,sy),width=source.PixelWidth*scale,height=source.PixelHeight*scale;
        var visual=new DrawingVisual();RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
        using(var dc=visual.RenderOpen())
        {
            dc.DrawRectangle(size.Background=="transparent" ? Brushes.Transparent : size.Background=="dark" ? new SolidColorBrush(Color.FromRgb(16,23,34)) : Brushes.White,null,new Rect(0,0,size.Width,size.Height));
            dc.PushClip(new RectangleGeometry(new Rect(0,0,size.Width,size.Height)));
            dc.DrawImage(source,new Rect((size.Width-width)/2,(size.Height-height)/2,width,height));dc.Pop();
        }
        var bitmap=new RenderTargetBitmap(size.Width,size.Height,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);bitmap.Freeze();return bitmap;
    }
}
