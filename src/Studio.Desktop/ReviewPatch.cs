using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Studio.Core;

namespace Studio.Desktop;

internal sealed class ReviewPatch
{
    private readonly ImageRegion area;
    private readonly ImageRegion crop;
    private readonly byte[] context;

    internal ReviewPatch(BitmapSource basis, ImageComment item)
    {
        area = ImageReview.Area(item);
        var margin = Math.Max(24, Math.Max(area.Width, area.Height) / 5);
        var units = Math.Max((area.Width + 2 * margin + 15) / 16, (area.Height + 2 * margin + 8) / 9);
        int width = units * 16, height = units * 9;
        if ((long)width * height > 8_000_000)
            throw new InvalidDataException("Select a smaller area for AI refinement.");
        crop = new(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
        var source = new FormatConvertedBitmap(basis, PixelFormats.Bgra32, null, 0);
        var sourcePixels = ReadPixels(source);
        context = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int sx = Math.Clamp(crop.X + x, 0, source.PixelWidth - 1);
            int sy = Math.Clamp(crop.Y + y, 0, source.PixelHeight - 1);
            Buffer.BlockCopy(sourcePixels, (sy * source.PixelWidth + sx) * 4, context, (y * width + x) * 4, 4);
        }
        Width = width; Height = height;
    }

    internal int Width { get; }
    internal int Height { get; }

    internal async Task<(byte[] Pixels, AiRun Run)> RenderAsync(OpenRouterImageClient client, string key, string instruction,
        decimal estimate, CancellationToken token)
    {
        var temp = Path.Combine(Path.GetTempPath(), "ArchViz-local-refine-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var png = Path.Combine(temp, "context.png");
            File.WriteAllBytes(png, Encode(BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgra32, null, context, Width * 4)));
            var root = Path.Combine(temp, "request");
            ProjectStore.Create(root, png, "Comment refinement");
            var prompt = $"Edit this architectural detail. The target rectangle starts at ({area.X-crop.X}, {area.Y-crop.Y}) " +
                $"and is {area.Width} × {area.Height} pixels on this {Width} × {Height} reference. " +
                "Preserve camera, geometry, openings and the entire framing. Keep context outside the target recognizable. " +
                "Return the image without added annotations or text. Requested change: " + instruction;
            var run = await client.Run(root, key, prompt, null, estimate, token).ConfigureAwait(false);
            if (run.Output is not { } output)
                throw new InvalidOperationException($"AI did not return an image ({run.ErrorCode ?? run.Status}).");
            var generated = PresentationRenderer.Decode(ProjectStore.Resolve(root, output.Path));
            if (Math.Abs((double)generated.PixelWidth / generated.PixelHeight - 16d/9) > .015)
                throw new InvalidDataException("AI draft did not preserve the crop aspect ratio.");
            var resized = new TransformedBitmap(generated, new ScaleTransform((double)Width / generated.PixelWidth, (double)Height / generated.PixelHeight));
            if (resized.PixelWidth != Width || resized.PixelHeight != Height)
                throw new InvalidDataException("AI draft could not be placed on the original pixel grid.");
            var bytes = ReadPixels(new FormatConvertedBitmap(resized, PixelFormats.Bgra32, null, 0));
            int left = area.X-crop.X, top = area.Y-crop.Y;
            CheckContext(bytes, left, top);
            var patch = new byte[area.Width * area.Height * 4];
            for (int y = 0; y < area.Height; y++)
                Buffer.BlockCopy(bytes, ((top + y) * Width + left) * 4, patch, y * area.Width * 4, area.Width * 4);
            return (patch, run);
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void CheckContext(byte[] result, int left, int top)
    {
        long difference = 0, samples = 0;
        for (int y = 2; y < Height-2; y += 4)
        for (int x = 2; x < Width-2; x += 4)
        {
            if (x >= left && x < left + area.Width && y >= top && y < top + area.Height) continue;
            int offset = (y * Width + x) * 4;
            for (int c = 0; c < 3; c++) difference += Math.Abs(result[offset+c] - context[offset+c]);
            samples += 3;
        }
        if (samples == 0 || difference > samples * 42)
            throw new InvalidDataException("AI changed the surrounding context too much to place this draft. Try a smaller area or a more specific comment.");
    }

    internal static byte[] ReadPixels(BitmapSource source)
    {
        var pixels = new byte[source.PixelWidth * source.PixelHeight * 4];
        source.CopyPixels(pixels, source.PixelWidth * 4, 0);
        return pixels;
    }

    internal static byte[] Encode(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
