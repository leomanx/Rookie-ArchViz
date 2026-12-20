using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Studio.Contracts;

namespace Studio.Core;

// One pinned adapter, with explicit preflight and no automatic retries or fallbacks.
public sealed class OpenRouterImageClient(HttpClient client, string modelId = OpenRouterImageClient.Model)
{
    public const string Model = "bytedance-seed/seedream-4.5";
    private const string Api = "https://openrouter.ai/api/v1/";
    private AiModelOption Profile => AiOptions.Get(modelId);
    public ProviderCapabilities Capabilities => new(true, false, false, false, false, ["png", "jpeg"]);
    private async Task<JsonDocument> Send(HttpRequestMessage request, CancellationToken ct)
    {
        using (request)
        using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            if (!response.IsSuccessStatusCode) throw new HttpRequestException("OPENROUTER_HTTP_" + (int)response.StatusCode, null, response.StatusCode);
            using var stream = await response.Content.ReadAsStreamAsync(ct); using var memory = new MemoryStream();
            var bytes = new byte[65536]; int read;
            while ((read = await stream.ReadAsync(bytes, ct)) > 0)
            { if (memory.Length + read > 48 * 1024 * 1024) throw new InvalidDataException("Response too large."); await memory.WriteAsync(bytes.AsMemory(0, read), ct); }
            return JsonDocument.Parse(memory.ToArray());
        }
    }
    public async Task CheckKey(string key, CancellationToken ct)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Api + "key"); request.Headers.Authorization = new("Bearer", key.Trim());
        using var result = await Send(request, ct);
    }
    public async Task<decimal> Estimate(CancellationToken ct)
    {
        using var result = await Send(new(HttpMethod.Get, Api + "images/models/" + Profile.Id + "/endpoints"), ct);
        var endpoint = result.RootElement.GetProperty("endpoints").EnumerateArray().Single(e => e.GetProperty("provider_tag").GetString() == Profile.Provider);
        var parameters = endpoint.GetProperty("supported_parameters");
        if (parameters.GetProperty("input_references").GetProperty("max").GetInt32() < 1 ||
            Profile.Resolution != null && !parameters.GetProperty("resolution").GetProperty("values").EnumerateArray().Any(v => v.GetString() == Profile.Resolution) ||
            !parameters.GetProperty("aspect_ratio").GetProperty("values").EnumerateArray().Any(v => v.GetString() == "16:9")) throw new InvalidDataException("Required capabilities unavailable.");
        decimal cost = 0; int lines = 0;
        foreach (var price in endpoint.GetProperty("pricing").EnumerateArray())
        {
            if (price.GetProperty("billable").GetString() is not ("input_image" or "output_image" or "input_text") || price.TryGetProperty("variant", out var variant) && variant.ValueKind != JsonValueKind.Null)
                throw new InvalidDataException("Unsupported price basis.");
            var multiplier = price.GetProperty("unit").GetString() switch { "image" => 1m, "megapixel" => 4m, "token" => 8192m, _ => throw new InvalidDataException("Unknown price unit.") };
            var amount = price.GetProperty("cost_usd").GetDecimal(); if (amount < 0) throw new InvalidDataException(); cost += amount * multiplier; lines++;
        }
        if (lines == 0) throw new InvalidDataException("Missing price."); return cost;
    }
    public async Task<AiRun> Run(string root, string key, string prompt, string? parentId, decimal approvedEstimate, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 8000 || approvedEstimate < 0 || approvedEstimate > 5m) throw new InvalidDataException("Invalid prompt/budget.");
        await CheckKey(key, ct); var estimate = await Estimate(ct);
        if (estimate > approvedEstimate) throw new InvalidOperationException("Price increased; confirm again.");
        using var writer = ProjectStore.AcquireWriter(root);
        var history = AiHistory.Load(root); var project = ProjectStore.Load(root);
        if (history.Runs.Length >= 100) throw new InvalidOperationException("AI history full.");
        var input = parentId == null ? project.Source : history.Runs.Single(r => r.Id == parentId && r.Output != null).Output!;
        if (new FileInfo(ProjectStore.Resolve(root, input.Path)).Length > 16 * 1024 * 1024) throw new InvalidDataException("AI input exceeds 16 MiB.");
        history = history with { Runs = history.Runs.Select(r => r.Status == "running" ? r with { Status = "failed", ErrorCode = "INTERRUPTED_CHARGE_UNKNOWN" } : r).ToArray() };
        var run = new AiRun(Guid.NewGuid().ToString("D"), parentId, input.Sha256, prompt, Profile.Id, "running", DateTimeOffset.UtcNow, estimate, Provider: Profile.Provider, Resolution: Profile.Resolution ?? "provider-default");
        history = history with { Runs = history.Runs.Append(run).ToArray() }; AiHistory.Save(root, history);
        try
        {
            var mime = Path.GetExtension(input.Path) == ".png" ? "image/png" : "image/jpeg";
            var data = Convert.ToBase64String(await File.ReadAllBytesAsync(ProjectStore.Resolve(root, input.Path), ct));
            var payload = new Dictionary<string, object> { ["model"] = Profile.Id, ["prompt"] = prompt, ["aspect_ratio"] = "16:9", ["n"] = 1,
                ["provider"] = new { only = new[] { Profile.Provider }, allow_fallbacks = false },
                ["input_references"] = new[] { new { type = "image_url", image_url = new { url = "data:" + mime + ";base64," + data } } } };
            if (Profile.Resolution != null) payload["resolution"] = Profile.Resolution;
            var request = new HttpRequestMessage(HttpMethod.Post, Api + "images") { Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json") };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
            using var result = await Send(request, ct);
            var images = result.RootElement.GetProperty("data"); if (images.GetArrayLength() != 1) throw new InvalidDataException("Expected one image.");
            decimal? actual = result.RootElement.TryGetProperty("usage", out var usage) && usage.TryGetProperty("cost", out var cost) && cost.ValueKind == JsonValueKind.Number ? cost.GetDecimal() : null;
            run = run with { ActualUsd = actual };
            var bytes = Convert.FromBase64String(images[0].GetProperty("b64_json").GetString()!);
            var ext = bytes.Length > 24 && bytes[0] == 137 && bytes[1] == 80 ? ".png" : bytes.Length > 24 && bytes[0] == 255 && bytes[1] == 216 ? ".jpg" : throw new InvalidDataException("Unsupported image encoding.");
            var relative = "ai/" + run.Id + ext; var path = ProjectStore.Resolve(root, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".partial";
            try
            {
                await File.WriteAllBytesAsync(temp, bytes, ct); var info = ImageInfo.Read(temp); var hash = ProjectStore.Hash(temp);
                File.Move(temp, path, false); run = run with { Status = "completed", Output = new(relative, hash, info.Width, info.Height) };
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        catch (OperationCanceledException) { run = run with { Status = "cancelled", ErrorCode = "CANCELLED_CHARGE_UNKNOWN" }; }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException or FormatException or InvalidOperationException or KeyNotFoundException)
        { run = run with { Status = "failed", ErrorCode = e is HttpRequestException h && h.StatusCode.HasValue ? "HTTP_" + (int)h.StatusCode : "INVALID_OR_LOST_RESPONSE_CHARGE_UNKNOWN" }; }
        AiHistory.Save(root, history with { Runs = history.Runs.Select(r => r.Id == run.Id ? run : r).ToArray() }); return run;
    }
}
