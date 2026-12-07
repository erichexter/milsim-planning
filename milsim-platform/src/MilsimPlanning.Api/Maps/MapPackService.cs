using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Maps;

public sealed record PackEstimate(int Tiles, long Bytes, bool Warn, bool TopZoomDropped, int EffectiveMaxZoom);
public sealed record TileTestResult(bool Passed, DateTimeOffset At, int MinZoom, int MaxZoom, string? Error);

/// <summary>
/// MP1, the side's map at a glance (#1027): what is drawn, the base layer and its zoom range, the
/// offline pack the players will download, and the last tile test.
/// </summary>
public sealed record MapSummary(
    bool HasAo,
    double AreaKm2,
    string BaseLayer,
    int MinZoom,
    int MaxZoom,
    int MinZoomAllowed,
    int MaxZoomAllowed,
    PackEstimate? Pack,
    TileTestResult? TileTest,
    string GridMode,
    int Points,
    int Zones,
    int LeadersOnly,
    int Routes);

public sealed record PackRangeIn(int MinZoom, int MaxZoom);

/// <summary>Fetches one tile, so the tile test can be run against a fake tile server in tests.</summary>
public interface ITileFetcher
{
    /// <summary>Null when the tile came back as an image; otherwise what went wrong.</summary>
    Task<string?> FetchAsync(string url, CancellationToken ct);
}

public sealed class HttpTileFetcher(IHttpClientFactory http) : ITileFetcher
{
    public const string ClientName = "map-tiles";

    public async Task<string?> FetchAsync(string url, CancellationToken ct)
    {
        try
        {
            using HttpResponseMessage res = await http.CreateClient(ClientName).GetAsync(url, ct);
            if (!res.IsSuccessStatusCode) return $"the tile server answered {(int)res.StatusCode}";
            string? type = res.Content.Headers.ContentType?.MediaType;
            if (type is null || !(type.StartsWith("image/") || type == "application/octet-stream"))
                return $"the tile server sent {type ?? "no content type"}, not an image";
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return "the tile server did not answer";
        }
    }
}


/// <summary>
/// The offline map pack (README "Map pack", review 2 M6 and Minor 21).
///
/// <para><b>THE NUMBERS ARE TRACKING'S</b>, ported from airsoft-app@10db35a
/// <c>apps/android/app/src/main/kotlin/com/airsoft/field/map/OfflineTiles.kt</c> and <c>AoCamera.kt</c>:
/// the region is the AO's bounding box padded by 12% a side (at least 0.00045°), the count is the
/// slippy-map tiles that box touches at each zoom, a tile weighs 50 KiB, megabytes are decimal, a
/// pack above 12,000 tiles asks the leader to confirm, and above 40,000 the top zoom is lowered
/// until it fits. Players' phones run the same arithmetic, so the number here is the one they see.</para>
///
/// <para><b>THE ZOOM RANGE FOLLOWS THE BASE LAYER.</b> Tracking's satellite pack stops at zoom 16, so the
/// range is 13 to 16 for Satellite. Only the leader's own event map goes to 18, inside that map's
/// own zooms (Tracking's <c>eventZoomRange</c>).</para>
///
/// <para><b>THE TILE TEST</b> asks the base layer for the tile at the AO's center at the lowest and the
/// highest zoom of the range, when the base layer or the range is saved and on request. A layer that
/// answers at 13 and not at 16 is the common failure, and players would otherwise find it on the field.</para>
/// </summary>
public sealed class MapPackService(AppDbContext db, IPlanAccess access, IActivityLog activity, ITileFetcher tiles, IConfiguration config, TimeProvider clock)
{
    public const long BytesPerTile = 51_200; // 50 KiB, OfflineTiles.AVERAGE_TILE_BYTES
    public const int WarnTiles = 12_000, HardCapTiles = 40_000;
    public const int MinPackZoom = 13, SatelliteMaxZoom = 16, EventMapMaxZoom = 18;
    public const double Padding = 0.12, MinHalfSpanDeg = 0.00045, MercatorLatLimit = 85.05112878;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private string TileBase => (config["Map:TileBase"] ?? Middleware.MapTileHost).TrimEnd('/');

