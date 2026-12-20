using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Studio.Core;

namespace Studio.Desktop;

public static class ImageExports
{
    public static SaveFileDialog Dialog(string root,string name)
    {
        var size=OutputSizes.Load(root);
        var (extension,index)=size.Format switch { "jpeg"=>(".jpg",2),"tiff"=>(".tif",3),"bmp"=>(".bmp",4),_=>(".png",1) };
        return new SaveFileDialog { Filter="PNG · lossless, alpha|*.png|JPEG · lossy|*.jpg;*.jpeg|TIFF · lossless LZW, alpha|*.tif;*.tiff|BMP · lossless, opaque|*.bmp",FilterIndex=index,DefaultExt=extension,FileName=name+extension,InitialDirectory=Path.GetFullPath(root) };
    }
    public static void Save(BitmapSource source,string destination,int jpegQuality=90)
    {
        if(jpegQuality is <1 or >100) throw new ArgumentOutOfRangeException(nameof(jpegQuality));
        var extension=Path.GetExtension(destination).ToLowerInvariant();
        BitmapEncoder encoder=extension switch
        {
            ".png"=>new PngBitmapEncoder(),".jpg" or ".jpeg"=>new JpegBitmapEncoder { QualityLevel=jpegQuality },
            ".tif" or ".tiff"=>new TiffBitmapEncoder { Compression=TiffCompressOption.Lzw },".bmp"=>new BmpBitmapEncoder(),
            _=>throw new InvalidDataException("Choose PNG, JPEG, TIFF or BMP.")
        };
        if(extension is ".jpg" or ".jpeg" or ".bmp")
        {
            var visual=new DrawingVisual();using(var dc=visual.RenderOpen()) { var rect=new Rect(0,0,source.PixelWidth,source.PixelHeight);dc.DrawRectangle(Brushes.White,null,rect);dc.DrawImage(source,rect); }
            var opaque=new RenderTargetBitmap(source.PixelWidth,source.PixelHeight,96,96,PixelFormats.Pbgra32);opaque.Render(visual);
            source=new FormatConvertedBitmap(opaque,PixelFormats.Bgr24,null,0);
        }
        encoder.Frames.Add(BitmapFrame.Create(source));using var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write);encoder.Save(output);
    }
}
