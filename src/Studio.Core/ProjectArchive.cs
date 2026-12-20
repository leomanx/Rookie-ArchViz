using System.IO.Compression;
using System.Text.Json;
using Studio.Contracts;

namespace Studio.Core;

// Image-project transfer container; distinct from future preset packages.
public static class ProjectArchive
{
    private static readonly string[] Companions = [ProjectWorkflow.FileName, ImageEdits.FileName, LocalPresets.FileName, Presentation.FileName, AiHistory.FileName,OutputSizes.FileName,ImageReview.FileName];
    public const long MaxBytes = 256L * 1024 * 1024;
    private static string[] Assets(StudioProject project) => new[] { project.Source.Path }
        .Concat(project.Jobs.Where(j => j.Output != null).Select(j => j.Output!.Path)).ToArray();

    public static void Export(string root, string destination)
    {
        destination = Path.GetFullPath(destination);
        if (File.Exists(destination) || Directory.Exists(destination)) throw new IOException("Choose a new archive file.");
        using var writer = ProjectStore.AcquireWriter(root);
        var project = ProjectStore.Load(root);
        if (project.Jobs.Any(j => j.Status is "running" or "queued"))
            throw new InvalidOperationException("Run recovery before exporting an interrupted project.");
        ProjectWorkflow.Load(root);
        ImageEdits.Load(root);
        LocalPresets.Load(root);
        OutputSizes.Load(root);
        var presentation = Presentation.Load(root);
        var ai = AiHistory.Load(root);
        if (ai.Runs.Any(r => r.Status == "running")) throw new InvalidOperationException("Recover interrupted AI history before archive export.");
        var assets = Assets(project).Concat(ai.Runs.Where(r => r.Output != null).Select(r => r.Output!.Path)).Concat(Presentation.AssetPaths(presentation)).Concat(ImageReview.AssetPaths(ImageReview.Load(root))).Concat(Companions.Where(f => File.Exists(ProjectStore.Resolve(root, f)))).ToArray();
        var manifest = JsonSerializer.SerializeToUtf8Bytes(project, ProjectStore.Json);
        if (manifest.Length + assets.Sum(a => new FileInfo(ProjectStore.Resolve(root, a)).Length) > MaxBytes)
            throw new InvalidDataException("Archive exceeds 256 MiB.");
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                using (var output = zip.CreateEntry("manifest.json").Open()) output.Write(manifest);
                foreach (var asset in assets)
                    zip.CreateEntryFromFile(ProjectStore.Resolve(root, asset), asset, CompressionLevel.Fastest);
            }
            File.Move(temporary, destination, false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static void Import(string archive, string destination)
    {
        destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if (File.Exists(destination) || Directory.Exists(destination)) throw new IOException("Choose a new project folder.");
        if (new FileInfo(archive).Length > MaxBytes) throw new InvalidDataException("Archive exceeds 256 MiB.");
        var parent = Path.GetDirectoryName(destination) ?? throw new IOException("Project needs a parent folder.");
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException(parent);
        var stage = ProjectStore.Resolve(parent, "archive-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            using (var zip = ZipFile.OpenRead(archive))
            {
                if (zip.Entries.Count is < 2 or > 2200) throw new InvalidDataException("Invalid archive entry count.");
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                long total = 0;
                foreach (var entry in zip.Entries)
                {
                    var path = ProjectStore.Resolve(stage, entry.FullName);
                    if (!names.Add(entry.FullName) || entry.Length > (entry.FullName == "manifest.json" ? 2 * 1024 * 1024 : ProjectStore.MaxImageBytes) ||
                        (total += entry.Length) > MaxBytes || ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                        throw new InvalidDataException("Duplicate, linked or oversized archive entry.");
                    if (entry.FullName != "manifest.json" && !Companions.Contains(entry.FullName) && !entry.FullName.StartsWith("source/", StringComparison.Ordinal) && !entry.FullName.StartsWith("outputs/", StringComparison.Ordinal) && !entry.FullName.StartsWith("assets/", StringComparison.Ordinal) && !entry.FullName.StartsWith("ai/", StringComparison.Ordinal))
                        throw new InvalidDataException("Unexpected archive entry.");
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using var input = entry.Open();
                    using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    var buffer = new byte[81920];
                    long copied = 0;
                    int count;
                    while ((count = input.Read(buffer)) > 0)
                    {
                        if ((copied += count) > entry.Length) throw new InvalidDataException("Entry exceeded declared size.");
                        output.Write(buffer, 0, count);
                    }
                    if (copied != entry.Length) throw new InvalidDataException("Truncated archive entry.");
                }
                var project = ProjectStore.Load(stage);
                ProjectWorkflow.Load(stage);
                ImageEdits.Load(stage);
                LocalPresets.Load(stage);
                OutputSizes.Load(stage);
                var presentation = Presentation.Load(stage);
                var ai = AiHistory.Load(stage);
                var expected = new HashSet<string>(Assets(project).Concat(ai.Runs.Where(r => r.Output != null).Select(r => r.Output!.Path)).Concat(Presentation.AssetPaths(presentation)).Concat(ImageReview.AssetPaths(ImageReview.Load(stage))).Append("manifest.json"), StringComparer.Ordinal);
                foreach (var companion in Companions.Where(f => File.Exists(ProjectStore.Resolve(stage, f)))) expected.Add(companion);
                if (!expected.SetEquals(names)) throw new InvalidDataException("Archive contains unreferenced files.");
            }
            Directory.Move(stage, destination);
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }
}
