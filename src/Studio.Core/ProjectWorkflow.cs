using System.Text.Json;

namespace Studio.Core;

public sealed record WorkflowDraft(int Version = 1, string Brief = "", string Style = "Concept",
    string? ApprovedJobId = null, DateTimeOffset? ApprovedUtc = null);

// Optional companion document keeps the existing image manifest portable and readable.
public static class ProjectWorkflow
{
    public const string FileName = "workflow.json";
    public static WorkflowDraft Load(string root)
    {
        var path = ProjectStore.Resolve(root, FileName);
        if (!File.Exists(path)) return new();
        if (new FileInfo(path).Length > 64 * 1024) throw new InvalidDataException("Workflow exceeds 64 KiB.");
        var value = JsonSerializer.Deserialize<WorkflowDraft>(File.ReadAllText(path), ProjectStore.Json)
            ?? throw new InvalidDataException("Invalid workflow.");
        if (value.Version != 1 || value.Brief == null || value.Brief.Length > 8000 || string.IsNullOrWhiteSpace(value.Style) || value.Style.Length > 100 ||
            (value.ApprovedJobId == null) != (value.ApprovedUtc == null)) throw new InvalidDataException("Invalid workflow fields.");
        if (value.ApprovedJobId != null && !ProjectStore.Load(root).Jobs.Any(j => j.Id == value.ApprovedJobId && j.Status == "completed"))
            throw new InvalidDataException("Approval must reference a completed job.");
        return value;
    }
    public static void SaveBrief(string root, string brief, string style)
    {
        if (brief.Length > 8000 || string.IsNullOrWhiteSpace(style) || style.Length > 100) throw new InvalidDataException("Brief/style too long or empty.");
        using var writer = ProjectStore.AcquireWriter(root);
        ProjectStore.Load(root);
        var current = Load(root);
        if (current.Brief == brief && current.Style == style) return;
        Write(root, new(Brief: brief, Style: style));
    }
    public static void ApproveLatest(string root)
        => Approve(root);

    public static void Approve(string root, string? jobId = null)
    {
        using var writer = ProjectStore.AcquireWriter(root);
        var project = ProjectStore.Load(root);
        if (project.Jobs.Any(j => j.Status is "running" or "queued")) throw new InvalidOperationException("Finish or recover the current job first.");
        var selected = SelectCompleted(project, jobId);
        var current = Load(root);
        Write(root, current with { ApprovedJobId = selected.Id, ApprovedUtc = DateTimeOffset.UtcNow });
    }
    public static Studio.Contracts.RenderJob SelectCompleted(Studio.Contracts.StudioProject project, string? jobId = null)
        => (jobId == null ? project.Jobs.LastOrDefault(j => j.Status == "completed") :
            project.Jobs.FirstOrDefault(j => j.Id == jobId && j.Status == "completed"))
            ?? throw new InvalidOperationException("Choose a completed preview from this project.");
    private static void Write(string root, WorkflowDraft value)
    {
        var path = ProjectStore.Resolve(root, FileName);
        var temp = ProjectStore.Resolve(root, "workflow-" + Guid.NewGuid().ToString("N") + ".tmp");
        try { File.WriteAllText(temp, JsonSerializer.Serialize(value, ProjectStore.Json)); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
