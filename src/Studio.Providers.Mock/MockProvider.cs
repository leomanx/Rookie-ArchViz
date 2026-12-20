using Studio.Contracts;
namespace Studio.Providers.Mock;

// Identity transform deliberately preserves every byte. This is not a 3D or AI renderer.
public sealed class MockProvider : IRenderProvider
{
    public ProviderCapabilities Capabilities { get; } = new(true, false, false, false, true, ["png", "jpeg"]);
    public async Task ExecuteAsync(string input, string output, IProgress<int>? progress, CancellationToken ct)
    {
        for (var i = 0; i < 10; i++) { ct.ThrowIfCancellationRequested(); progress?.Report(i * 10); await Task.Delay(50, ct); }
        await using var source = File.OpenRead(input);
        await using var dest = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await source.CopyToAsync(dest, ct);
        progress?.Report(100);
    }
}
