using Docnet.Core;
using Docnet.Core.Models;
using SkiaSharp;

namespace MilsimPlanning.Api.Maps;

/// <summary>The page as a picture, ready for pins: JPEG bytes and its size in pixels.</summary>
public sealed record TracePage(byte[] Jpeg, int Width, int Height);

/// <summary>One cut tile.</summary>
public sealed record TraceTile(int Z, long X, long Y, byte[] Png);

/// <summary>Thrown for a file that is not one we can trace from. The message is for the leader.</summary>
public sealed class TraceFileException(string message) : Exception(message);

/// <summary>
/// The PDF or picture to tiles (#1029). Pure work on bytes, with no database and no files, so it runs
/// on the trace worker's thread and the tests can call it directly.
///
/// <para><b>LIMITS, BECAUSE THE FILE IS A STRANGER'S.</b> A PDF can say its page is 200 inches wide and
/// a PNG can say it is 100,000 pixels square in a few kilobytes. So the page is rendered to at most
/// <see cref="MaxSide"/> pixels on its long side, only page 1 is read, a picture over
/// <see cref="MaxSourcePixels"/> is refused before it is decoded, and the caller runs all of it under
/// a time limit (<see cref="TraceWorker"/>).</para>
///
/// <para>PDFium (through Docnet) renders; Skia decodes pictures, warps and encodes. Neither needs a
/// system package: both ship their native library in the NuGet package.</para>
/// </summary>
public static class TraceRenderer
{
    public const int MaxSide = 4096;
    public const long MaxSourcePixels = 30_000_000;
    public const int TileSize = 256;
    public const int MaxTiles = 4000;
    public const int TopZoom = 18;

    public static bool IsPdf(ReadOnlySpan<byte> b) => b.Length >= 5 && b[..5].SequenceEqual("%PDF-"u8);
    public static bool IsPng(ReadOnlySpan<byte> b) => b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
    public static bool IsJpeg(ReadOnlySpan<byte> b) => b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;

