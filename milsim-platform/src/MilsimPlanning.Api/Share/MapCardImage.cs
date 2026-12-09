using System.Globalization;
using System.Reflection;
using MilsimPlanning.Api.Maps;
using SkiaSharp;

namespace MilsimPlanning.Api.Share;

/// <summary>One satellite tile, placed on the card. X and Y are the tile's top left corner in card pixels.</summary>
public sealed record CardTile(int Z, long X, long Y, float Left, float Top);

/// <summary>
/// The C04 board's link preview (#1149): the area on Satellite, with the side and the event in words
/// on it. Pure work on bytes, so the tests call it directly.
///
/// <para><b>WHY SKIA, AND WHY THIS FONT.</b> Words in a picture need a rasteriser, and SkiaSharp (MIT) is
/// already in the image for the PDF trace layer (#1029). Hex chose it on 2026-12-08. Inter (SIL OFL 1.1)
/// is the app's own UI font; its licence is <c>Fonts/OFL.txt</c>, next to the font files. The fonts are
/// embedded in the assembly, so the container needs no font package and no path.</para>
///
/// <para><b>NOTHING DRAWN BY THE LEADER IS ON THE CARD.</b> No AO outline, no points, no zones, no
/// routes. Points and zones carry audiences, and a leaders-only point must never reach a Facebook
/// post. Only the satellite imagery around the AO is drawn, which is no more than the field's
/// name in the description already says.</para>
/// </summary>
public static class MapCardImage
{
    public const int Width = PreviewImage.Width;
    public const int Height = PreviewImage.Height;
    public const int TileSize = 256;

    /* The text block, in card pixels. The bar is the side's colour, as on the board. */
    public const float Margin = 64;
    public const float BarWidth = 10;
    public const float TextLeft = Margin + BarWidth + 22;
    public const float TextMaxWidth = Width - TextLeft - Margin;
    public const float TitleSize = 60;
    public const float LineSize = 34;
    public const float TitleBaseline = Height - Margin - LineSize - 26;
    public const float LineBaseline = Height - Margin;

    /// <summary>What every title ends with. A long side name gives way; this does not.</summary>
    public const string TitleSuffix = " · BLUFOR";
    public const string Ellipsis = "…";

    private static readonly SKTypeface Bold = LoadFont("Inter-Bold.ttf");
    private static readonly SKTypeface Regular = LoadFont("Inter-Regular.ttf");

    public static SKFont TitleFont() => new(Bold, TitleSize) { Subpixel = true, Edging = SKFontEdging.Antialias };
    public static SKFont LineFont() => new(Regular, LineSize) { Subpixel = true, Edging = SKFontEdging.Antialias };

    private static SKTypeface LoadFont(string file)
    {
        Assembly asm = typeof(MapCardImage).Assembly;
        string name = asm.GetManifestResourceNames().Single(n => n.EndsWith("." + file, StringComparison.Ordinal));
        using Stream s = asm.GetManifestResourceStream(name)!;
        return SKTypeface.FromStream(s) ?? throw new InvalidOperationException($"The embedded font {file} did not load.");
    }

    /// <summary>
    /// The zoom and the tiles that fill the card around the box. The same rule as the web's AO preview
    /// (<c>web/src/lib/mapPack.ts</c> <c>preview</c>): the deepest zoom, 16 at most, where the box with a
    /// quarter to spare fits the card.
    /// </summary>
    public static IReadOnlyList<CardTile> Frame(MapPackService.Box b)
    {
        int z = 16;
        for (; z > 1; z--)
        {
            (double x0, double y0) = WorldPx(b.West, b.North, z);
            (double x1, double y1) = WorldPx(b.East, b.South, z);
            if ((x1 - x0) * 1.25 <= Width && (y1 - y0) * 1.25 <= Height) break;
        }
        (double cx, double cy) = WorldPx((b.West + b.East) / 2, (b.South + b.North) / 2, z);
        double ox = cx - (Width / 2.0), oy = cy - (Height / 2.0);
        long last = (1L << z) - 1;
        var tiles = new List<CardTile>();
        for (long tx = (long)Math.Floor(ox / TileSize); tx <= (long)Math.Floor((ox + Width) / TileSize); tx++)
        {
            for (long ty = (long)Math.Floor(oy / TileSize); ty <= (long)Math.Floor((oy + Height) / TileSize); ty++)
            {
                if (tx < 0 || ty < 0 || tx > last || ty > last) continue;
                tiles.Add(new CardTile(z, tx, ty, (float)((tx * TileSize) - ox), (float)((ty * TileSize) - oy)));
            }
        }
        return tiles;
    }

    private static (double X, double Y) WorldPx(double lon, double lat, int z)
    {
        double scale = TileSize * Math.Pow(2, z);
        double r = Math.Clamp(lat, -MapPackService.MercatorLatLimit, MapPackService.MercatorLatLimit) * Math.PI / 180.0;
        double x = (lon + 180.0) / 360.0 * scale;
        double y = (1 - (Math.Log(Math.Tan(r) + (1 / Math.Cos(r))) / Math.PI)) / 2 * scale;
        return (x, y);
    }

