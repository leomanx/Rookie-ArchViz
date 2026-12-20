using System.Text.Json;

namespace Studio.Core;

public sealed record ImageRegion(int X, int Y, int Width, int Height, bool Inverted = false);
public sealed record ImageAdjustment(int Brightness = 0, bool Grayscale = false, ImageRegion? Region = null,
    int Contrast = 0, int Saturation = 0, string RegionEffect = "none", int PixelSize = 12,
    string Look = "Natural", int Temperature = 0, int Shadows = 0, int Highlights = 0);
public sealed record ImageEditDocument(int Version, string SourceHash, ImageAdjustment[] States, int Cursor);

// A recipe over the immutable source, independent of WPF codecs and Revit.
public static class ImageEdits
{
    public const string FileName = "image-edits.json";
    public static ImageEditDocument Load(string root)
    {
        var project = ProjectStore.Load(root);
        var path = ProjectStore.Resolve(root, FileName);
        if (!File.Exists(path)) return new(2, project.Source.Sha256, [new()], 0);
        if (new FileInfo(path).Length > 128 * 1024) throw new InvalidDataException("Edit recipe too large.");
        var value = JsonSerializer.Deserialize<ImageEditDocument>(File.ReadAllText(path), ProjectStore.Json)
            ?? throw new InvalidDataException("Missing edit recipe.");
        Validate(value, project.Source.Sha256, project.Source.Width, project.Source.Height);
        return value with { Version = 2 };
    }

