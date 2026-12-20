using System.Text.Json;

namespace Studio.Core;

public sealed record OutputSize(int Version,int Width,int Height,string Fit="contain",string Background="#FFFFFF",string Format="png",int JpegQuality=90);
public sealed record OutputPreset(string Label,int Width,int Height)
{
    public override string ToString() => Label;
}
public static class OutputSizes
{
    public const string FileName="output-size.json";
    public static readonly OutputPreset[] Presets =
    [
        new("Source · original pixels",0,0),new("Landscape · 16:9 · 1920 × 1080",1920,1080),new("Portrait · 9:16 · 1080 × 1920",1080,1920),
        new("Landscape · 4:3 · 2048 × 1536",2048,1536),new("Portrait · 3:4 · 1536 × 2048",1536,2048),
        new("Landscape · 3:2 · 1920 × 1280",1920,1280),new("Portrait · 2:3 · 1280 × 1920",1280,1920),
        new("Square · 1:1 · 1080 × 1080",1080,1080),new("Ultrawide · 21:9 · 2520 × 1080",2520,1080),
        new("Panorama · 19:6 · 1900 × 600",1900,600),new("4K landscape · 16:9 · 3840 × 2160",3840,2160)
    ];
    public static OutputSize Load(string root)
    {
        var project=ProjectStore.Load(root);var path=ProjectStore.Resolve(root,FileName);
        if(!File.Exists(path)) return new(1,project.Source.Width,project.Source.Height,Background:"transparent");
        if(new FileInfo(path).Length>4096) throw new InvalidDataException("Output settings too large.");
        var size=JsonSerializer.Deserialize<OutputSize>(File.ReadAllText(path),ProjectStore.Json) ?? throw new InvalidDataException("Missing output size.");
        Validate(size);return size;
    }
    public static void Validate(OutputSize size)
    {
        if(size.Version!=1 || size.Width is <1 or >32768 || size.Height is <1 or >32768 || (long)size.Width*size.Height>40_000_000 || size.Fit is not ("contain" or "cover") || size.Background is not ("white" or "dark" or "transparent" or "#FFFFFF") || size.Format is not ("png" or "jpeg" or "tiff" or "bmp") || size.JpegQuality is <1 or >100)
            throw new InvalidDataException("Output must be 1–32768 px per side, up to 40 MP.");
    }
    public static void Save(string root,OutputSize size)
    {
        Validate(size);using var writer=ProjectStore.AcquireWriter(root);ProjectStore.Load(root);
        var temp=ProjectStore.Resolve(root,"output-size-"+Guid.NewGuid().ToString("N")+".tmp");
        try { File.WriteAllText(temp,JsonSerializer.Serialize(size,ProjectStore.Json));File.Move(temp,ProjectStore.Resolve(root,FileName),true); }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
}
