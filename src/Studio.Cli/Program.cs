using Studio.Core;
using System.Text.Json;
try
{
    if (args.Length == 3 && args[0] == "import")
        ProjectStore.Create(Path.GetFullPath(args[2]), args[1], "Imported snapshot");
    else if (args.Length == 2 && args[0] == "inspect")
        Console.WriteLine(JsonSerializer.Serialize(ProjectStore.Load(args[1]), ProjectStore.Json));
    else if (args.Length is 3 or 4 && args[0] == "render")
    {
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_,e) => { e.Cancel = true; stop.Cancel(); };
        var job = await new JobRunner().RunAsync(Path.GetFullPath(args[1]), args[2], stop.Token, args.Length == 4 ? args[3] : null);
        Console.WriteLine($"{job.Id} {job.Status} {job.ErrorCode}");
        return job.Status == "completed" ? 0 : 1;
    }
    else if (args.Length == 3 && args[0] == "pack") ProjectArchive.Export(args[1], args[2]);
    else if (args.Length == 3 && args[0] == "unpack") ProjectArchive.Import(args[1], args[2]);
    else if (args.Length == 2 && args[0] == "sample-board") SampleBoard.Create(args[1]);
    else if (args.Length is 3 or 4 && args[0] == "ai-render")
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(4) };
        using var stop = new CancellationTokenSource(); Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        var client = new OpenRouterImageClient(http);
        var result = await client.Run(args[1], Environment.GetEnvironmentVariable("ARCHVIZ_OPENROUTER_API_KEY") ?? "", File.ReadAllText(args[2]), args.Length == 4 ? args[3] : null, .20m, stop.Token);
        Console.WriteLine(JsonSerializer.Serialize(result, ProjectStore.Json)); return result.Status == "completed" ? 0 : 1;
    }
    else if (args.Length == 4 && args[0] == "ai-work") AiHistory.CreateWorkingProject(args[1], args[2], args[3]);
    else if (args.Length == 3 && args[0] == "ai-review") AiReview.Export(args[1], args[2]);
    else if (args.Length == 4 && args[0] == "brief") ProjectWorkflow.SaveBrief(args[1], args[3], args[2]);
    else if (args.Length is 2 or 3 && args[0] == "approve") ProjectWorkflow.Approve(args[1], args.Length == 3 ? args[2] : null);
    else if (args.Length is 3 or 4 && args[0] == "review") ProjectReview.Export(args[1], args[2], args.Length == 4 ? args[3] : null);
    else
    {
        Console.WriteLine("""
            Studio — local identity mock workflow
            import <PNG/JPEG> <NEW project folder>
            inspect <project folder>
            brief <project folder> <style> <brief>
            render <project folder> <worker DLL> [retry job id]
            approve <project folder> [completed job id; default latest]
            review <project folder> <NEW review.html> [completed job id; default latest]
            pack <project folder> <NEW archive.avproject>
            unpack <archive.avproject> <NEW project folder>
            sample-board <project folder without editor recipes>
            ai-render <project folder> <prompt text file> [parent AI run id] (paid; uses ARCHVIZ_OPENROUTER_API_KEY, up to $0.20)
            ai-work <project folder> <completed AI run id> <new working project folder>
            ai-review <project folder> <new offline review.html>
            """);
        return args.Length == 1 && args[0] is "--help" or "-h" ? 0 : 2;
    }
    return 0;
}
catch { Console.Error.WriteLine("STUDIO_OPERATION_FAILED: check project format, image hashes, file permissions and command arguments."); return 1; }
