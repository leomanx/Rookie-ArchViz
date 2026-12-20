using System.IO;
using System.Text.Json;
using Studio.Core;

namespace Studio.Desktop;

public sealed record RecentProject(string ProjectPath, string Name, DateTimeOffset OpenedUtc)
{
    public string DisplayName => $"{Name} — {ProjectPath}";
    public override string ToString() => DisplayName;
}

// Machine-local navigation only. These paths never enter a project archive or review.
public sealed class RecentProjectsStore(string directory)
{
    public const int Capacity = 8;
    public string FilePath => ProjectStore.Resolve(directory, "recent-projects.json");
    private sealed record RecentDocument(int Version, RecentProject[] Projects);

    public static RecentProjectsStore ForCurrentUser() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RookieArchViz", "Studio"));

    public IReadOnlyList<RecentProject> Load()
    {
        var path = FilePath;
        if (!File.Exists(path)) return [];
        if (new FileInfo(path).Length > 64 * 1024) throw new InvalidDataException("Recent list exceeds 64 KiB.");
        var value = JsonSerializer.Deserialize<RecentDocument>(File.ReadAllText(path), ProjectStore.Json);
        if (value == null || value.Version != 1 || value.Projects == null || value.Projects.Length > Capacity ||
            value.Projects.Any(p => p == null || string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 200 ||
                string.IsNullOrWhiteSpace(p.ProjectPath) || p.ProjectPath.Length > 4096 || !Path.IsPathFullyQualified(p.ProjectPath) || p.OpenedUtc == default))
            throw new InvalidDataException("Invalid recent list.");
        // Do not probe disks/network shares or open projects just to display a navigation list.
        return value.Projects;
    }

    public void Remember(string root, string name)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (path.Length > 4096 || string.IsNullOrWhiteSpace(name) || name.Length > 200) throw new InvalidDataException("Invalid recent entry.");
        Directory.CreateDirectory(directory);
        using var writer = ProjectStore.AcquireWriter(directory);
        var entries = new[] { new RecentProject(path, name, DateTimeOffset.UtcNow) }
            .Concat(Load().Where(p => !string.Equals(p.ProjectPath, path, StringComparison.OrdinalIgnoreCase)))
            .Take(Capacity).ToArray();
        Write(entries);
    }

    public void Clear()
    {
        Directory.CreateDirectory(directory);
        using var writer = ProjectStore.AcquireWriter(directory);
        Write([]);
    }

    private void Write(RecentProject[] entries)
    {
        var temp = ProjectStore.Resolve(directory, "recent-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(new RecentDocument(1, entries), ProjectStore.Json));
            File.Move(temp, FilePath, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
