using System.Text.Json;
using System.Globalization;
using Studio.Contracts;

namespace Studio.Core;

public sealed record RevitImageRequest(int Version, string Id, string ProjectId, string? DocumentFingerprint,
    string? SourceViewId, string Name, ImageAsset Image, string Status = "pending", string? RevitViewId = null, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] RevitImageNaming? Naming = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? UpdatedViewName = null);

public sealed record RevitImageNaming(string Stage, bool IncludeDate, DateTimeOffset QueuedUtc = default,
    long Sequence = 0, string? RunId = null, string? ParentRunId = null, string? Model = null, int Collision = 1);

// Current-user file handoff. Revit receives this in Idling API context, never in an HTTP callback.
public static class RevitReturn
{
    // The imported filename, ImageType and Rendering view share this label.
    // Keep request.json/image.jpg compatible with older inbox readers; descriptive
    // import copies are created by the receiving bridge, not by the producer.
    public static string ViewName(RevitImageRequest request)
    {
        if (!Guid.TryParseExact(request.Id,"N",out _)) throw new InvalidDataException("Invalid return ID.");
        if (request.UpdatedViewName != null) return request.UpdatedViewName;
        if (request.Naming is { } naming)
        {
            var name = NamePreview(request.Name, naming.Stage, naming.IncludeDate, naming.QueuedUtc, naming.Sequence);
            return naming.Collision <= 1 ? name : name + " (" + naming.Collision.ToString(CultureInfo.InvariantCulture) + ")";
        }
        return "AI — " + SafeLabel(request.Name, 100, "AI concept") + " — " + request.Id[..8];
    }

    public static string NamePreview(string name, string stage, bool includeDate, DateTimeOffset date, long? sequence = null)
    {
        if (stage is not ("Render" or "Refine" or "Board")) throw new InvalidDataException("Invalid image stage.");
        var datePart = includeDate ? " - " + date.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        var number = sequence?.ToString("D3", CultureInfo.InvariantCulture) ?? "###";
        return $"AVZ - {SafeLabel(name, 60, "Image")} - {stage}{datePart} - {number}";
    }

