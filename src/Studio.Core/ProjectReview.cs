using System.Net;

namespace Studio.Core;

public static class ProjectReview
{
    public static void Export(string root, string destination, string? jobId = null)
    {
        using var writer = ProjectStore.AcquireWriter(root);
        var project = ProjectStore.Load(root);
        var workflow = ProjectWorkflow.Load(root);
        var job = ProjectWorkflow.SelectCompleted(project, jobId);
        string Image(string path) => "data:image/" + (Path.GetExtension(path) == ".png" ? "png" : "jpeg") + ";base64," + Convert.ToBase64String(File.ReadAllBytes(ProjectStore.Resolve(root, path)));
        static string E(string value) => WebUtility.HtmlEncode(value);
        var status = workflow.ApprovedJobId == job.Id ? "Approved mock preview" :
            jobId == null ? "Draft — latest preview not approved" : "Draft — selected preview not approved";
        const string css = "body{font:16px system-ui;margin:40px auto;max-width:1200px;padding:0 24px;background:#f4f6f8;color:#18232d}.pair{display:flex;gap:20px}figure{margin:0;flex:1;min-width:0}img{width:100%;background:white}pre{white-space:pre-wrap;font:inherit}small{overflow-wrap:anywhere}@media(max-width:700px){.pair{display:block}}@media print{body{margin:0;background:white}}";
        var html = $"""
            <!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>{E(project.Name)} — review</title>
            <style>{css}</style>
            <h1>{E(project.Name)}</h1><p>{status}</p><p>Local identity mock — image copied unchanged. Brief and style are planning notes; no AI or 3D rendering was performed.</p>
            <h2>{E(workflow.Style)}</h2><pre>{E(workflow.Brief)}</pre>
            <div class="pair"><figure><h2>Original</h2><img alt="Original snapshot" src="{Image(project.Source.Path)}"></figure><figure><h2>Mock preview</h2><img alt="Unchanged mock result" src="{Image(job.Output!.Path)}"></figure></div>
            <p><small>Project: {E(project.Id)}<br>Job: {E(job.Id)}<br>Provider: {E(job.Engine)} / {E(job.ModelVersion)}<br>Preview created (UTC): {job.CreatedUtc:u}<br>Source SHA-256: {E(project.Source.Sha256)}<br>Output SHA-256: {E(job.Output!.Sha256)}<br>Saved jobs: {project.Jobs.Count}</small></p>
            <p>Self-contained review. Open locally in a browser; use Print for a paper/PDF copy. Import the separate .avproject archive to continue editing.</p></html>
            """;
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var text = new StreamWriter(output);
        text.Write(html);
    }
}