    /// <summary>
    /// The second line: the event and the dates, as the board writes them ("OP: KESTREL RIDGE · Dec 12–13").
    /// </summary>
    public static string Line(string? eventName, DateOnly? starts, DateOnly? ends)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(eventName)) parts.Add(eventName.Trim());
        if (starts is DateOnly s)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            string from = s.ToString("MMM d", c);
            /* "Dec 12–13" in one month, "Dec 31 – Jan 1" across two. A one-day event is one date. */
            if (ends is not DateOnly e || e <= s) parts.Add(from);
            else if (e.Month == s.Month && e.Year == s.Year) parts.Add($"{from}–{e.Day}");
            else parts.Add($"{from} – {e.ToString("MMM d", c)}");
        }
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// THE TRUNCATION RULE (#1149, open question 4). Text in a picture cannot reflow, so each line is one
    /// line. The title keeps " · BLUFOR" whole and the side name gives way, ending in "…". The second
    /// line ends in "…" too. A cut falls between whole characters, never inside an accent or an emoji.
    /// </summary>
    public static string FitTitle(string sideName, SKFont font, float maxWidth = TextMaxWidth)
    {
        string side = sideName.Trim();
        if (font.MeasureText(side + TitleSuffix) <= maxWidth) return side + TitleSuffix;
        return Shorten(side, font, maxWidth - font.MeasureText(TitleSuffix)) + TitleSuffix;
    }

    /// <summary>The second line, cut to the width with "…" when it is too long.</summary>
    public static string FitLine(string text, SKFont font, float maxWidth = TextMaxWidth) =>
        font.MeasureText(text) <= maxWidth ? text : Shorten(text, font, maxWidth);

    private static string Shorten(string text, SKFont font, float maxWidth)
    {
        int[] cuts = StringInfo.ParseCombiningCharacters(text);
        for (int n = cuts.Length - 1; n > 0; n--)
        {
            string candidate = text[..cuts[n]].TrimEnd() + Ellipsis;
            if (font.MeasureText(candidate) <= maxWidth) return candidate;
        }
        return Ellipsis;
    }

    /// <summary>
    /// True when the font has a glyph for every character. Inter covers Latin, Greek and Cyrillic. A
    /// name in another script would draw as empty boxes, which looks broken, so the caller sends the
    /// flat card instead and Facebook still prints the name beside it.
    /// </summary>
    public static bool CanDraw(string text, SKFont font)
    {
        string visible = new(text.Where(ch => !char.IsWhiteSpace(ch)).ToArray());
        return visible.Length == 0 || font.GetGlyphs(visible).All(g => g != 0);
    }

    /// <summary>The card as a PNG: tiles under, a dark fade at the foot, the bar and the two lines.</summary>
    public static byte[] Png(IReadOnlyList<(CardTile Tile, SKBitmap Bitmap)> tiles, string sideName, string line, string sideColorHex)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas canvas = surface.Canvas;
        canvas.Clear(new SKColor(0x11, 0x14, 0x18));

        var sampling = new SKSamplingOptions(SKFilterMode.Linear);
        foreach ((CardTile t, SKBitmap bmp) in tiles)
        {
            using SKImage img = SKImage.FromBitmap(bmp);
            canvas.DrawImage(img, SKRect.Create(t.Left, t.Top, TileSize, TileSize), sampling);
        }

        /* The fade makes white words readable on any ground: snow, sand or forest. Both ends are the
         * same dark colour; SKColors.Transparent is transparent WHITE, and fading from it greys the map. */
        using (var fade = new SKPaint())
        {
            fade.Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, Height * 0.42f), new SKPoint(0, Height),
                [new SKColor(0x0B, 0x0D, 0x10, 0x00), new SKColor(0x0B, 0x0D, 0x10, 0xE6)], SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, Width, Height, fade);
        }

        using SKFont title = TitleFont();
        using SKFont small = LineFont();
        float top = TitleBaseline - TitleSize * 0.78f;
        float bottom = string.IsNullOrEmpty(line) ? TitleBaseline + 8 : LineBaseline + 8;
        using (var bar = new SKPaint { Color = ParseColor(sideColorHex), IsAntialias = true })
        {
            canvas.DrawRoundRect(SKRect.Create(Margin, top, BarWidth, bottom - top), 3, 3, bar);
        }

        using (var white = new SKPaint { Color = SKColors.White, IsAntialias = true })
        {
            canvas.DrawText(FitTitle(sideName, title), TextLeft, TitleBaseline, SKTextAlign.Left, title, white);
        }
        if (!string.IsNullOrEmpty(line))
        {
            using var grey = new SKPaint { Color = new SKColor(0xD8, 0xDC, 0xE2), IsAntialias = true };
            canvas.DrawText(FitLine(line, small), TextLeft, LineBaseline, SKTextAlign.Left, small, grey);
        }

        using SKImage image = surface.Snapshot();
        using SKData png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static SKColor ParseColor(string hex) =>
        SKColor.TryParse(hex, out SKColor c) ? c.WithAlpha(0xFF) : new SKColor(0x2E, 0xC4, 0xB6);
}
