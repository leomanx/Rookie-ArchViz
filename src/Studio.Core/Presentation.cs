using System.Text.Json;
using Studio.Contracts;

namespace Studio.Core;

public sealed record PresentationLayer(string Id, string Name, string Kind, double X, double Y,
    double Width, double Height, string Text = "", double FontSize = 24, string Color = "#FFFFFF",
    double Opacity = 1, double Rotation = 0, bool Visible = true, ImageAsset? Asset = null, string Attribution = "User supplied",
    bool Locked = false, double StrokeWidth = 3, bool Filled = false,
    string FontFamily = "Segoe UI",string FontWeight = "Normal",bool Italic = false,string TextAlign = "Left", string LineStyle = "Solid");
public sealed record PresentationState(PresentationLayer[] Layers);
public sealed record PresentationDocument(int Version, string SourceHash, PresentationState[] States, int Cursor);

public static class Presentation
{
    public static bool SupportedKind(string kind) => kind is "text" or "image" or "rectangle" or "ellipse" or "arrow" or "number" or "line" or "double arrow" or "triangle";

    public const string FileName = "presentation.json";
    public static PresentationDocument Load(string root)
    {
        var project = ProjectStore.Load(root);
        var path = ProjectStore.Resolve(root, FileName);
        if (!File.Exists(path)) return new(2, project.Source.Sha256, [new([])], 0);
        if (new FileInfo(path).Length > 2 * 1024 * 1024) throw new InvalidDataException("Presentation exceeds 2 MiB.");
        var value = JsonSerializer.Deserialize<PresentationDocument>(File.ReadAllText(path), ProjectStore.Json)
            ?? throw new InvalidDataException("Missing presentation.");
        Validate(root, project.Source.Sha256, value); return value with { Version = 2 };
    }
    public static void Save(string root, PresentationDocument value)
    {
        using var writer = ProjectStore.AcquireWriter(root);
        Validate(root, ProjectStore.Load(root).Source.Sha256, value);
        var json = JsonSerializer.SerializeToUtf8Bytes(value with { Version = 2 }, ProjectStore.Json);
        if (json.Length > 2 * 1024 * 1024) throw new InvalidDataException("Presentation exceeds 2 MiB.");
        var temp = ProjectStore.Resolve(root, "presentation-" + Guid.NewGuid().ToString("N") + ".tmp");
        try { File.WriteAllBytes(temp, json); File.Move(temp, ProjectStore.Resolve(root, FileName), true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static PresentationDocument Apply(PresentationDocument value, PresentationLayer[] layers)
    {
        if (layers.Length > 32) throw new InvalidDataException("Maximum 32 layers.");
        var states = value.States.Take(value.Cursor + 1).Append(new PresentationState(layers)).TakeLast(32).ToArray();
        return value with { Version = 2, States = states, Cursor = states.Length - 1 };
    }
    public static PresentationDocument Undo(PresentationDocument value) => value with { Cursor = Math.Max(0, value.Cursor - 1) };
    public static PresentationDocument Redo(PresentationDocument value) => value with { Cursor = Math.Min(value.States.Length - 1, value.Cursor + 1) };
    public static void Validate(string root, PresentationDocument value) => Validate(root, ProjectStore.Load(root).Source.Sha256, value);
    public static IEnumerable<string> AssetPaths(PresentationDocument value) => value.States.SelectMany(s => s.Layers)
        .Where(l => l.Asset != null).Select(l => l.Asset!.Path).Distinct(StringComparer.Ordinal);

    public static ImageAsset ImportImage(string root, string input)
    {
        var info = ImageInfo.Read(input);
        using var writer = ProjectStore.AcquireWriter(root);
        ProjectStore.Load(root);
        var relative = "assets/" + Guid.NewGuid().ToString("N") + (info.Format == "png" ? ".png" : ".jpg");
        var destination = ProjectStore.Resolve(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.Copy(input, destination, false);
        return new(relative, ProjectStore.Hash(destination), info.Width, info.Height);
    }
    private static void Validate(string root, string hash, PresentationDocument value)
    {
        if (value.Version is not (1 or 2) || value.SourceHash != hash || value.States == null || value.States.Length is < 1 or > 32 || value.Cursor < 0 || value.Cursor >= value.States.Length)
            throw new InvalidDataException("Invalid presentation history.");
        var assets = new Dictionary<string, ImageAsset>(StringComparer.Ordinal);
        foreach (var state in value.States)
        {
            if (state?.Layers == null || state.Layers.Length > 32) throw new InvalidDataException("Invalid layer list.");
            var ids = new HashSet<string>();
            foreach (var layer in state.Layers)
            {
                if (layer == null || !Guid.TryParseExact(layer.Id, "D", out _) || !ids.Add(layer.Id) || string.IsNullOrWhiteSpace(layer.Name) || layer.Name.Length > 100 ||
                    !SupportedKind(layer.Kind) || layer.LineStyle is not ("Solid" or "Dash" or "Dot" or "Dash-dot") || layer.Text == null || layer.Text.Length > 2000 || layer.Attribution == null || layer.Attribution.Length > 500 ||
                    !Finite(layer.X, -32768, 32768) || !Finite(layer.Y, -32768, 32768) || !Finite(layer.Width, 1, 32768) || !Finite(layer.Height, 1, 32768) ||
                    !Finite(layer.FontSize, 1, 512) || !Finite(layer.Opacity, 0, 1) || !Finite(layer.Rotation, -360, 360) || !Finite(layer.StrokeWidth, .5, 100) ||
                    layer.Color == null || layer.Color.Length != 7 || layer.Color[0] != '#' || !layer.Color[1..].All(Uri.IsHexDigit) ||
                    layer.FontFamily is not ("Segoe UI" or "Sarabun" or "Lato" or "Crimson Text") || layer.FontWeight is not ("Normal" or "Bold") || layer.TextAlign is not ("Left" or "Center" or "Right") ||
                    (layer.Kind == "image") != (layer.Asset != null)) throw new InvalidDataException("Invalid layer fields.");
                if (layer.Asset is { } asset)
                {
                    if (asset.Path == null || !asset.Path.StartsWith("assets/", StringComparison.Ordinal) || asset.ColorSpace != "sRGB") throw new InvalidDataException("Invalid layer asset.");
                    if (assets.TryGetValue(asset.Path, out var previous)) { if (asset != previous) throw new InvalidDataException("Conflicting asset metadata."); }
                    else
                    {
                        var path = ProjectStore.Resolve(root, asset.Path); var size = ImageInfo.Read(path);
                        if (asset.Width != size.Width || asset.Height != size.Height || asset.Sha256 != ProjectStore.Hash(path)) throw new InvalidDataException("Layer image changed.");
                        assets.Add(asset.Path, asset);
                    }
                }
            }
        }
    }
    private static bool Finite(double value, double min, double max) => double.IsFinite(value) && value >= min && value <= max;
}
