using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Studio.Core;

// Per-user application preferences are deliberately outside portable projects.
public sealed record CaptureDestination(string Folder, bool SplitByDate, bool IsConfigured);
public sealed record InboxDestination(string Folder, bool IsConfigured);
public sealed record StorageLocationInfo(string DriveName, long? AvailableFreeBytes, bool IsSystemDrive)
{
    public string Summary
    {
        get
        {
            var free = AvailableFreeBytes is { } bytes ? $"{bytes / (1024d * 1024 * 1024):0.0} GB free" : "free space unavailable";
            return IsSystemDrive ? $"{DriveName} (system drive) · {free}" : $"{DriveName} · {free}";
        }
    }
}

public sealed class CapturePreferences
{
    private const int MaxSettingsBytes = 16 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8,
        WriteIndented = true
    };
    private readonly string directory;
    private sealed record Rule(string Folder, bool SplitByDate);
    private sealed record Settings(int SchemaVersion, string? CaptureRoot, bool SplitByDate = false,
        Dictionary<string, Rule>? Documents = null, string? InboxRoot = null, string[]? FormerInboxes = null);


    public CapturePreferences(string settingsDirectory)
    {
        directory = NormalizeLocalDirectory(settingsDirectory);
    }

    public static CapturePreferences ForCurrentUser() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RookieArchViz"));

    public string SettingsDirectory => directory;
    public string DefaultRoot => Path.Combine(directory, "Projects");
    public string SettingsFile => ProjectStore.Resolve(directory, "capture-settings.json");

    public string LoadRoot() => GetDestination().Folder;

    public CaptureDestination GetDestination(string? fingerprint = null, bool useDocument = true)
    {
        var settings = Load();
        if (useDocument && fingerprint != null && settings.Documents?.TryGetValue(fingerprint, out var document) == true)
            return new(NormalizeLocalDirectory(document.Folder), document.SplitByDate, true);
        return settings.CaptureRoot is { } general
            ? new(NormalizeLocalDirectory(general), settings.SplitByDate, true)
            : new(DefaultRoot, false, false);
    }

    private Settings Load()
    {
        var file = SettingsFile;
        if (!File.Exists(file)) return new(2, null);
        using var stream = File.OpenRead(file);
        if (stream.Length > MaxSettingsBytes) throw new InvalidDataException("Capture settings exceed 16 KiB. Choose Capture Folder to reset them.");
        try
        {
            var settings = JsonSerializer.Deserialize<Settings>(stream, Json);
            if (settings is null || settings.SchemaVersion is not (1 or 2) || settings.SchemaVersion == 1 && settings.CaptureRoot == null)
                throw new InvalidDataException("Unsupported capture settings. Choose Capture Folder to reset them.");
            return settings;
        }
        catch (JsonException)
        {
            throw new InvalidDataException("Invalid capture settings. Choose Capture Folder to reset them.");
        }
    }

    public void SaveRoot(string selectedDirectory, bool splitByDate = false, string? fingerprint = null)
    {
        var root = NormalizeLocalDirectory(selectedDirectory);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Choose an existing capture folder.");
        Directory.CreateDirectory(directory);
        using var writer = ProjectStore.AcquireWriter(directory);
        Settings settings;
        try { settings = Load(); }
        catch (InvalidDataException) { settings = new(2, null); }
        var next = settings with { SchemaVersion = 2 };
        if (fingerprint == null) next = next with { CaptureRoot = root, SplitByDate = splitByDate };
        else
        {
            if (fingerprint.Length != 64 || !fingerprint.All(Uri.IsHexDigit))
                throw new InvalidDataException("Invalid source document.");
            var documents = next.Documents ?? new();
            documents[fingerprint] = new(root, splitByDate);
            next = next with { Documents = documents };
        }
        Write(next);
    }

    public string DefaultInboxRoot => Path.Combine(directory, "RevitInbox");

    public InboxDestination GetInboxDestination()
    {
        var settings = Load();
        return settings.InboxRoot == null
            ? new(DefaultInboxRoot, false)
            : new(NormalizeLocalDirectory(settings.InboxRoot), true);
    }

    public string GetInboxRoot() => GetInboxDestination().Folder;

    public static StorageLocationInfo DescribeLocation(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return new("Unknown drive", null, false);
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrWhiteSpace(root)) return new("Unknown drive", null, false);
            var systemRoot = Path.GetPathRoot(Environment.SystemDirectory);
            var isSystem = !string.IsNullOrWhiteSpace(systemRoot) &&
                string.Equals(root, systemRoot, StringComparison.OrdinalIgnoreCase);
            var drive = new DriveInfo(root);
            long? free = drive.IsReady ? drive.AvailableFreeSpace : null;
            return new(root, free, isSystem);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new("Unknown drive", null, false);
        }
    }

    public string[] GetInboxReadRoots()
    {
        var settings = Load();
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in new[] { settings.InboxRoot ?? DefaultInboxRoot, DefaultInboxRoot }.Concat(settings.FormerInboxes ?? []))
        {
            try { result.Add(NormalizeLocalDirectory(folder)); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { }
        }
        return result.ToArray();
    }

    public void SaveInboxRoot(string selectedDirectory)
    {
        var root = NormalizeLocalDirectory(selectedDirectory);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Choose an existing Revit handoff folder.");
        Directory.CreateDirectory(directory);
        using var writer = ProjectStore.AcquireWriter(directory);
        Settings settings;
        try { settings = Load(); }
        catch (InvalidDataException) { settings = new(2, null); }
        var former = (settings.FormerInboxes ?? []).Append(settings.InboxRoot ?? DefaultInboxRoot)
            .Where(folder => !string.Equals(folder, root, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        Write(settings with { SchemaVersion = 2, InboxRoot = root, FormerInboxes = former });
    }

    private void Write(Settings next)
    {
        var json = JsonSerializer.Serialize(next, Json);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxSettingsBytes) throw new InvalidDataException("Capture settings are too large.");
        var temp = ProjectStore.Resolve(directory, "settings-" + Guid.NewGuid().ToString("N") + ".tmp");
        try { File.WriteAllText(temp, json); File.Move(temp, SettingsFile, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public string NewProjectPath() => NewProjectPath(GetDestination(), DateOnly.FromDateTime(DateTime.Now));

    public string NewProjectPath(CaptureDestination destination, DateOnly date)
    {
        var root = NormalizeLocalDirectory(destination.Folder);
        if (destination.IsConfigured && !Directory.Exists(root))
            throw new DirectoryNotFoundException("The selected capture folder is unavailable.");
        var parent = DestinationFolder(destination, date);
        Directory.CreateDirectory(parent);
        return ProjectStore.Resolve(parent, "Capture-" + Guid.NewGuid().ToString("N"));
    }

    public static string DestinationFolder(CaptureDestination destination, DateOnly date) => destination.SplitByDate
        ? ProjectStore.Resolve(destination.Folder, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
        : destination.Folder;

    private static string NormalizeLocalDirectory(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096 || !Path.IsPathFullyQualified(value) || value.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidDataException("Choose an absolute local capture folder.");
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
        if (OperatingSystem.IsWindows() && new DriveInfo(Path.GetPathRoot(full)!).DriveType == DriveType.Network)
            throw new InvalidDataException("Network capture folders are not supported in Gate 0.");
        // Validate root segments too (device names/ADS), then existing ancestors for links.
        var driveRoot = Path.GetPathRoot(full)!;
        var relative = Path.GetRelativePath(driveRoot, full);
        ProjectStore.Resolve(driveRoot, relative == "." ? "capture-folder-probe" : relative.Replace('\\', '/') + "/capture-folder-probe");
        return full;
    }
}
