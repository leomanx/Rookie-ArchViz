using System.Text.Json;
using Studio.Contracts;

namespace Studio.Core;

public sealed record ReviewPoint(int X, int Y);
public sealed record ImageComment(string Id, ImageAsset Basis, string Shape, ReviewPoint[] Points, string Instruction,
    ImageAsset? Draft = null, bool Accepted = false, string? Model = null, string? RunId = null, decimal? ActualUsd = null);

public static class ImageReview
{
    public const string FileName = "image-review.json";
    private const int Limit = 128;
    private sealed record ReviewDocument(int Version, string ProjectId, ImageComment[] Comments);

    public static ImageComment[] Load(string root)
    {
        var project = ProjectStore.Load(root);
        var path = ProjectStore.Resolve(root, FileName);
        if (!File.Exists(path)) return [];
        if (new FileInfo(path).Length > 2 * 1024 * 1024) throw new InvalidDataException("Review is too large.");
        var document = JsonSerializer.Deserialize<ReviewDocument>(File.ReadAllText(path), ProjectStore.Json);
        if (document is not { Version: 1 } || document.ProjectId != project.Id || document.Comments == null ||
            document.Comments.Length > Limit) throw new InvalidDataException("Invalid image review.");
        var assets = new Dictionary<string, ImageAsset>();
        var ids = new HashSet<string>();
        foreach (var comment in document.Comments)
        {
            ValidateComment(comment, project.Source.Width, project.Source.Height);
            if (!ids.Add(comment.Id)) throw new InvalidDataException("Duplicate comment.");
            ValidateAsset(comment.Basis);
            if (comment.Draft is { } draft) ValidateAsset(draft);
        }
        return document.Comments;

        void ValidateAsset(ImageAsset asset)
        {
            if (assets.TryGetValue(asset.Path, out var known))
            {
                if (known != asset) throw new InvalidDataException("Conflicting review asset metadata.");
                return;
            }
            var file = ProjectStore.Resolve(root, asset.Path);
            var info = ImageInfo.Read(file);
            if (info.Format != "png" || info.Width != asset.Width || info.Height != asset.Height ||
                ProjectStore.Hash(file) != asset.Sha256) throw new InvalidDataException("Review image changed.");
            assets.Add(asset.Path, asset);
        }
    }

    public static ImageComment Add(string root, byte[] basisPng, string shape, ReviewPoint[] points, string instruction)
    {
        using var writer = ProjectStore.AcquireWriter(root);
        var project = ProjectStore.Load(root);
        var existing = Load(root);
        if (existing.Length >= Limit) throw new InvalidDataException("Review comment limit reached.");
        var basis = StoreImage(root, basisPng, project.Source.Width, project.Source.Height);
        var comment = new ImageComment(Guid.NewGuid().ToString("D"), basis, shape, points, instruction.Trim());
        ValidateComment(comment, project.Source.Width, project.Source.Height);
        Save(root, project.Id, [..existing, comment]);
        return comment;
    }

    public static ImageComment SaveDraft(string root, ImageComment original, byte[] png, AiRun? ai = null) =>
        Update(root, original, current => !current.Accepted ? current with
        {
            Draft = StoreImage(root, png, current.Basis.Width, current.Basis.Height),
            Model = ai?.Model, RunId = ai?.Id, ActualUsd = ai?.ActualUsd
        } : throw new InvalidOperationException("Accepted drafts are immutable."));

    public static ImageComment Accept(string root, ImageComment original) =>
        Update(root, original, current => current.Draft != null
            ? current with { Accepted = true } : throw new InvalidDataException("Create a draft first."));

    private static ImageComment Update(string root, ImageComment original, Func<ImageComment, ImageComment> change)
    {
        using var writer = ProjectStore.AcquireWriter(root);
        var comments = Load(root);
        var index = Array.FindIndex(comments, item => item.Id == original.Id);
        if (index < 0 || comments[index].Basis != original.Basis || comments[index].Draft != original.Draft ||
            comments[index].Accepted != original.Accepted) throw new InvalidOperationException("Review changed. Reopen it.");
        var updated = change(comments[index]);
        comments[index] = updated;
        Save(root, ProjectStore.Load(root).Id, comments);
        return updated;
    }

    public static IEnumerable<string> AssetPaths(IEnumerable<ImageComment> comments) =>
        comments.SelectMany(c => c.Draft is { } draft ? new[] { c.Basis.Path, draft.Path } : [c.Basis.Path]).Distinct();

    public static byte[] ApplyTone(byte[] basis, int width, int height, ImageComment comment, ImageAdjustment adjustment)
    {
        ValidateComment(comment, width, height);
        var region = Area(comment);
        var result = ImageEdits.Render(basis, width, height, adjustment with { Region = region, RegionEffect = "none" });
        RestoreOutside(basis, result, width, comment, region);
        return result;
    }