    /// <summary>Page 1 of a PDF, or the picture, as a JPEG on white at most <see cref="MaxSide"/> px long.</summary>
    public static TracePage Render(byte[] source)
    {
        using SKBitmap bitmap = IsPdf(source) ? RenderPdf(source)
            : IsPng(source) || IsJpeg(source) ? DecodePicture(source)
            : throw new TraceFileException("The file is not a PDF, PNG or JPEG.");
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 88);
        return new TracePage(jpeg.ToArray(), bitmap.Width, bitmap.Height);
    }

    /// <summary>
    /// PDFium renders onto a transparent page; a field map is drawn for paper, so it goes onto white.
    /// The page size is read first at scale 1 (points), so the real render can be sized to fit.
    /// </summary>
    private static SKBitmap RenderPdf(byte[] source)
    {
        double scale;
        try
        {
            using (var probe = DocLib.Instance.GetDocReader(source, new PageDimensions(1.0)))
            {
                if (probe.GetPageCount() < 1) throw new TraceFileException("The PDF has no pages.");
                using var first = probe.GetPageReader(0);
                int w = first.GetPageWidth(), h = first.GetPageHeight();
                if (w <= 0 || h <= 0) throw new TraceFileException("The PDF's first page has no size.");
                scale = Math.Min(MaxSide / (double)Math.Max(w, h), 8.0);
            }

            using var doc = DocLib.Instance.GetDocReader(source, new PageDimensions(scale));
            using var page = doc.GetPageReader(0);
            int pw = page.GetPageWidth(), ph = page.GetPageHeight();
            byte[] bgra = page.GetImage();
            if (pw <= 0 || ph <= 0 || bgra.Length < pw * ph * 4) throw new TraceFileException("The PDF's first page did not render.");

            var info = new SKImageInfo(pw, ph, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            using var drawn = new SKBitmap(info);
            System.Runtime.InteropServices.Marshal.Copy(bgra, 0, drawn.GetPixels(), pw * ph * 4);
            var onWhite = new SKBitmap(pw, ph, SKColorType.Rgba8888, SKAlphaType.Opaque);
            using var canvas = new SKCanvas(onWhite);
            canvas.Clear(SKColors.White);
            using SKImage drawnImage = SKImage.FromBitmap(drawn);
            canvas.DrawImage(drawnImage, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
            return onWhite;
        }
        catch (Docnet.Core.Exceptions.DocnetException)
        {
            throw new TraceFileException("The PDF could not be read. Export it again, or upload the map as a PNG or JPEG.");
        }
    }

    private static SKBitmap DecodePicture(byte[] source)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(source)) ?? throw new TraceFileException("The picture could not be read.");
        SKImageInfo info = codec.Info;
        // Checked from the header, BEFORE decoding: decoding first is the bomb.
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > MaxSourcePixels)
            throw new TraceFileException($"The picture is too large. Use one under {MaxSourcePixels / 1_000_000} megapixels.");
        using SKBitmap full = SKBitmap.Decode(codec, info.WithColorType(SKColorType.Rgba8888).WithAlphaType(SKAlphaType.Premul))
            ?? throw new TraceFileException("The picture could not be read.");
        double scale = Math.Min(1.0, MaxSide / (double)Math.Max(full.Width, full.Height));
        int w = Math.Max(1, (int)Math.Round(full.Width * scale)), h = Math.Max(1, (int)Math.Round(full.Height * scale));
        var onWhite = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(onWhite);
        canvas.Clear(SKColors.White);
        using SKImage img = SKImage.FromBitmap(full);
        canvas.DrawImage(img, new SKRect(0, 0, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
        return onWhite;
    }

    /// <summary>The zoom range to cut: down to where one image pixel is one screen pixel, at most <see cref="TopZoom"/>.</summary>
    public static (int Min, int Max) Zooms(TraceFit fit, int width, int height)
    {
        int max = Math.Clamp((int)Math.Round(Math.Log2(1.0 / fit.Scale)), 10, TopZoom);
        int min = Math.Max(8, max - 8);
        while (max > min && Count(fit, width, height, min, max) > MaxTiles) max--;
        return (min, max);
    }

    /// <summary>The image's corners in world pixels at zoom 0: NW, NE, SE, SW of the image.</summary>
    public static (double U, double V)[] Corners(TraceFit fit, int width, int height) =>
        [fit.Apply(0, 0), fit.Apply(width, 0), fit.Apply(width, height), fit.Apply(0, height)];

    private static (long X0, long Y0, long X1, long Y1) Range((double U, double V)[] corners, int z)
    {
        // World pixels at zoom z are the zoom-0 numbers times 2^z.
        double minU = corners.Min(c => c.U) * Math.Pow(2, z), maxU = corners.Max(c => c.U) * Math.Pow(2, z);
        double minV = corners.Min(c => c.V) * Math.Pow(2, z), maxV = corners.Max(c => c.V) * Math.Pow(2, z);
        long last = (1L << z) - 1;
        return (Math.Max(0, (long)Math.Floor(minU / TileSize)), Math.Max(0, (long)Math.Floor(minV / TileSize)),
                Math.Min(last, (long)Math.Floor(maxU / TileSize)), Math.Min(last, (long)Math.Floor(maxV / TileSize)));
    }

    public static long Count(TraceFit fit, int width, int height, int min, int max)
    {
        var corners = Corners(fit, width, height);
        long n = 0;
        for (int z = min; z <= max; z++)
        {
            (long x0, long y0, long x1, long y1) = Range(corners, z);
            n += Math.Max(0, x1 - x0 + 1) * Math.Max(0, y1 - y0 + 1);
        }
        return n;
    }

    /// <summary>
    /// Cuts the tiles. Each tile draws the whole page through one matrix (image pixel to tile pixel),
    /// so Skia does the warp and the smoothing. The matrix is worked out in double and only the
    /// tile-sized result goes to Skia's floats.
    /// </summary>
    public static IEnumerable<TraceTile> Tiles(byte[] pageJpeg, TraceFit fit, int width, int height, int minZoom, int maxZoom, CancellationToken ct)
    {
        using SKImage page = SKImage.FromEncodedData(pageJpeg) ?? throw new TraceFileException("The page image could not be read.");
        var corners = Corners(fit, width, height);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        for (int z = minZoom; z <= maxZoom; z++)
        {
            double s = Math.Pow(2, z);
            (long x0, long y0, long x1, long y1) = Range(corners, z);
            for (long ty = y0; ty <= y1; ty++)
            for (long tx = x0; tx <= x1; tx++)
            {
                ct.ThrowIfCancellationRequested();
                var m = new SKMatrix(
                    (float)(s * fit.A), (float)(s * fit.B), (float)(s * fit.C - tx * TileSize),
                    (float)(s * fit.D), (float)(s * fit.E), (float)(s * fit.F - ty * TileSize),
                    0, 0, 1);
                using var surface = SKSurface.Create(new SKImageInfo(TileSize, TileSize, SKColorType.Rgba8888, SKAlphaType.Premul));
                SKCanvas canvas = surface.Canvas;
                canvas.Clear(SKColors.Transparent);
                canvas.SetMatrix(m);
                canvas.DrawImage(page, 0, 0, sampling);
                canvas.Flush();
                using SKImage tile = surface.Snapshot();
                using SKData png = tile.Encode(SKEncodedImageFormat.Png, 100);
                yield return new TraceTile(z, tx, ty, png.ToArray());
            }
        }
    }
}