    public async Task<MapSummary> SummaryAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        return await SummaryTrustedAsync(planId, ct);
    }

    /// <summary>The same summary with no access check, for the map check that the scheduler runs (#1054). No route calls it.</summary>
    public async Task<MapSummary> SummaryTrustedAsync(Guid planId, CancellationToken ct)
    {
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        return await SummarizeAsync(plan, ct);
    }

    public async Task<MapSummary> SetRangeAsync(Guid planId, PackRangeIn req, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == planId, ct);
        (int lo, int hi) = Allowed(plan);
        if (req.MinZoom < lo || req.MaxZoom > hi || req.MinZoom > req.MaxZoom)
            throw Problems.Invalid("badZoomRange", plan.BasemapJson is null
                ? $"Satellite packs go from zoom {lo} to {hi}, lowest first."
                : $"Your event map packs go from zoom {lo} to {hi}, lowest first.");
        plan.MapMinZoom = req.MinZoom;
        plan.MapMaxZoom = req.MaxZoom;
        activity.Record(planId, "map.packRangeSet", $"{req.MinZoom}-{req.MaxZoom}");
        if (Bounds(plan.AoBoundaryGeoJson) is not null) await RunTileTestAsync(plan, ct);
        await db.SaveChangesAsync(ct);
        return await SummarizeAsync(plan, ct);
    }

    public async Task<MapSummary> TileTestAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == planId, ct);
        if (Bounds(plan.AoBoundaryGeoJson) is null)
            throw new ApiProblemException(409, "noAo", "Draw the AO first. The tile test loads the tile at its center.");
        await RunTileTestAsync(plan, ct);
        await db.SaveChangesAsync(ct);
        return await SummarizeAsync(plan, ct);
    }

    /// <summary>
    /// After the base layer is saved (the editor's PUT basemap; access already checked there): keep the
    /// range inside what the new layer allows, then test it when there is an AO.
    /// </summary>
    public async Task AfterBaseLayerSavedAsync(Guid planId, CancellationToken ct)
    {
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == planId, ct);
        (int lo, int hi) = Allowed(plan);
        plan.MapMaxZoom = Math.Clamp(plan.MapMaxZoom, lo, hi);
        plan.MapMinZoom = Math.Clamp(plan.MapMinZoom, lo, plan.MapMaxZoom);
        if (Bounds(plan.AoBoundaryGeoJson) is not null) await RunTileTestAsync(plan, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The zooms the base layer allows: 13–16 for Satellite; the event map's own zooms inside 13–18.</summary>
    public static (int Lo, int Hi) Allowed(FactionPlan plan)
    {
        if (EventMap(plan) is not { } map) return (MinPackZoom, SatelliteMaxZoom);
        int hi = Math.Max(Math.Min(map.MaxZoom, EventMapMaxZoom), MinPackZoom);
        int lo = Math.Min(Math.Max(MinPackZoom, map.MinZoom), hi);
        return (lo, hi);
    }

    private static EventBasemapDto? EventMap(FactionPlan plan) =>
        plan.BasemapJson is null ? null : JsonSerializer.Deserialize<EventBasemapDto>(plan.BasemapJson, Json);

    private async Task RunTileTestAsync(FactionPlan plan, CancellationToken ct)
    {
        Box b = Bounds(plan.AoBoundaryGeoJson)!.Value;
        double lat = (b.South + b.North) / 2, lon = (b.West + b.East) / 2;
        string template = EventMap(plan)?.TileUrl ?? $"{TileBase}/usgs/imagery/{{z}}/{{y}}/{{x}}";

        string? error = null;
        foreach (int z in new[] { plan.MapMinZoom, plan.MapMaxZoom }.Distinct())
        {
            long x = TileX(lon, z), y = TileY(lat, z);
            string url = template.Replace("{z}", z.ToString()).Replace("{x}", x.ToString()).Replace("{y}", y.ToString()).Replace("{s}", "a");
            if (await tiles.FetchAsync(url, ct) is { } problem) { error = $"Zoom {z} failed: {problem}."; break; }
        }
        plan.TileTestPassed = error is null;
        plan.TileTestError = error;
        plan.TileTestAt = clock.GetUtcNow();
        activity.Record(plan.Id, "map.tileTest", error ?? $"passed ({plan.MapMinZoom}, {plan.MapMaxZoom})");
    }

    private async Task<MapSummary> SummarizeAsync(FactionPlan plan, CancellationToken ct)
    {
        Guid id = plan.Id;
        Box? bounds = Bounds(plan.AoBoundaryGeoJson);
        int pois = await db.MapPois.CountAsync(p => p.FactionPlanId == id, ct);
        int zones = await db.MapZones.CountAsync(z => z.FactionPlanId == id, ct);
        int leaders = await db.MapPois.CountAsync(p => p.FactionPlanId == id && p.LeadersOnly, ct)
                      + await db.MapZones.CountAsync(z => z.FactionPlanId == id && z.LeadersOnly, ct);
        int routes = await db.MapRoutes.CountAsync(r => r.FactionPlanId == id, ct);
        (int lo, int hi) = Allowed(plan);
        return new MapSummary(
            bounds is not null,
            bounds is null ? 0 : Math.Round(AreaKm2(plan.AoBoundaryGeoJson!), 2),
            plan.BasemapJson is null ? "Satellite" : "Event map",
            plan.MapMinZoom,
            plan.MapMaxZoom,
            lo,
            hi,
            bounds is { } bb ? Estimate(Pad(bb), plan.MapMinZoom, plan.MapMaxZoom) : null,
            plan.TileTestAt is { } at ? new TileTestResult(plan.TileTestPassed == true, at, plan.MapMinZoom, plan.MapMaxZoom, plan.TileTestError) : null,
            plan.GridMode.ToString(), pois, zones, leaders, routes);
    }

    public readonly record struct Box(double South, double West, double North, double East);

    /// <summary>The bounding box of the AO's outer ring, or null when there is no usable AO.</summary>
    public static Box? Bounds(string? geoJson)
    {
        if (geoJson is null) return null;
        JsonElement root = JsonDocument.Parse(geoJson).RootElement;
        JsonElement geom = root.TryGetProperty("geometry", out JsonElement g) ? g : root;
        if (!geom.TryGetProperty("coordinates", out JsonElement c) || c.GetArrayLength() == 0) return null;
        double s = double.PositiveInfinity, w = double.PositiveInfinity, n = double.NegativeInfinity, e = double.NegativeInfinity;
        foreach (JsonElement pos in c[0].EnumerateArray())
        {
            double lon = pos[0].GetDouble(), lat = pos[1].GetDouble();
            s = Math.Min(s, lat); n = Math.Max(n, lat); w = Math.Min(w, lon); e = Math.Max(e, lon);
        }
        return s <= n && w <= e ? new Box(s, w, n, e) : null;
    }

    /// <summary>Tracking's pack region: the box padded by 12% a side, at least 0.00045° (AoCamera.frame).</summary>
    public static Box Pad(Box b)
    {
        double px = Math.Max((b.East - b.West) * Padding, MinHalfSpanDeg);
        double py = Math.Max((b.North - b.South) * Padding, MinHalfSpanDeg);
        return new Box(b.South - py, b.West - px, b.North + py, b.East + px);
    }

    public static long TileX(double lon, int z) => (long)Math.Floor((lon + 180.0) / 360.0 * (1L << z));

    public static long TileY(double lat, int z)
    {
        double r = Math.Clamp(lat, -MercatorLatLimit, MercatorLatLimit) * Math.PI / 180.0;
        double t = Math.Tan(r);
        return (long)Math.Floor((1.0 - Math.Log(t + Math.Sqrt(t * t + 1.0)) / Math.PI) / 2.0 * (1L << z));
    }

    /// <summary>Exact tiles covering the box across the inclusive zoom range (OfflineTiles.tileCount).</summary>
    public static long TileCount(Box box, int minZoom, int maxZoom)
    {
        var b = new Box(Math.Max(-MercatorLatLimit, box.South), Math.Max(-180, box.West), Math.Min(MercatorLatLimit, box.North), Math.Min(180, box.East));
        if (b.East <= b.West || b.North <= b.South) return 0;
        long total = 0;
        for (int z = Math.Max(0, minZoom); z <= Math.Min(22, maxZoom); z++)
        {
            long last = (1L << z) - 1;
            long cx = Math.Min(last, TileX(b.East, z)) - Math.Max(0, TileX(b.West, z)) + 1;
            long cy = Math.Min(last, TileY(b.South, z)) - Math.Max(0, TileY(b.North, z)) + 1;
            if (cx > 0 && cy > 0) total += cx * cy;
        }
        return total;
    }

    /// <summary>The estimate, with the top zoom lowered until the pack fits the hard cap (OfflineTiles.eventZoomRange).</summary>
    public static PackEstimate Estimate(Box region, int minZoom, int maxZoom)
    {
        int hi = maxZoom;
        while (TileCount(region, minZoom, hi) > HardCapTiles && hi > minZoom) hi--;
        long tiles = TileCount(region, minZoom, hi);
        return new PackEstimate(
            (int)Math.Min(tiles, int.MaxValue),
            tiles * BytesPerTile,
            tiles > WarnTiles,
            hi < maxZoom,
            hi);
    }

    /// <summary>The AO's area on a local flat projection: plenty for an airsoft field, where the error is far under 1%.</summary>
    public static double AreaKm2(string geoJson)
    {
        JsonElement root = JsonDocument.Parse(geoJson).RootElement;
        JsonElement geom = root.TryGetProperty("geometry", out JsonElement g) ? g : root;
        var ring = geom.GetProperty("coordinates")[0].EnumerateArray().Select(p => (Lon: p[0].GetDouble(), Lat: p[1].GetDouble())).ToList();
        if (ring.Count < 3) return 0;
        double lat0 = ring.Average(p => p.Lat) * Math.PI / 180;
        const double R = 6371.0088;
        double sum = 0;
        for (int i = 0; i < ring.Count; i++)
        {
            var a = ring[i];
            var c = ring[(i + 1) % ring.Count];
            double ax = a.Lon * Math.PI / 180 * R * Math.Cos(lat0), ay = a.Lat * Math.PI / 180 * R;
            double cx = c.Lon * Math.PI / 180 * R * Math.Cos(lat0), cy = c.Lat * Math.PI / 180 * R;
            sum += ax * cy - cx * ay;
        }
        return Math.Abs(sum) / 2;
    }
}