    public static ImageRegion Area(ImageComment comment)
    {
        if (comment.Shape == "Pin") throw new InvalidDataException("Draw an area for a local edit.");
        var points = comment.Points;
        int left = points.Min(p => p.X), top = points.Min(p => p.Y);
        return new(left, top, points.Max(p => p.X) - left, points.Max(p => p.Y) - top);
    }

    public static byte[] ApplyPatch(byte[] basis, int width, int height, ImageComment comment, byte[] patch)
    {
        ValidateComment(comment, width, height);
        var region = Area(comment);
        if (basis.LongLength != (long)width * height * 4 || patch.LongLength != (long)region.Width * region.Height * 4)
            throw new InvalidDataException("Patch dimensions do not match the approved area.");
        var result = (byte[])basis.Clone();
        for (int y = 0; y < region.Height; y++)
            Buffer.BlockCopy(patch, y * region.Width * 4, result, ((region.Y + y) * width + region.X) * 4, region.Width * 4);
        RestoreOutside(basis, result, width, comment, region);
        return result;
    }

    private static void RestoreOutside(byte[] basis, byte[] result, int width, ImageComment comment, ImageRegion region)
    {
        if (comment.Shape == "Rectangle") return;
        int left = region.X, top = region.Y;
        var points = comment.Points;
        // Rasterize the polygon with the even-odd rule at pixel centers, then restore protected pixels.
        for (var y = top; y < top + region.Height; y++)
        {
            double centerY = y + .5;
            var crossings = new List<double>();
            for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
            {
                var a = points[i]; var b = points[j];
                if ((a.Y > centerY) != (b.Y > centerY))
                    crossings.Add(a.X + (b.X-a.X) * (centerY-a.Y) / (b.Y-a.Y));
            }
            crossings.Sort();
            int crossing = 0;
            for (var x = left; x < left + region.Width; x++)
            {
                while (crossing < crossings.Count && crossings[crossing] <= x + .5) crossing++;
                if (crossing % 2 == 0)
                    Buffer.BlockCopy(basis, (y * width + x) * 4, result, (y * width + x) * 4, 4);
            }
        }
    }

    private static void ValidateComment(ImageComment c, int width, int height)
    {
        if (c == null || !Guid.TryParseExact(c.Id, "D", out _) || string.IsNullOrWhiteSpace(c.Instruction) ||
            c.Instruction.Length > 2000 || c.Points == null || c.Points.Any(p => p == null || p.X < 0 || p.Y < 0 || p.X > width || p.Y > height) ||
            !ValidAsset(c.Basis, width, height) || (c.Draft != null && !ValidAsset(c.Draft, width, height)) || (c.Accepted && c.Draft == null))
            throw new InvalidDataException("Invalid review comment.");
        if (c.Shape == "Pin" && c.Points.Length == 1) return;
        if ((c.Shape == "Rectangle" && c.Points.Length == 2 || c.Shape == "Polygon" && c.Points.Length is >= 3 and <= 128) &&
            c.Points.Min(p => p.X) < c.Points.Max(p => p.X) && c.Points.Min(p => p.Y) < c.Points.Max(p => p.Y)) return;
        throw new InvalidDataException("Draw a valid comment area.");
    }

    private static bool ValidAsset(ImageAsset asset, int width, int height) =>
        asset?.Sha256 is { Length: 64 } hash && hash.All(Uri.IsHexDigit) && asset.Path == $"assets/review-{hash}.png" &&
        asset.Width == width && asset.Height == height && asset.ColorSpace == "sRGB";

    private static ImageAsset StoreImage(string root, byte[] png, int width, int height)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(png)).ToLowerInvariant();
        var relative = $"assets/review-{hash}.png";
        var path = ProjectStore.Resolve(root, relative);
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".partial";
            try
            {
                File.WriteAllBytes(temporary, png);
                var info = ImageInfo.Read(temporary);
                if (info != (width, height, "png")) throw new InvalidDataException("Invalid review snapshot.");
                File.Move(temporary, path);
            }
            finally { File.Delete(temporary); }
        }
        if (ProjectStore.Hash(path) != hash) throw new InvalidDataException("Review image changed.");
        return new(relative, hash, width, height);
    }

    private static void Save(string root, string projectId, ImageComment[] comments)
    {
        var temporary = ProjectStore.Resolve(root, "image-review.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new ReviewDocument(1, projectId, comments), ProjectStore.Json));
            File.Move(temporary, ProjectStore.Resolve(root, FileName), true);
        }
        finally { File.Delete(temporary); }
    }
}
