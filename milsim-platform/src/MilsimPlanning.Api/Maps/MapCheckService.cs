using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;

namespace MilsimPlanning.Api.Maps;

/// <summary>One check row: a key a program can match, the title and detail a person reads, and ok, warn or fail.</summary>
public sealed record MapCheckRow(string Key, string State, string Title, string Detail);

/// <summary>The map's rows of the send check (G01), and what the send leaves in Planning.</summary>
public sealed record MapCheck(IReadOnlyList<MapCheckRow> Rows, IReadOnlyList<string> NotSent);

/// <summary>
/// The map rows of G01's check, in ONE place (#1031). The MCP tool <c>validate_map</c>, the REST
/// <c>GET map/check</c> and, when it is built, the G01 page all read this, so an assistant and the
/// page cannot disagree about whether the map is ready.
///
/// <para>The rows are the board's: AO boundary, base layer tile test, map pack within Tracking
/// limits, names within Tracking's limits. "Not sent" lists the leaders-only points and zones, which
/// stay in Planning (review 2 M10), and so does the PDF trace layer (review 2 M9).</para>
///
/// <para>This reads only. The tile test is RUN by <see cref="MapPackService.TileTestAsync"/>; this
/// reports its last result, so reading the check never calls a tile server.</para>
/// </summary>
public sealed class MapCheckService(AppDbContext db, IPlanAccess access, MapPackService pack)
{
    /// <summary>Tracking's label limit for points, zones and routes (Planning enforces the same on save).</summary>
    public const int TrackingLabelMax = MapService.LabelMax;

    /// <summary>Tracking's limit for a platoon or squad label (G01).</summary>
    public const int TrackingUnitLabelMax = 32;

    public async Task<MapCheck> CheckAsync(Guid planId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        MapSummary s = await pack.SummaryAsync(planId, ct);
        var rows = new List<MapCheckRow>
        {
            s.HasAo
                ? new("ao", "ok", "AO boundary", $"Drawn · {s.AreaKm2.ToString("0.##", CultureInfo.InvariantCulture)} km²")
                : new("ao", "fail", "AO boundary", "Not drawn. Draw the AO on the map."),
            TileRow(s),
            PackRow(s),
            await NamesRowAsync(planId, ct),
        };

        var notSent = new List<string>();
        List<string> leaderPoints = await db.MapPois.AsNoTracking().Where(p => p.FactionPlanId == planId && p.LeadersOnly)
            .OrderBy(p => p.WireId).Select(p => p.Name ?? p.Icon.ToString()).ToListAsync(ct);
        List<string> leaderZones = await db.MapZones.AsNoTracking().Where(z => z.FactionPlanId == planId && z.LeadersOnly)
            .OrderBy(z => z.CreatedAt).Select(z => z.Label ?? z.Type.ToString()).ToListAsync(ct);
        if (leaderPoints.Count > 0) notSent.Add($"{Count(leaderPoints.Count, "leaders-only point")}: {string.Join(", ", leaderPoints)}");
        if (leaderZones.Count > 0) notSent.Add($"{Count(leaderZones.Count, "leaders-only zone")}: {string.Join(", ", leaderZones)}");
        /* The PDF trace layer (#1029) stays in Planning: it is the leader's drawing aid, not the map. */
        string? trace = await db.MapTraceLayers.AsNoTracking().Where(t => t.FactionPlanId == planId).Select(t => t.FileName).FirstOrDefaultAsync(ct);
        if (trace is not null) notSent.Add($"The trace layer: {trace}");
        return new MapCheck(rows, notSent);
    }

    private static MapCheckRow TileRow(MapSummary s)
    {
        const string title = "Base layer tile test";
        if (!s.HasAo) return new("tileTest", "fail", title, "Draw the AO first. The test loads the tile at its center.");
        if (s.TileTest is not { } t) return new("tileTest", "fail", title, "Not run yet. Run the tile test.");
        if (!t.Passed) return new("tileTest", "fail", title, t.Error ?? "The tile test failed.");
        /* A result for another range than the saved one says nothing about the saved one. */
        if (t.MinZoom != s.MinZoom || t.MaxZoom != s.MaxZoom)
            return new("tileTest", "fail", title, $"Last run at zoom {t.MinZoom} and {t.MaxZoom}. The range is now {s.MinZoom} to {s.MaxZoom}. Run it again.");
        return new("tileTest", "ok", title,
            $"{s.BaseLayer} loaded at zoom {t.MinZoom} and {t.MaxZoom}, {t.At.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC");
    }

    private static MapCheckRow PackRow(MapSummary s)
    {
        const string title = "Map pack within Tracking limits";
        if (s.Pack is not { } p) return new("pack", "fail", title, "Draw the AO first. The pack covers the AO.");
        string range = $"zoom {s.MinZoom}–{p.EffectiveMaxZoom}";
        string stop = s.BaseLayer == "Satellite" ? $" (Satellite packs stop at {MapPackService.SatelliteMaxZoom})" : "";
        string detail = $"≈ {p.Tiles.ToString("N0", CultureInfo.InvariantCulture)} tiles · {range}{stop}";
        if (p.TopZoomDropped)
            return new("pack", "warn", title, $"{detail}. Zoom {s.MaxZoom} is too big for a phone, so the pack stops at {p.EffectiveMaxZoom}.");
        if (p.Warn)
            return new("pack", "warn", title, $"{detail}. Each player must confirm a download this large.");
        return new("pack", "ok", title, detail);
    }

    /* G01's row is "Unit labels ≤ 32 characters, points ≤ 120". Planning already refuses a point,
     * zone or route label over 120 on save (and the columns are 120 wide), so that half cannot fail
     * here; the row states it so the reader sees both limits. Unit names are the real risk: Planning
     * takes up to 100 characters, Tracking 32. */
    private async Task<MapCheckRow> NamesRowAsync(Guid planId, CancellationToken ct)
    {
        const string title = "Names fit Tracking's limits";
        int unitMax = TrackingUnitLabelMax;
        List<string> tooLong = await db.Platoons.AsNoTracking().Where(p => p.FactionPlanId == planId && p.Name.Length > unitMax).Select(p => p.Name)
            .Concat(db.Squads.AsNoTracking().Where(q => q.Platoon.FactionPlanId == planId && q.Name.Length > unitMax).Select(q => q.Name))
            .ToListAsync(ct);
        return tooLong.Count == 0
            ? new("names", "ok", title, $"Unit labels ≤ {unitMax} characters, points ≤ {TrackingLabelMax}")
            : new("names", "fail", title, $"{Count(tooLong.Count, "unit name")} longer than {unitMax} characters: {string.Join(", ", tooLong.OrderBy(n => n))}. Shorten them.");
    }

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";
}
