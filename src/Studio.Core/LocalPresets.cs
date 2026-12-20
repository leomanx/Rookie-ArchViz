using System.IO.Compression;
using System.Text.Json;

namespace Studio.Core;

public sealed record LocalPreset(string Id, string Name, int Revision, int Brightness, bool Grayscale, DateTimeOffset CreatedUtc, int Contrast = 0, int Saturation = 0,
    string Look = "Natural", int Temperature = 0, int Shadows = 0, int Highlights = 0)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string Label => $"{Name} · r{Revision}";
    public override string ToString() => Label;
}
public sealed record LocalPresetDocument(int Version, LocalPreset[] Presets);

// Deliberately dimension-independent: presets apply local tone settings, retaining the current mask.
public static class LocalPresets
{
    public const string FileName = "presets.json";
    public static LocalPresetDocument Load(string root)
    {
        var path = ProjectStore.Resolve(root, FileName);
        if (!File.Exists(path)) return new(2, []);
        if (new FileInfo(path).Length > 128 * 1024) throw new InvalidDataException("Preset library too large.");
        var document = JsonSerializer.Deserialize<LocalPresetDocument>(File.ReadAllText(path), ProjectStore.Json);
        if (document == null || document.Version is not (1 or 2) || document.Presets == null || document.Presets.Length > 100)
            throw new InvalidDataException("Invalid preset library.");
        var revisions = new HashSet<string>();
        foreach (var preset in document.Presets)
        {
            Validate(preset);
            if (!revisions.Add(preset.Id + "/" + preset.Revision)) throw new InvalidDataException("Duplicate preset revision.");
        }
        return document with { Version = 2 };
    }
    public static LocalPreset Save(string root, string name, ImageAdjustment adjustment, string? existingId = null)
    {
        using var writer = ProjectStore.AcquireWriter(root);
        ProjectStore.Load(root);
        var library = Load(root);
        if (library.Presets.Length >= 100) throw new InvalidOperationException("Library limit is 100 revisions.");
        if (existingId != null && !library.Presets.Any(p => p.Id == existingId)) throw new InvalidDataException("Unknown preset.");
        var preset = new LocalPreset(existingId ?? Guid.NewGuid().ToString("D"), name,
            existingId == null ? 1 : library.Presets.Where(p => p.Id == existingId).Max(p => p.Revision) + 1,
            adjustment.Brightness, adjustment.Grayscale, DateTimeOffset.UtcNow, adjustment.Contrast, adjustment.Saturation,
            adjustment.Look, adjustment.Temperature, adjustment.Shadows, adjustment.Highlights);
        Validate(preset);
        Write(root, library with { Presets = library.Presets.Append(preset).ToArray() });
        return preset;
    }
    public static ImageAdjustment Apply(LocalPreset preset, ImageAdjustment current)
    { Validate(preset); return current with { Brightness = preset.Brightness, Grayscale = preset.Grayscale, Contrast = preset.Contrast, Saturation = preset.Saturation,
        Look = preset.Look, Temperature = preset.Temperature, Shadows = preset.Shadows, Highlights = preset.Highlights }; }

    private sealed record Bundle(int Version, string Kind, LocalPreset Preset);
    public static void Export(LocalPreset preset, string destination)
    {
        Validate(preset);
        using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        using var output = zip.CreateEntry("manifest.json").Open();
        JsonSerializer.Serialize(output, new Bundle(2, "local-tone", preset), ProjectStore.Json);
    }
    public static LocalPreset Import(string root, string archive)
    {
        if (new FileInfo(archive).Length > 64 * 1024) throw new InvalidDataException("Preset exceeds 64 KiB.");
        using var zip = ZipFile.OpenRead(archive);
        if (zip.Entries.Count != 1 || zip.Entries[0].FullName != "manifest.json" || zip.Entries[0].Length > 16 * 1024)
            throw new InvalidDataException("Only a local-tone preset manifest is supported.");
        using var input = zip.Entries[0].Open();
        using var memory = new MemoryStream();
        var bytes = new byte[4096]; int count;
        while ((count = input.Read(bytes)) > 0) { if (memory.Length + count > 16 * 1024) throw new InvalidDataException("Oversized preset."); memory.Write(bytes, 0, count); }
        var bundle = JsonSerializer.Deserialize<Bundle>(memory.ToArray(), ProjectStore.Json);
        if (bundle == null || bundle.Version is not (1 or 2) || bundle.Kind != "local-tone") throw new InvalidDataException("Unsupported preset kind.");
        Validate(bundle.Preset);
        // Imported bundles become independent copies; existing project revisions are never replaced.
        return Save(root, bundle.Preset.Name, Apply(bundle.Preset, new ImageAdjustment()));
    }
    private static void Validate(LocalPreset preset)
    {
        if (preset == null || !Guid.TryParseExact(preset.Id, "D", out _) || string.IsNullOrWhiteSpace(preset.Name) || preset.Name.Length > 100 || preset.Revision < 1 || preset.Brightness is < -100 or > 100 || preset.Contrast is < -100 or > 100 || preset.Saturation is < -100 or > 100 || preset.CreatedUtc == default ||
            !ImageEdits.ValidGrade(preset.Look, preset.Temperature, preset.Shadows, preset.Highlights))
            throw new InvalidDataException("Invalid local preset.");
    }
    private static void Write(string root, LocalPresetDocument document)
    {
        var temp = ProjectStore.Resolve(root, "presets-" + Guid.NewGuid().ToString("N") + ".tmp");
        try { File.WriteAllText(temp, JsonSerializer.Serialize(document, ProjectStore.Json)); File.Move(temp, ProjectStore.Resolve(root, FileName), true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