    public static void Save(string root, ImageEditDocument value)
    {
        using var writer = ProjectStore.AcquireWriter(root);
        var project = ProjectStore.Load(root);
        Validate(value, project.Source.Sha256, project.Source.Width, project.Source.Height);
        var path = ProjectStore.Resolve(root, FileName);
        var temporary = ProjectStore.Resolve(root, "edits-" + Guid.NewGuid().ToString("N") + ".tmp");
        try { File.WriteAllText(temporary, JsonSerializer.Serialize(value with { Version = 2 }, ProjectStore.Json)); File.Move(temporary, path, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static ImageEditDocument Apply(ImageEditDocument value, ImageAdjustment adjustment)
    {
        if (value.States[value.Cursor] == adjustment) return value;
        var states = value.States.Take(value.Cursor + 1).Append(adjustment).TakeLast(100).ToArray();
        return value with { Version = 2, States = states, Cursor = states.Length - 1 };
    }
    public static ImageEditDocument Undo(ImageEditDocument value) => value with { Cursor = Math.Max(0, value.Cursor - 1) };
    public static ImageEditDocument Redo(ImageEditDocument value) => value with { Cursor = Math.Min(value.States.Length - 1, value.Cursor + 1) };

    private static void Validate(ImageEditDocument value, string hash, int width, int height)
    {
        if (value.Version is not (1 or 2) || value.SourceHash != hash || value.States == null || value.States.Length is < 1 or > 100 || value.Cursor < 0 || value.Cursor >= value.States.Length)
            throw new InvalidDataException("Invalid edit recipe or source changed.");
        foreach (var state in value.States) ValidateAdjustment(state, width, height);
    }

    internal static bool ValidGrade(string look, int temperature, int shadows, int highlights) =>
        look is "Natural" or "Sepia" or "Cyanotype" or "Warm film" &&
        temperature is >= -100 and <= 100 && shadows is >= -100 and <= 100 && highlights is >= -100 and <= 100;

    private static void ValidateAdjustment(ImageAdjustment state, int width, int height)
    {
        if (state == null || state.Brightness is < -100 or > 100 || state.Contrast is < -100 or > 100 || state.Saturation is < -100 or > 100 ||
            !ValidGrade(state.Look, state.Temperature, state.Shadows, state.Highlights) ||
            state.RegionEffect is not ("none" or "pixelate" or "cover") || state.PixelSize is < 2 or > 100 || (state.RegionEffect != "none" && state.Region == null))
            throw new InvalidDataException("Invalid image adjustment. Region effects need a mask.");
        if (state.Region is { } r && (r.X < 0 || r.Y < 0 || r.Width <= 0 || r.Height <= 0 || (long)r.X + r.Width > width || (long)r.Y + r.Height > height))
            throw new InvalidDataException("Mask must fit source pixels.");
    }

    // Straight BGRA32, same dimensions. Pixels outside the rectangle are copied exactly.
    public static byte[] Render(byte[] source, int width, int height, ImageAdjustment state)
    {
        if (width <= 0 || height <= 0 || (long)width * height > 40_000_000 || source.LongLength != (long)width * height * 4)
            throw new InvalidDataException("Invalid pixel buffer.");
        ValidateAdjustment(state, width, height);
        var result = (byte[])source.Clone();
        // Precompute luminance-dependent adjustments once per frame.
        var light = new double[256];
        for (int level = 0; level < light.Length; level++)
        {
            double t = level / 255d;
            light[level] = state.Brightness + state.Shadows * .8 * (1-t) * (1-t) + state.Highlights * .8 * t * t;
        }
        double warmth = state.Grayscale ? 0 : state.Temperature * .45;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            if (state.Region is { } r)
            {
                var inside = x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;
                if (inside == r.Inverted) continue;
            }
            int i = (y * width + x) * 4;
            int gray = (source[i] * 114 + source[i + 1] * 587 + source[i + 2] * 299 + 500) / 1000;
            double blue = source[i], green = source[i+1], red = source[i+2];
            if (!state.Grayscale)
            {
                switch (state.Look)
                {
                    case "Sepia": red = gray * .95 + 26; green = gray * .85 + 15; blue = gray * .70 + 9; break;
                    case "Cyanotype": red = gray * .88 + 5; green = gray * .90 + 21; blue = gray * .82 + 44; break;
                    case "Warm film": red = red * .94 + 16; green = green * .92 + 10; blue = blue * .88 + 9; break;
                }
            }
            for (int c = 0; c < 3; c++)
            {
                double channel = c == 0 ? blue - warmth : c == 1 ? green : red + warmth;
                double tone = state.Grayscale ? gray : gray + (channel - gray) * (1 + state.Saturation / 100d);
                tone = (tone - 127.5) * (1 + state.Contrast / 100d) + 127.5 + light[gray];
                result[i + c] = (byte)Math.Clamp((int)Math.Round(tone), 0, 255);
            }
            if (state.RegionEffect == "cover") { result[i] = result[i+1] = result[i+2] = 0; result[i+3] = 255; }
        }
        if (state.RegionEffect == "pixelate")
        {
            // Average only editable pixels in each block; protected pixels never contribute or change.
            var region = state.Region!;
            for (int by = 0; by < height; by += state.PixelSize)
            for (int bx = 0; bx < width; bx += state.PixelSize)
            {
                long b = 0, g = 0, r = 0; int count = 0;
                bool Editable(int x, int y) => (x >= region.X && x < region.X + region.Width && y >= region.Y && y < region.Y + region.Height) != region.Inverted;
                for (int y = by; y < Math.Min(height, by + state.PixelSize); y++)
                for (int x = bx; x < Math.Min(width, bx + state.PixelSize); x++)
                    if (Editable(x,y)) { int i=(y*width+x)*4; b+=result[i]; g+=result[i+1]; r+=result[i+2]; count++; }
                if (count == 0) continue;
                for (int y = by; y < Math.Min(height, by + state.PixelSize); y++)
                for (int x = bx; x < Math.Min(width, bx + state.PixelSize); x++)
                    if (Editable(x,y)) { int i=(y*width+x)*4; result[i]=(byte)(b/count); result[i+1]=(byte)(g/count); result[i+2]=(byte)(r/count); }
            }
        }
        return result;
    }
}
