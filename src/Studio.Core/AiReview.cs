using System.Net;

namespace Studio.Core;

// Offline handoff generated from validated local history, with no remote image references.
public static class AiReview
{
    public static void Export(string root, string destination)
    {
        using var writer = ProjectStore.AcquireWriter(root);
        var project = ProjectStore.Load(root); var history = AiHistory.Load(root);
        static string Escape(string value) => WebUtility.HtmlEncode(value);
        string Image(string path) => "data:image/" + (Path.GetExtension(path) == ".png" ? "png" : "jpeg") + ";base64," + Convert.ToBase64String(File.ReadAllBytes(ProjectStore.Resolve(root, path)));
        var figures = new System.Text.StringBuilder();
        figures.Append($"<figure><h2>Original Revit / imported source</h2><img src=\"{Image(project.Source.Path)}\" alt=\"Original source\"></figure>");
        foreach (var run in history.Runs.Where(r => r.Output != null))
            figures.Append($"<figure><h2>{(run.ParentId == null ? "AI concept" : "AI refinement")} — {Escape(run.Id[..8])}</h2><img src=\"{Image(run.Output!.Path)}\" alt=\"AI concept result\"><p>Parent: {Escape(run.ParentId ?? "source")} · reported USD {run.ActualUsd?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"} · {run.Output.Width} × {run.Output.Height}</p><details><summary>Instructions and provenance</summary><pre>{Escape(run.Prompt)}</pre><p>Model: {Escape(run.Model)}<br>Input SHA-256: {Escape(run.InputHash)}<br>Output SHA-256: {Escape(run.Output.Sha256)}</p></details></figure>");
        var html = "<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>AI architectural study</title>" +
            "<style>body{font:16px system-ui;max-width:1400px;margin:32px auto;padding:0 24px;color:#18232d;background:#f4f6f8}figure{margin:24px 0;padding:20px;background:white}img{width:100%;height:auto}pre{white-space:pre-wrap}p{overflow-wrap:anywhere}</style>" +
            "<h1>AI architectural study</h1><p>Original → AI concept → refinement. These are image-based concepts; architectural geometry has not been verified. Open the separate .avproject to continue editing. No API request is made by this report.</p>" + figures + "</html>";
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var text = new StreamWriter(output); text.Write(html);
    }
}
