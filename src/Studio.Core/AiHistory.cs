using System.Text.Json;
using Studio.Contracts;

namespace Studio.Core;

public sealed record AiRun(string Id, string? ParentId, string InputHash, string Prompt, string Model,
    string Status, DateTimeOffset CreatedUtc, decimal EstimatedUsd, decimal? ActualUsd = null,
    ImageAsset? Output = null, string? ErrorCode = null, string Provider = "seed", string Resolution = "2K");
public sealed record AiDocument(int Version, string SourceHash, AiRun[] Runs, string? OriginProjectId = null, string? OriginRunId = null);

public static class AiHistory
{
    public const string FileName = "ai-history.json";
    public static AiDocument Load(string root)
    {
        var project = ProjectStore.Load(root); var path = ProjectStore.Resolve(root, FileName);
        if (!File.Exists(path)) return new(1, project.Source.Sha256, []);
        if (new FileInfo(path).Length > 2 * 1024 * 1024) throw new InvalidDataException("AI history too large.");
        var value = JsonSerializer.Deserialize<AiDocument>(File.ReadAllText(path), ProjectStore.Json) ?? throw new InvalidDataException();
        Validate(root, value); return value;
    }
    public static void Save(string root, AiDocument value)
    {
        Validate(root, value);
        var temp = ProjectStore.Resolve(root, "ai-" + Guid.NewGuid().ToString("N") + ".tmp");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, ProjectStore.Json);
        if (bytes.Length > 2 * 1024 * 1024) throw new InvalidDataException("AI history too large.");
        try { File.WriteAllBytes(temp, bytes); File.Move(temp, ProjectStore.Resolve(root, FileName), true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static void Recover(string root)
    {
        using var writer = ProjectStore.AcquireWriter(root);
        var value = Load(root);
        Save(root, value with { Runs = value.Runs.Select(r => r.Status == "running" ? r with { Status = "failed", ErrorCode = "INTERRUPTED_CHARGE_UNKNOWN" } : r).ToArray() });
    }
    private static void Validate(string root, AiDocument value)
    {
        var source = ProjectStore.Load(root).Source;
        if (value.Version != 1 || value.SourceHash != source.Sha256 || value.Runs == null || value.Runs.Length > 100 ||
            (value.OriginProjectId == null) != (value.OriginRunId == null)) throw new InvalidDataException("Invalid AI history.");
        var completed = new Dictionary<string, ImageAsset>(); var ids = new HashSet<string>();
        foreach (var run in value.Runs)
        {
            if (run == null || !Guid.TryParseExact(run.Id, "D", out _) || !ids.Add(run.Id) || string.IsNullOrWhiteSpace(run.Prompt) || run.Prompt.Length > 8000 || !AiOptions.Models.Any(m => m.Id == run.Model && m.Provider == run.Provider && (m.Resolution ?? "provider-default") == run.Resolution) ||
                run.Status is not ("running" or "completed" or "failed" or "cancelled") || run.CreatedUtc == default || run.EstimatedUsd < 0 || run.ActualUsd < 0 || (run.Status == "completed") != (run.Output != null)) throw new InvalidDataException("Invalid AI run.");
            var input = run.ParentId == null ? source : completed.GetValueOrDefault(run.ParentId) ?? throw new InvalidDataException("Missing parent result.");
            if (input.Sha256 != run.InputHash) throw new InvalidDataException("AI input lineage changed.");
            if (run.Output is { } asset)
            {
                if (asset.Path != "ai/" + run.Id + ".png" && asset.Path != "ai/" + run.Id + ".jpg") throw new InvalidDataException("Invalid AI output location.");
                var path = ProjectStore.Resolve(root, asset.Path); var info = ImageInfo.Read(path);
                if (asset.Width != info.Width || asset.Height != info.Height || asset.Sha256 != ProjectStore.Hash(path) || asset.ColorSpace != "sRGB") throw new InvalidDataException("AI output changed.");
                completed.Add(run.Id, asset);
            }
        }
    }
    public static string CreateWorkingProject(string root, string runId, string destination)
    {
        using var writer = ProjectStore.AcquireWriter(root);
        var parent = ProjectStore.Load(root);
        var run = Load(root).Runs.Single(r => r.Id == runId && r.Status == "completed");
        ProjectStore.Create(destination, ProjectStore.Resolve(root, run.Output!.Path), parent.Name, parent.SourceView);
        Save(destination, new(1, run.Output.Sha256, [], parent.Id, run.Id));
        ProjectWorkflow.SaveBrief(destination, run.Prompt, "AI concept — geometry not verified");
        return destination;
    }
}
