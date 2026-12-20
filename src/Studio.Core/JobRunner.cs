using System.Diagnostics;
using System.Text.Json;
using Studio.Contracts;
namespace Studio.Core;

public sealed class JobRunner
{
    private readonly SemaphoreSlim queue = new(1,1);
    public async Task<RenderJob> RunAsync(string root, string workerDll, CancellationToken ct, string? retryOf = null)
    {
        // One local worker at a time; cross-process project lock prevents lost history.
        await queue.WaitAsync(ct);
        try
        {
            using var writer = ProjectStore.AcquireWriter(root);
            var project = ProjectStore.Load(root);
            if (retryOf != null && !project.Jobs.Any(j => j.Id == retryOf && j.Status is "failed" or "cancelled")) throw new InvalidOperationException("Retry requires a failed or cancelled job.");
            // A crashed Studio cannot leave jobs permanently running; never automatically rerun them.
            project = project with { Jobs = project.Jobs.Select(j => j.Status is "queued" or "running" ? j with { Status = "failed", ErrorCode = "INTERRUPTED" } : j).ToArray() };
            var job = new RenderJob(Guid.NewGuid().ToString("D"), "queued", DateTimeOffset.UtcNow, RetryOf: retryOf, InputHash: project.Source.Sha256);
            project = project with { Jobs = project.Jobs.Append(job).ToArray() };
            void Persist()
            {
                project = project with { UpdatedUtc = DateTimeOffset.UtcNow, Jobs = project.Jobs.Select(j => j.Id == job.Id ? job : j).ToArray() };
                ProjectStore.Save(root, project);
                // Fixed structured fields only; paths, document names and exception text never logged.
                File.AppendAllText(ProjectStore.Resolve(root, "audit.jsonl"), JsonSerializer.Serialize(new { jobId = job.Id, status = job.Status, code = job.ErrorCode, utc = DateTimeOffset.UtcNow }) + Environment.NewLine);
            }
            Persist();
            var rel = "outputs/" + job.Id + Path.GetExtension(project.Source.Path);
            var output = ProjectStore.Resolve(root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            var temp = output + ".partial";
            try
            {
                ct.ThrowIfCancellationRequested();
                job = job with { Status = "running" }; Persist();
                var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                start.ArgumentList.Add(Path.GetFullPath(workerDll)); start.ArgumentList.Add(ProjectStore.Resolve(root, project.Source.Path)); start.ArgumentList.Add(temp);
                using var process = Process.Start(start) ?? throw new IOException("Worker did not start.");
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                // Drain both streams with fixed limits; never copy worker diagnostics to project logs.
                var capabilities = ReadBounded(process.StandardOutput, timeout.Token);
                var errors = ReadBounded(process.StandardError, timeout.Token);
                try { await Task.WhenAll(process.WaitForExitAsync(timeout.Token), capabilities, errors); }
                catch (OperationCanceledException) { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); if (!ct.IsCancellationRequested) throw new TimeoutException(); throw; }
                catch { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); throw; }
                if (process.ExitCode != 0 || !File.Exists(temp)) throw new IOException("Worker failed.");
                job = job with { Capabilities = JsonSerializer.Deserialize<ProviderCapabilities>(await capabilities) ?? throw new InvalidDataException("Missing capabilities.") };
                ct.ThrowIfCancellationRequested();
                if (ProjectStore.Hash(temp) != project.Source.Sha256) throw new InvalidDataException("Mock output does not match immutable input.");
                File.Move(temp, output, false);
                job = job with { Status = "completed", Output = new(rel, ProjectStore.Hash(output), project.Source.Width, project.Source.Height) };
            }
            catch (OperationCanceledException) { job = job with { Status = "cancelled", ErrorCode = "CANCELLED", Output = null }; }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException or JsonException)
            { job = job with { Status = "failed", ErrorCode = e is TimeoutException ? "WORKER_TIMEOUT" : "WORKER_FAILED", Output = null }; }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            Persist(); return job;
        }
        finally { queue.Release(); }
    }
    private static async Task<string> ReadBounded(StreamReader reader, CancellationToken ct)
    {
        var buffer = new char[4097];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(length), ct);
            if (read == 0) return new string(buffer, 0, length);
            length += read;
        }
        throw new InvalidDataException("Worker response exceeds 4096 characters.");
    }
}
