using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Studio.Contracts;

namespace Studio.Core;

public static class ProjectStore
{
    public const long MaxImageBytes = 64 * 1024 * 1024;
    private static readonly HashSet<string> WindowsDeviceNames = new(
        new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" }
            .Concat(Enumerable.Range(1, 9).SelectMany(i => new[] { "COM" + i, "LPT" + i })),
        StringComparer.OrdinalIgnoreCase);
    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };
    public static string Hash(string path) { using var s = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant(); }
    public static string Resolve(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || relative.Contains('\\') || relative.Contains(':') || relative.StartsWith('/') || relative.Split('/').Any(p => p is "" or "." or ".." || p.EndsWith('.') || p.EndsWith(' ') || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || WindowsDeviceNames.Contains(p.Split('.')[0].TrimEnd(' '))))
            throw new InvalidDataException("Project paths must be safe relative paths with forward slashes.");
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var full = Path.GetFullPath(Path.Combine(root, relative));
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Path escapes project.");
        for (var p = full; p != null; p = Path.GetDirectoryName(p))
            if ((File.Exists(p) || Directory.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Linked paths are not supported in portable projects.");
        return full;
    }
    public static StudioProject Create(string root, string input, string name, SourceView? view = null)
    {
        var dimensions = ImageInfo.Read(input);
        if (Directory.Exists(root) || File.Exists(root)) throw new IOException("Choose a new project folder.");
        Directory.CreateDirectory(root);
        var ext = dimensions.Format == "png" ? ".png" : ".jpg";
        var rel = "source/input" + ext;
        var dest = Resolve(root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Copy(input, dest, false);
        var now = DateTimeOffset.UtcNow;
        var project = new StudioProject(1, Guid.NewGuid().ToString("D"), name, now, now,
            new(rel, Hash(dest), dimensions.Width, dimensions.Height),
            view ?? new("Image import", "1", null, null, "unknown", CameraUnits: "unknown"), []);
        Save(root, project);
        return project;
    }
    public static StudioProject Load(string root)
    {
        var path = Resolve(root, "manifest.json");
        if (new FileInfo(path).Length > 2 * 1024 * 1024) throw new InvalidDataException("Manifest exceeds 2 MiB.");
        var node = JsonNode.Parse(File.ReadAllText(path)) ?? throw new InvalidDataException("Empty manifest.");
        var version = node["schemaVersion"]?.GetValue<int>();
        // Legacy v0 is the same image-only contract, without an explicit color space.
        if (version == 0) { node["schemaVersion"] = 1; node["source"]!["colorSpace"] ??= "sRGB"; }
        else if (version != 1) throw new InvalidDataException("Unsupported project schema version.");
        var p = node.Deserialize<StudioProject>(Json) ?? throw new InvalidDataException("Invalid manifest.");
        Validate(root, p);
        return p;
    }
    public static void Validate(string root, StudioProject p)
    {
        if (p.SchemaVersion != 1 || !Guid.TryParseExact(p.Id, "D", out _) || string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 200 || p.Source is null || p.SourceView is null || p.Jobs is null || p.Jobs.Count > 1000 || p.CreatedUtc == default || p.UpdatedUtc < p.CreatedUtc)
            throw new InvalidDataException("Invalid project metadata.");
        if (p.Source.Path is null || !p.Source.Path.StartsWith("source/", StringComparison.Ordinal)) throw new InvalidDataException("Invalid source location.");
        CheckAsset(root, p.Source);
        if (string.IsNullOrWhiteSpace(p.SourceView.SourceApp) || string.IsNullOrWhiteSpace(p.SourceView.AppVersion) || p.SourceView.Projection is not ("unknown" or "orthographic" or "perspective"))
            throw new InvalidDataException("Invalid source view metadata.");
        if (p.SourceView.ViewKind is { } kind && (string.IsNullOrWhiteSpace(kind) || kind.Length > 64 || kind.Any(char.IsControl)))
            throw new InvalidDataException("Invalid source view kind.");
        foreach (var vector in new[] { p.SourceView.Eye, p.SourceView.Forward, p.SourceView.Up })
            if (vector != null && (vector.Length != 3 || vector.Any(v => !double.IsFinite(v)))) throw new InvalidDataException("Invalid camera vector.");
        var ids = new HashSet<string>();
        foreach (var j in p.Jobs)
        {
            if (j is null || !Guid.TryParseExact(j.Id, "D", out _) || !ids.Add(j.Id) || j.Engine != "mock" || j.ModelVersion != "identity-v1" || j.InputHash != p.Source.Sha256 || j.Status is not ("queued" or "running" or "completed" or "cancelled" or "failed") || (j.Status == "completed") != (j.Output != null))
                throw new InvalidDataException("Invalid job metadata.");
            if (j.Output != null)
            {
                if (j.Output.Path != "outputs/" + j.Id + Path.GetExtension(p.Source.Path)) throw new InvalidDataException("Invalid output location.");
                CheckAsset(root, j.Output);
                if (j.Output.Sha256 != p.Source.Sha256 || j.Output.Width != p.Source.Width || j.Output.Height != p.Source.Height)
                    throw new InvalidDataException("Identity mock output differs from source.");
            }
        }
    }
    private static void CheckAsset(string root, ImageAsset asset)
    {
        if (asset.ColorSpace != "sRGB" || asset.Sha256 is null || asset.Sha256.Length != 64 || !asset.Sha256.All(Uri.IsHexDigit)) throw new InvalidDataException("Invalid image metadata.");
        var file = Resolve(root, asset.Path);
        var info = ImageInfo.Read(file);
        if (info.Width != asset.Width || info.Height != asset.Height || Hash(file) != asset.Sha256) throw new InvalidDataException("Image changed or hash does not match; original snapshot must remain immutable.");
    }
    public static IDisposable AcquireWriter(string root) => new FileStream(Resolve(root, "project.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    public static void Save(string root, StudioProject project)
    {
        Validate(root, project);
        var dest = Resolve(root, "manifest.json");
        var temp = Resolve(root, "manifest-" + Guid.NewGuid().ToString("N") + ".tmp");
        try { File.WriteAllText(temp, JsonSerializer.Serialize(project, Json)); File.Move(temp, dest, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

public static class ImageInfo
{
    public static (int Width, int Height, string Format) Read(string path)
    {
        var file = new FileInfo(path);
        if (file.Length > ProjectStore.MaxImageBytes || file.Length < 24) throw new InvalidDataException("Use a PNG/JPEG between 24 bytes and 64 MiB.");
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        var header = reader.ReadBytes(24);
        int w = 0, h = 0; string format;
        if (header.AsSpan(0, 8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}) && System.Text.Encoding.ASCII.GetString(header, 12, 4) == "IHDR")
        {
            w = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(16,4));
            h = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(20,4)); format = "png";
        }
        else if (header[0] == 255 && header[1] == 216)
        {
            format = "jpeg"; stream.Position = 2;
            while (stream.Position < stream.Length)
            {
                if (reader.ReadByte() != 255) throw new InvalidDataException("Invalid JPEG marker.");
                byte marker; do { marker = reader.ReadByte(); } while (marker == 255);
                if (marker is 0xDA or 0xD9) break;
                if (marker is 0xD8 or 0x01 || marker is >= 0xD0 and <= 0xD7) continue;
                var size = (reader.ReadByte() << 8) | reader.ReadByte();
                if (size < 2 || stream.Position + size - 2 > stream.Length) throw new InvalidDataException("Invalid JPEG segment.");
                if (marker is 0xC0 or 0xC1 or 0xC2) { reader.ReadByte(); h = (reader.ReadByte() << 8) | reader.ReadByte(); w = (reader.ReadByte() << 8) | reader.ReadByte(); break; }
                stream.Position += size - 2;
            }
        }
        else throw new InvalidDataException("Only PNG and JPEG inputs are supported.");
        if (w <= 0 || h <= 0 || w > 16384 || h > 16384 || (long)w*h > 40_000_000) throw new InvalidDataException("Image must be at most 16,384 pixels per side and 40 megapixels.");
        return (w,h,format);
    }
}