    private static string SafeLabel(string? name, int length, string fallback)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var label = new string((name ?? fallback).Where(c => !char.IsControl(c) && !invalid.Contains(c) && !"\\:{}[]|;<>?`~".Contains(c)).ToArray()).Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(label)) return fallback;
        if (label.Length <= length) return label;
        var end = StringInfo.ParseCombiningCharacters(label).LastOrDefault(i => i <= length);
        var shortened = label[..end].Trim().TrimEnd('.');
        return shortened.Length == 0 ? fallback : shortened;
    }
    public static string PrepareImportImage(string folder, RevitImageRequest request, int collision = 1, RevitImageRequest? previous = null)
    {
        var validated = ReadReceipt(folder);
        if (validated != request) throw new InvalidDataException("Return request changed.");
        var namedRequest = request.Naming is { } naming ? request with { Naming = naming with { Collision = collision } } : request;
        if (previous != null)
        {
            if (!CanUpdateBoard(request, previous)) throw new InvalidDataException("The board is from a different source.");
            namedRequest = namedRequest with { UpdatedViewName = ViewName(previous) };
        }
        var relative = ViewName(namedRequest) + Path.GetExtension(request.Image.Path);
        var path = ProjectStore.Resolve(folder,relative);
        if (!File.Exists(path)) File.Copy(ProjectStore.Resolve(folder,request.Image.Path),path,false);
        var info = ImageInfo.Read(path);
        var expectedFormat = request.Image.Path == "image.png" ? "png" : "jpeg";
        if (info.Format != expectedFormat || info.Width != request.Image.Width || info.Height != request.Image.Height ||
            ProjectStore.Hash(path) != request.Image.Sha256) throw new InvalidDataException("Import copy changed.");
        return path;
    }
    public static bool CanUpdateBoard(RevitImageRequest incoming, RevitImageRequest previous) =>
        incoming.Naming?.Stage == "Board" && previous.Naming?.Stage == "Board" && previous.Status == "imported" &&
        !string.IsNullOrWhiteSpace(previous.RevitViewId) &&
        (incoming.DocumentFingerprint != null
            ? incoming.DocumentFingerprint == previous.DocumentFingerprint && !string.IsNullOrWhiteSpace(incoming.SourceViewId) &&
              incoming.SourceViewId == previous.SourceViewId
            : previous.DocumentFingerprint == null && incoming.ProjectId == previous.ProjectId);

    public static IEnumerable<RevitImageRequest> PreviousBoards(string queueRoot, RevitImageRequest incoming) =>
        PreviousBoards(ReadInbox(queueRoot).Select(entry => entry.Request), incoming);

    public static IEnumerable<RevitImageRequest> PreviousBoards(IEnumerable<RevitImageRequest> receipts, RevitImageRequest incoming)
    {
        if (incoming.Naming?.Stage != "Board") return [];
        return receipts.Where(receipt => CanUpdateBoard(incoming, receipt))
            .OrderByDescending(receipt => receipt.Naming!.QueuedUtc).ThenByDescending(receipt => receipt.Naming!.Sequence).DistinctBy(receipt => receipt.RevitViewId);
    }

    public static (string Folder, RevitImageRequest Request)[] ReadInbox(string queueRoot)
    {
        if (!Directory.Exists(queueRoot)) return [];
        var entries = new List<(string Folder, RevitImageRequest Request, DateTime Modified)>();
        foreach (var folder in Directory.EnumerateDirectories(queueRoot))
        {
            if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out _)) continue;
            try
            {
                var receipt = ReadReceipt(folder);
                if (receipt.Id == Path.GetFileName(folder))
                    entries.Add((folder, receipt, File.GetLastWriteTimeUtc(ProjectStore.Resolve(folder, "request.json"))));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) { }
        }
        // Polling needs only routing metadata. Image bytes are verified after explicit confirmation.
        return entries.OrderByDescending(entry => entry.Modified).Select(entry => (entry.Folder, entry.Request)).ToArray();
    }

    public static string QueueRoot => CapturePreferences.ForCurrentUser().GetInboxRoot();

    public static (string Folder, RevitImageRequest Request)[] ReadCurrentInboxes() =>
        CapturePreferences.ForCurrentUser().GetInboxReadRoots().SelectMany(ReadAvailableInbox)
            .OrderByDescending(entry => entry.Request.Naming?.QueuedUtc ?? DateTimeOffset.MinValue).ToArray();
    private static (string Folder, RevitImageRequest Request)[] ReadAvailableInbox(string root)
    {
        try { return ReadInbox(root); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public static string Enqueue(string root, string imagePath, string name, string? queueRoot = null, RevitImageNaming? naming = null)
    {
        var project = ProjectStore.Load(root); var input = ProjectStore.Resolve(root, imagePath); var info = ImageInfo.Read(input);
        if (queueRoot == null)
        {
            var preferences = CapturePreferences.ForCurrentUser();
            queueRoot = preferences.GetInboxRoot();
            if (!Directory.Exists(queueRoot) && !string.Equals(queueRoot, preferences.DefaultInboxRoot, StringComparison.OrdinalIgnoreCase))
                throw new DirectoryNotFoundException("The configured Revit handoff folder is unavailable.");
        }
        Directory.CreateDirectory(queueRoot);
        if (naming != null)
        {
            var queued = DateTimeOffset.UtcNow;
            _ = NamePreview(name, naming.Stage, naming.IncludeDate, queued);
            naming = naming with { QueuedUtc = queued, Sequence = ReserveSequence(queueRoot) };
        }
        var id = Guid.NewGuid().ToString("N"); var folder = ProjectStore.Resolve(queueRoot, id); Directory.CreateDirectory(folder);
        var relative = info.Format == "png" ? "image.png" : "image.jpg";
        File.Copy(input, ProjectStore.Resolve(folder, relative));
        var request = new RevitImageRequest(1, id, project.Id, project.SourceView.DocumentFingerprint, project.SourceView.ViewUniqueId,
            string.IsNullOrWhiteSpace(name) ? "AI concept" : name[..Math.Min(100, name.Length)], new(relative, ProjectStore.Hash(input), info.Width, info.Height), Naming: naming);
        Write(folder, request); return folder;
    }
    private static long ReserveSequence(string queueRoot)
    {
        using var writer = ProjectStore.AcquireWriter(queueRoot);
        var path = ProjectStore.Resolve(queueRoot, "delivery-sequence.txt");
        var next = File.Exists(path) ? checked(long.Parse(File.ReadAllText(path), CultureInfo.InvariantCulture) + 1) : 1;
        var temporary = ProjectStore.Resolve(queueRoot, "delivery-sequence.tmp");
        try
        {
            File.WriteAllText(temporary, next.ToString(CultureInfo.InvariantCulture));
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
        return next;
    }

    public static RevitImageRequest Load(string folder)
    {
        var value = ReadReceipt(folder);
        var image = ProjectStore.Resolve(folder, value.Image.Path); var info = ImageInfo.Read(image);
        if (value.Image.Sha256 != ProjectStore.Hash(image) || info.Width != value.Image.Width || info.Height != value.Image.Height) throw new InvalidDataException("Return image changed.");
        return value;
    }
    public static RevitImageRequest ReadReceipt(string folder)
    {
        var path = ProjectStore.Resolve(folder, "request.json");
        if (new FileInfo(path).Length > 16384) throw new InvalidDataException("Return request too large.");
        var value = JsonSerializer.Deserialize<RevitImageRequest>(File.ReadAllText(path), ProjectStore.Json) ?? throw new InvalidDataException();
        if (value.Version != 1 || !Guid.TryParseExact(value.Id,"N",out _) || !Guid.TryParse(value.ProjectId,out _) ||
            value.Name == null || value.Name.Length is < 1 or > 100 || value.Status is not ("pending" or "imported" or "declined" or "failed") ||
            value.DocumentFingerprint != null && (value.DocumentFingerprint.Length != 64 || !value.DocumentFingerprint.All(Uri.IsHexDigit)) ||
            value.Naming is { } naming && (naming.Stage is not ("Render" or "Refine" or "Board") || naming.Sequence < 1 || naming.QueuedUtc == default || naming.Collision < 1) ||
            value.UpdatedViewName is { } updatedName && (value.Naming?.Stage != "Board" || value.Status != "imported" ||
                updatedName.Length is < 1 or > 120 || !updatedName.StartsWith("AVZ - ", StringComparison.Ordinal) ||
                SafeLabel(updatedName, 120, "") != updatedName) ||
            value.Image == null || value.Image.Path is not ("image.png" or "image.jpg")) throw new InvalidDataException("Invalid return request.");
        return value;
    }

    public static void Write(string folder, RevitImageRequest request)
    {
        var temp = ProjectStore.Resolve(folder, "request.tmp");
        File.WriteAllText(temp, JsonSerializer.Serialize(request, ProjectStore.Json)); File.Move(temp, ProjectStore.Resolve(folder,"request.json"),true);
    }
}
