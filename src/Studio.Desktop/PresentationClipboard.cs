using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using Studio.Core;

namespace Studio.Desktop;

public static class PresentationClipboard
{
    public const string Format="ArchVizStudio.Object.v1";
    private const int MaxImageBytes=16*1024*1024;
    private sealed record Payload(int Version,PresentationLayer Layer,byte[]? Image);
    public static string Encode(string root,PresentationLayer layer)
    {
        byte[]? bytes=null;
        if(layer.Asset is { } asset)
        {
            var path=ProjectStore.Resolve(root,asset.Path);
            if(new FileInfo(path).Length>MaxImageBytes) throw new InvalidDataException("Clipboard images are limited to 16 MiB.");
            bytes=File.ReadAllBytes(path);
        }
        return JsonSerializer.Serialize(new Payload(1,layer,bytes),ProjectStore.Json);
    }
    public static PresentationLayer Decode(string root,string json)
    {
        if(json.Length>24*1024*1024) throw new InvalidDataException("Clipboard object too large.");
        var payload=JsonSerializer.Deserialize<Payload>(json,ProjectStore.Json);
        if(payload?.Version!=1 || payload.Layer==null) throw new InvalidDataException("Unsupported clipboard object.");
        var layer=payload.Layer;
        // Validate every scalar before writing an asset. Never resolve paths supplied by the clipboard.
        Presentation.Validate(root,Presentation.Apply(Presentation.Load(root),[layer with { Kind="text",Asset=null }]));
        if(!Presentation.SupportedKind(layer.Kind)) throw new InvalidDataException("Unsupported object kind.");
        if(layer.Kind=="image")
        {
            if(payload.Image==null || payload.Image.Length>MaxImageBytes || layer.Asset==null) throw new InvalidDataException("Missing clipboard image.");
            if(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload.Image)).ToLowerInvariant()!=layer.Asset.Sha256) throw new InvalidDataException("Clipboard image changed.");
            var asset=ImportBytes(root,payload.Image,layer.Asset);
            layer=layer with { Asset=asset };
        }
        else if(layer.Asset!=null || payload.Image!=null) throw new InvalidDataException("Unexpected clipboard image.");
        return layer with { Id=Guid.NewGuid().ToString("D"),Locked=false };
    }
    private static Studio.Contracts.ImageAsset ImportBytes(string root,byte[] bytes,Studio.Contracts.ImageAsset? expected=null)
    {
        var path=Path.Combine(Path.GetTempPath(),"archviz-clipboard-"+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            File.WriteAllBytes(path,bytes);var info=ImageInfo.Read(path);
            if(expected!=null && (expected.Width!=info.Width || expected.Height!=info.Height)) throw new InvalidDataException("Clipboard dimensions changed.");
            return Presentation.ImportImage(root,path);
        }
        finally { if(File.Exists(path)) File.Delete(path); }
    }
    public static PresentationLayer Read(string root)
    {
        if(Clipboard.GetData(Format) is string json) return Decode(root,json);
        if(!Clipboard.ContainsImage()) throw new InvalidDataException("Copy an object or image first.");
        var image=Clipboard.GetImage() ?? throw new InvalidDataException("Clipboard image unavailable.");
        if((long)image.PixelWidth*image.PixelHeight>40_000_000) throw new InvalidDataException("Image exceeds 40 MP.");
        using var memory=new MemoryStream();var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));encoder.Save(memory);
        if(memory.Length>MaxImageBytes) throw new InvalidDataException("Clipboard image exceeds 16 MiB.");
        var asset=ImportBytes(root,memory.ToArray());var source=ProjectStore.Load(root).Source;
        double scale=Math.Min(.5*source.Width/asset.Width,.5*source.Height/asset.Height);
        return new(Guid.NewGuid().ToString("D"),"Pasted image","image",20,20,Math.Max(1,asset.Width*scale),Math.Max(1,asset.Height*scale),Asset:asset);
    }
}
