namespace Studio.Contracts;

public sealed record ImageAsset(string Path, string Sha256, int Width, int Height, string ColorSpace = "sRGB");
public sealed record SourceView(string SourceApp, string AppVersion, string? DocumentFingerprint,
    string? ViewUniqueId, string Projection, double[]? Eye = null, double[]? Forward = null,
    double[]? Up = null, string CameraUnits = "feet",
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? ViewKind = null);
public sealed record RenderJob(string Id, string Status, DateTimeOffset CreatedUtc,
    string Engine = "mock", string ModelVersion = "identity-v1", string? ErrorCode = null,
    ImageAsset? Output = null, string? RetryOf = null, ProviderCapabilities? Capabilities = null,
    string? InputHash = null);
public sealed record StudioProject(int SchemaVersion, string Id, string Name, DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc, ImageAsset Source, SourceView SourceView, IReadOnlyList<RenderJob> Jobs);
public sealed record ProviderCapabilities(bool SupportsImageInput, bool SupportsMask, bool SupportsSeed,
    bool SupportsVideo, bool Deterministic, string[] OutputFormats);
public interface IRenderProvider
{
    ProviderCapabilities Capabilities { get; }
    Task ExecuteAsync(string input, string output, IProgress<int>? progress, CancellationToken ct);
}
