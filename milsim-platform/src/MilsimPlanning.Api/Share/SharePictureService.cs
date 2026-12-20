using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Maps;
using SkiaSharp;

namespace MilsimPlanning.Api.Share;

/// <summary>
/// The picture behind <c>/join/{slug}/card.png</c> (#1149): the map card when the side has an AO, and
/// the flat card (#1004) when it has none or the map cannot be drawn.
///
/// <para><b>THE FLAT CARD IS THE FALLBACK, NEVER AN ERROR.</b> A shared link with no picture is how a
/// post looks broken, and the leader cannot tell why. So no AO, a tile server that is down, a tile that
/// is not an image, or a name the font cannot draw all give the flat card. A half drawn map is worse
/// than the flat card, so one missing tile is enough.</para>
/// </summary>
public sealed class SharePictureService(AppDbContext db, IHttpClientFactory http, IMemoryCache cache, IConfiguration config, ILogger<SharePictureService> log)
{
    /* A tile is about 20-60 KiB. Anything far past that is not a tile, and the page is public. */
    private const int MaxTileBytes = 2 * 1024 * 1024;

    /* SATELLITE ONLY, from the one map host Planning allows. A leader's own event map is a URL the
     * leader typed, and this route is anonymous: fetching it here would let anybody with the link
     * make Planning call that host. The board draws the card on Satellite anyway. */
    private string TileBase => (config["Map:TileBase"] ?? Middleware.MapTileHost).TrimEnd('/');

    public async Task<byte[]?> PngAsync(string slug, CancellationToken ct)
    {
        var plan = await db.FactionPlans.AsNoTracking()
            .Where(p => p.JoinSlug == slug)
            .Select(p => new { p.SideName, p.SideColor, p.EventName, p.StartsOn, p.EndsOn, p.AoBoundaryGeoJson })
            .FirstOrDefaultAsync(ct);
        if (plan is null) return null;

        string color = plan.SideColor ?? "#2EC4B6";
        MapPackService.Box? box = SafeBounds(plan.AoBoundaryGeoJson);
        if (box is null) return PreviewImage.Png(color);

        string line = MapCardImage.Line(plan.EventName, plan.StartsOn, plan.EndsOn);
        using (SKFont title = MapCardImage.TitleFont())
        using (SKFont small = MapCardImage.LineFont())
        {
            if (!MapCardImage.CanDraw(plan.SideName + MapCardImage.TitleSuffix, title) || !MapCardImage.CanDraw(line, small))
                return PreviewImage.Png(color);
        }

        /* KEYED ON WHAT IS DRAWN, so a renamed side or a moved AO draws again at once. Scrapers ask
         * for the same picture many times, and each draw fetches up to 24 tiles. */
        string key = "share-card:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join('\n', slug, plan.SideName, color, line, plan.AoBoundaryGeoJson, TileBase))));
        if (cache.TryGetValue(key, out byte[]? hit) && hit is not null) return hit;

        IReadOnlyList<CardTile> frame = MapCardImage.Frame(box.Value);
        List<SKBitmap?> bitmaps = [.. await Task.WhenAll(frame.Select(t => FetchAsync(t, ct)))];
        try
        {
            if (bitmaps.Any(b => b is null))
            {
                /* A short memory for a failure: the tile server may be back in a minute, and a
                 * scraper that asks again should get the map then. */
                byte[] flat = PreviewImage.Png(color);
                cache.Set(key, flat, TimeSpan.FromMinutes(5));
                return flat;
            }
            byte[] png = MapCardImage.Png([.. frame.Zip(bitmaps, (t, b) => (t, b!))], plan.SideName, line, color);
            cache.Set(key, png, TimeSpan.FromHours(1));
            return png;
        }
        finally
        {
            foreach (SKBitmap? b in bitmaps) b?.Dispose();
        }
    }

    /// <summary>
    /// The same picture as a JPEG, which is what og:image names.
    ///
    /// <para><b>WHY A JPEG.</b> Satellite imagery as a PNG is about 1.4 MB. WhatsApp draws no picture at
    /// all for an og:image over about 300 KB, and the C04 board lists WhatsApp. As a JPEG the card is a
    /// fraction of that. The PNG route stays, for posts Facebook has already scraped.</para>
    /// </summary>
    public async Task<byte[]?> JpegAsync(string slug, CancellationToken ct)
    {
        byte[]? png = await PngAsync(slug, ct);
        if (png is null) return null;
        string key = "share-card-jpg:" + Convert.ToHexString(SHA256.HashData(png));
        return cache.GetOrCreate(key, e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            using SKBitmap bmp = SKBitmap.Decode(png);
            using SKImage img = SKImage.FromBitmap(bmp);
            using SKData jpg = img.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
            return jpg.ToArray();
        })!;
    }

    public const int JpegQuality = 82;

    private async Task<SKBitmap?> FetchAsync(CardTile t, CancellationToken ct)
    {
        string url = $"{TileBase}/usgs/imagery/{t.Z}/{t.Y}/{t.X}";
        try
        {
            /* The map-tiles client: PublicOnlyConnect, no redirects, an 8 second limit. */
            using HttpResponseMessage res = await http.CreateClient(HttpTileFetcher.ClientName)
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!res.IsSuccessStatusCode) return null;
            if (res.Content.Headers.ContentLength > MaxTileBytes) return null;
            byte[] bytes = await res.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length > MaxTileBytes) return null;
            /* A tile server, a proxy or a captive portal can answer anything. Not an image, or an
             * image far bigger than a tile, is a missing tile. */
            using SKData data = SKData.CreateCopy(bytes);
            using SKCodec? codec = SKCodec.Create(data);
            if (codec is null || (long)codec.Info.Width * codec.Info.Height > 1024 * 1024) return null;
            return SKBitmap.Decode(codec);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogInformation("Link preview tile {Url} failed: {Error}", url, ex.Message);
            return null;
        }
    }

    /// <summary>An AO the editor saved in a shape this cannot read is no AO, not a broken picture.</summary>
    private static MapPackService.Box? SafeBounds(string? geoJson)
    {
        try { return MapPackService.Bounds(geoJson); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or IndexOutOfRangeException or KeyNotFoundException) { return null; }
    }
}
