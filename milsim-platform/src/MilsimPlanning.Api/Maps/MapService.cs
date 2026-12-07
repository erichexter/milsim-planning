using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Maps;

// ── Wire shapes: Tracking's, field for field (airsoft-app apps/web/src/api.ts at 10db35a) ──────────

public sealed record GridConfigDto(string Mode, int CellMeters, int? OriginLatE7, int? OriginLonE7,
    string LabelPlacement, string LabelSize, int LineWidthPx, int LineOpacityPct, string LineColor);
public sealed record EventBasemapDto(string Name, string TileUrl, string Attribution, int MinZoom, int MaxZoom, DateTimeOffset? AttestedAt);
public sealed record AoConfigDto(JsonElement? Boundary, GridConfigDto Grid, EventBasemapDto? Basemap);

public sealed record RoutePointDto(int LatE7, int LonE7);
public sealed record RouteDto(uint WireId, string Label, int Color, IReadOnlyList<RoutePointDto> Points, uint AuthorWireId, DateTimeOffset CreatedAt);
public sealed record StructureDto(Guid Id, int Number, int LatE7, int LonE7, JsonElement? Footprint, string? Label, string Source, DateTimeOffset CreatedAt);
public sealed record StreetDto(Guid Id, string Name, JsonElement Geometry, string Source, DateTimeOffset CreatedAt);

/// <summary>
/// Tracking's Audience (<c>scope</c>, <c>unitWireId</c>) plus Planning's own <c>unitId</c>.
/// <c>unitWireId</c> is null until the side is sent.
/// </summary>
public sealed record AudienceDto(string Scope, uint? UnitWireId, Guid? UnitId);

/// <summary>Tracking's Zone, plus the audience and whether a send would take it.</summary>
public sealed record ZoneDto(Guid Id, string Type, JsonElement Polygon, int FillColorRgb, int FillOpacityPct, string? Label, DateTimeOffset CreatedAt,
    AudienceDto Audience, bool LeadersOnly, bool SendsToTracking);

/// <summary>Tracking's Poi, plus the audience and whether a send would take it.</summary>
public sealed record PoiDto(uint WireId, string Icon, int Color, string Affiliation, int LatE7, int LonE7, int RadiusM, AudienceDto Audience,
    bool Objective, string? Name, long ExpireT, bool Retracted, uint AuthorWireId, DateTimeOffset CreatedAt, bool LeadersOnly, bool SendsToTracking);

// ── Request bodies: Tracking's, plus Planning's audience ────────────────────────────────────────

public sealed record GridConfigIn(string? Mode, int CellMeters, int? OriginLatE7, int? OriginLonE7,
    string? LabelPlacement = null, string? LabelSize = null, int? LineWidthPx = null, int? LineOpacityPct = null, string? LineColor = null);
public sealed record BasemapIn(string? Name, string? TileUrl, string? Attribution, int? MinZoom, int? MaxZoom, bool? Attested);
public sealed record CreateRouteIn(string? Label, int Color, List<RoutePointDto>? Points);
public sealed record UpdateRouteIn(string? Label, int? Color);
public sealed record CreateStructureIn(int LatE7, int LonE7, JsonElement? Footprint, int? Number, string? Label);
public sealed record UpdateStructureIn(int? Number, string? Label);
public sealed record CreateStreetIn(JsonElement Geometry, string? Name);
public sealed record UpdateStreetIn(string? Name);

/// <summary>
/// Who sees a point or zone (MP2): <c>Faction</c> (everyone on the side), <c>Platoon</c> or <c>Squad</c>
/// with <c>unitId</c>, or <c>Leaders</c> (Planning only, never sent).
/// </summary>
public sealed record AudienceIn(string? Scope, Guid? UnitId);
public sealed record CreateZoneIn(string? Type, JsonElement Polygon, int? FillColorRgb, int? FillOpacityPct, string? Label, AudienceIn? Audience);
public sealed record UpdateZoneIn(string? Label, AudienceIn? Audience);
public sealed record CreatePoiIn(string? Icon, int Color, int LatE7, int LonE7, int RadiusM, bool Objective, string? Name, string? Affiliation, AudienceIn? Audience);
public sealed record UpdatePoiIn(string? Name, AudienceIn? Audience, int? LatE7, int? LonE7);

/// <summary>
/// The side's map (MP2, #1028): the AO, grid and base layer, and the routes, zones, buildings,
/// streets and points on it. Staff only; the player view is #1030 and filters by audience.
///
/// <para>The rules are Tracking's, ported line for line where Tracking has one (polygon shape, grid
/// mode, base layer URL, route length), so anything Planning accepts Tracking will accept on send.
/// Planning adds its own: a label is at most 120 characters, and an audience names a unit of this plan.</para>
/// </summary>
public sealed class MapService(AppDbContext db, IPlanAccess access, IActivityLog activity, TimeProvider clock)
{
    public const int LabelMax = 120;
    public const int RouteMaxPoints = 500;
    public const int BasemapNameMax = 60, BasemapAttributionMax = 200, BasemapUrlMax = 2048, BasemapZoomMax = 22;
    public const int MaxFeaturesPerLayer = 5000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private async Task<FactionPlan> StaffPlanAsync(Guid planId, CancellationToken ct, bool tracked = false)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        IQueryable<FactionPlan> plans = tracked ? db.FactionPlans : db.FactionPlans.AsNoTracking();
        return await plans.FirstAsync(p => p.Id == planId, ct);
    }

    // ── AO config ──────────────────────────────────────────────────────────────────────────────

    public async Task<AoConfigDto> AoConfigAsync(Guid planId, CancellationToken ct) => Ao(await StaffPlanAsync(planId, ct));

    public async Task<AoConfigDto> PutBoundaryAsync(Guid planId, JsonElement body, CancellationToken ct)
    {
        FactionPlan plan = await StaffPlanAsync(planId, ct, tracked: true);
        if (body.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
            || (body.ValueKind == JsonValueKind.Object && !body.EnumerateObject().Any()))
        {
            plan.AoBoundaryGeoJson = null;
            activity.Record(planId, "map.boundaryCleared");
        }
        else
        {
            RequirePolygon(body, "boundary");
            plan.AoBoundaryGeoJson = body.GetRawText();
            activity.Record(planId, "map.boundarySet");
        }
        plan.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return Ao(plan);
    }

    public async Task<AoConfigDto> PutGridAsync(Guid planId, GridConfigIn req, CancellationToken ct)
    {
        FactionPlan plan = await StaffPlanAsync(planId, ct, tracked: true);
        if (!Enum.TryParse(req.Mode, ignoreCase: true, out GridMode mode))
            throw Problems.Invalid("badGridMode", $"Unknown grid mode '{req.Mode}'. Use None, Simple or Military.");
        if (mode != GridMode.None && req.CellMeters <= 0)
            throw Problems.Invalid("badCellSize", "The grid cell size must be more than 0 meters.");
        plan.GridMode = mode;
        plan.GridCellMeters = req.CellMeters;
        plan.GridOriginLatE7 = req.OriginLatE7;
        plan.GridOriginLonE7 = req.OriginLonE7;
        plan.GridLabelPlacement = req.LabelPlacement is null ? GridLabelPlacement.Cell
            : Enum.TryParse(req.LabelPlacement, true, out GridLabelPlacement lp) ? lp : throw Problems.Invalid("badLabelPlacement", "Label placement is Cell, Corner or Edge.");
        plan.GridLabelSize = req.LabelSize is null ? GridLabelSize.Medium
            : Enum.TryParse(req.LabelSize, true, out GridLabelSize ls) ? ls : throw Problems.Invalid("badLabelSize", "Label size is Small, Medium or Large.");
        plan.GridLineWidthPx = Math.Clamp(req.LineWidthPx ?? 2, 1, 8);
        plan.GridLineOpacityPct = Math.Clamp(req.LineOpacityPct ?? 55, 0, 100);
        plan.GridLineColor = req.LineColor is "black" ? "black" : "white";
        activity.Record(planId, "map.gridSet", $"{mode}, {req.CellMeters} m");
        plan.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return Ao(plan);
    }

    /// <summary>
    /// The leader's own "Event map" tile layer, by Tracking's rules. Planning saves it but does not show
    /// it: Planning's page security allows tiles from one host only, and a leader's URL could be any.
    /// </summary>
    public async Task<AoConfigDto> PutBasemapAsync(Guid planId, JsonElement body, CancellationToken ct)
    {
        FactionPlan plan = await StaffPlanAsync(planId, ct, tracked: true);
        if (body.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            plan.BasemapJson = null;
            activity.Record(planId, "map.basemapCleared");
        }
        else
        {
            if (body.ValueKind != JsonValueKind.Object) throw Problems.Invalid("badBasemap", "The base layer must be an object or null.");
            BasemapIn req;
            try { req = body.Deserialize<BasemapIn>(Json) ?? throw Problems.Invalid("badBasemap", "The base layer is missing."); }
            catch (JsonException) { throw Problems.Invalid("badBasemap", "The base layer has a field of the wrong type."); }
            EventBasemapDto basemap = ValidateBasemap(req) with { AttestedAt = clock.GetUtcNow() };
            plan.BasemapJson = JsonSerializer.Serialize(basemap, Json);
            activity.Record(planId, "map.basemapSet", basemap.Name);
        }
        plan.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return Ao(plan);
    }

    // ── Routes ─────────────────────────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<RouteDto>> RoutesAsync(Guid planId, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        return (await db.MapRoutes.AsNoTracking().Include(r => r.Points).Where(r => r.FactionPlanId == planId)
            .OrderBy(r => r.WireId).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<RouteDto> CreateRouteAsync(Guid planId, CreateRouteIn req, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        string label = Problems.Required(req.Label, "label", "a route label", LabelMax);
        List<RoutePointDto> points = req.Points ?? [];
        if (points.Count < 2) throw Problems.Invalid("routeTooShort", "A route needs at least 2 points.");
        if (points.Count > RouteMaxPoints) throw Problems.Invalid("routeTooLong", $"A route may not have more than {RouteMaxPoints} points.");
        foreach (RoutePointDto p in points) RequireE7(p.LatE7, p.LonE7);
        await CapAsync(db.MapRoutes.Where(r => r.FactionPlanId == planId), ct);

        uint wire = (await db.MapRoutes.Where(r => r.FactionPlanId == planId).MaxAsync(r => (uint?)r.WireId, ct) ?? 0) + 1;
        var route = new MapRoute
        {
            FactionPlanId = planId, WireId = wire, Label = label, Color = req.Color & 0xffffff, CreatedAt = clock.GetUtcNow(),
            Points = points.Select((p, i) => new MapRoutePoint { Ordinal = i, LatE7 = p.LatE7, LonE7 = p.LonE7 }).ToList(),
        };
        db.MapRoutes.Add(route);
        activity.Record(planId, "map.routeAdded", label);
        await db.SaveChangesAsync(ct);
        return ToDto(route);
    }

    public async Task<RouteDto> UpdateRouteAsync(Guid planId, uint wireId, UpdateRouteIn req, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        MapRoute route = await db.MapRoutes.Include(r => r.Points).FirstOrDefaultAsync(r => r.FactionPlanId == planId && r.WireId == wireId, ct)
            ?? throw Problems.NotFound("route");
        if (req.Label is not null) route.Label = Problems.Required(req.Label, "label", "a route label", LabelMax);
        if (req.Color is int c) route.Color = c & 0xffffff;
        activity.Record(planId, "map.routeChanged", route.Label);
        await db.SaveChangesAsync(ct);
        return ToDto(route);
    }

    public async Task DeleteRouteAsync(Guid planId, uint wireId, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        MapRoute route = await db.MapRoutes.FirstOrDefaultAsync(r => r.FactionPlanId == planId && r.WireId == wireId, ct) ?? throw Problems.NotFound("route");
        db.MapRoutes.Remove(route);
        activity.Record(planId, "map.routeRemoved", route.Label);
        await db.SaveChangesAsync(ct);
    }

    // ── Zones ──────────────────────────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<ZoneDto>> ZonesAsync(Guid planId, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        return (await db.MapZones.AsNoTracking().Where(z => z.FactionPlanId == planId).OrderBy(z => z.CreatedAt).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<ZoneDto> CreateZoneAsync(Guid planId, CreateZoneIn req, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        if (!Enum.TryParse(req.Type, ignoreCase: true, out ZoneType type))
            throw Problems.Invalid("badZoneType", $"Unknown zone type '{req.Type}'.");
        RequirePolygon(req.Polygon, "zone");
        await CapAsync(db.MapZones.Where(z => z.FactionPlanId == planId), ct);
        var zone = new MapZone
        {
            FactionPlanId = planId, Type = type, PolygonJson = req.Polygon.GetRawText(),
            // Tracking's defaults: the color from the type, 25% opacity, clamped to 0-100.
            FillColorRgb = (req.FillColorRgb ?? DefaultZoneColor(type)) & 0xffffff,
            FillOpacityPct = Math.Clamp(req.FillOpacityPct ?? 25, 0, 100),
            Label = Problems.Optional(req.Label, "label", LabelMax),
            CreatedAt = clock.GetUtcNow(),
        };
        await ApplyAudienceAsync(planId, req.Audience, (s, u, l) => (zone.AudienceScope, zone.AudienceUnitId, zone.LeadersOnly) = (s, u, l), ct);
        db.MapZones.Add(zone);
        activity.Record(planId, "map.zoneAdded", zone.Label ?? type.ToString());
        await db.SaveChangesAsync(ct);
        return ToDto(zone);
    }

    public async Task<ZoneDto> UpdateZoneAsync(Guid planId, Guid zoneId, UpdateZoneIn req, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        MapZone zone = await db.MapZones.FirstOrDefaultAsync(z => z.FactionPlanId == planId && z.Id == zoneId, ct) ?? throw Problems.NotFound("zone");
        if (req.Label is not null) zone.Label = Problems.Optional(req.Label, "label", LabelMax);
        if (req.Audience is not null)
            await ApplyAudienceAsync(planId, req.Audience, (s, u, l) => (zone.AudienceScope, zone.AudienceUnitId, zone.LeadersOnly) = (s, u, l), ct);
        activity.Record(planId, "map.zoneChanged", zone.Label ?? zone.Type.ToString());
        await db.SaveChangesAsync(ct);
        return ToDto(zone);
    }

    public async Task DeleteZoneAsync(Guid planId, Guid zoneId, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        MapZone zone = await db.MapZones.FirstOrDefaultAsync(z => z.FactionPlanId == planId && z.Id == zoneId, ct) ?? throw Problems.NotFound("zone");
        db.MapZones.Remove(zone);
        activity.Record(planId, "map.zoneRemoved", zone.Label ?? zone.Type.ToString());
        await db.SaveChangesAsync(ct);
    }

    // ── Structures and streets ─────────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<StructureDto>> StructuresAsync(Guid planId, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        return (await db.MapStructures.AsNoTracking().Where(s => s.FactionPlanId == planId).OrderBy(s => s.Number).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<StructureDto> CreateStructureAsync(Guid planId, CreateStructureIn req, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        RequireE7(req.LatE7, req.LonE7);
        if (req.Footprint is { ValueKind: not JsonValueKind.Null } f) RequirePolygon(f, "footprint");
        await CapAsync(db.MapStructures.Where(s => s.FactionPlanId == planId), ct);
        int number = req.Number ?? (await db.MapStructures.Where(s => s.FactionPlanId == planId).MaxAsync(s => (int?)s.Number, ct) ?? 0) + 1;
        var s = new MapStructure
        {
            FactionPlanId = planId, Number = number, LatE7 = req.LatE7, LonE7 = req.LonE7,
            FootprintJson = req.Footprint is { ValueKind: not JsonValueKind.Null } fp ? fp.GetRawText() : null,
            Label = Problems.Optional(req.Label, "label", LabelMax), CreatedAt = clock.GetUtcNow(),
        };
        db.MapStructures.Add(s);
        activity.Record(planId, "map.structureAdded", $"#{number}");
        await db.SaveChangesAsync(ct);
        return ToDto(s);
    }

    public async Task<StructureDto> UpdateStructureAsync(Guid planId, Guid id, UpdateStructureIn req, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        MapStructure s = await db.MapStructures.FirstOrDefaultAsync(x => x.FactionPlanId == planId && x.Id == id, ct) ?? throw Problems.NotFound("building");
        if (req.Number is int n) s.Number = n;
        if (req.Label is not null) s.Label = Problems.Optional(req.Label, "label", LabelMax);
        await db.SaveChangesAsync(ct);
        return ToDto(s);
    }

    public async Task DeleteStructureAsync(Guid planId, Guid id, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        MapStructure s = await db.MapStructures.FirstOrDefaultAsync(x => x.FactionPlanId == planId && x.Id == id, ct) ?? throw Problems.NotFound("building");
        db.MapStructures.Remove(s);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<StreetDto>> StreetsAsync(Guid planId, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        return (await db.MapStreetLabels.AsNoTracking().Where(s => s.FactionPlanId == planId).OrderBy(s => s.Name).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<StreetDto> CreateStreetAsync(Guid planId, CreateStreetIn req, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        string name = Problems.Required(req.Name, "name", "a street name", LabelMax);
        RequireLineString(req.Geometry);
        await CapAsync(db.MapStreetLabels.Where(s => s.FactionPlanId == planId), ct);
        var s = new MapStreetLabel { FactionPlanId = planId, Name = name, GeometryJson = req.Geometry.GetRawText(), CreatedAt = clock.GetUtcNow() };
        db.MapStreetLabels.Add(s);
        await db.SaveChangesAsync(ct);
        return ToDto(s);
    }

    public async Task<StreetDto> UpdateStreetAsync(Guid planId, Guid id, UpdateStreetIn req, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        MapStreetLabel s = await db.MapStreetLabels.FirstOrDefaultAsync(x => x.FactionPlanId == planId && x.Id == id, ct) ?? throw Problems.NotFound("street");
        s.Name = Problems.Required(req.Name, "name", "a street name", LabelMax);
        await db.SaveChangesAsync(ct);
        return ToDto(s);
    }

    public async Task DeleteStreetAsync(Guid planId, Guid id, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        MapStreetLabel s = await db.MapStreetLabels.FirstOrDefaultAsync(x => x.FactionPlanId == planId && x.Id == id, ct) ?? throw Problems.NotFound("street");
        db.MapStreetLabels.Remove(s);
        await db.SaveChangesAsync(ct);
    }

    // ── Points ─────────────────────────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<PoiDto>> PoisAsync(Guid planId, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        return (await db.MapPois.AsNoTracking().Where(p => p.FactionPlanId == planId).OrderBy(p => p.WireId).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<PoiDto> CreatePoiAsync(Guid planId, CreatePoiIn req, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        if (!Enum.TryParse(req.Icon, ignoreCase: true, out IconType icon) || icon == IconType.Unspecified)
            throw Problems.Invalid("badIcon", $"Unknown point type '{req.Icon}'.");
        Affiliation aff = Affiliation.Unknown;
        if (req.Affiliation is not null && !Enum.TryParse(req.Affiliation, true, out aff))
            throw Problems.Invalid("badAffiliation", "Affiliation is Unknown, Friendly, Enemy or Neutral.");
        RequireE7(req.LatE7, req.LonE7);
        if (req.RadiusM is < 0 or > 10_000) throw Problems.Invalid("badRadius", "The radius must be between 0 and 10,000 meters.");
        await CapAsync(db.MapPois.Where(p => p.FactionPlanId == planId), ct);

        uint wire = (await db.MapPois.Where(p => p.FactionPlanId == planId).MaxAsync(p => (uint?)p.WireId, ct) ?? 0) + 1;
        var poi = new MapPoi
        {
            FactionPlanId = planId, WireId = wire, Icon = icon, Color = req.Color & 0xffffff, Affiliation = aff,
            Name = Problems.Optional(req.Name, "name", LabelMax), LatE7 = req.LatE7, LonE7 = req.LonE7, RadiusM = req.RadiusM,
            IsObjective = req.Objective || icon == IconType.Objective, CreatedAt = clock.GetUtcNow(),
        };
        await ApplyAudienceAsync(planId, req.Audience, (s, u, l) => (poi.AudienceScope, poi.AudienceUnitId, poi.LeadersOnly) = (s, u, l), ct);
        db.MapPois.Add(poi);
        activity.Record(planId, "map.pointAdded", poi.Name ?? icon.ToString());
        await db.SaveChangesAsync(ct);
        return ToDto(poi);
    }

    public async Task<PoiDto> UpdatePoiAsync(Guid planId, uint wireId, UpdatePoiIn req, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        MapPoi poi = await db.MapPois.FirstOrDefaultAsync(p => p.FactionPlanId == planId && p.WireId == wireId, ct) ?? throw Problems.NotFound("point");
        if (req.Name is not null) poi.Name = Problems.Optional(req.Name, "name", LabelMax);
        if (req.LatE7 is int lat && req.LonE7 is int lon) { RequireE7(lat, lon); (poi.LatE7, poi.LonE7) = (lat, lon); }
        if (req.Audience is not null)
            await ApplyAudienceAsync(planId, req.Audience, (s, u, l) => (poi.AudienceScope, poi.AudienceUnitId, poi.LeadersOnly) = (s, u, l), ct);
        activity.Record(planId, "map.pointChanged", poi.Name ?? poi.Icon.ToString());
        await db.SaveChangesAsync(ct);
        return ToDto(poi);
    }

    public async Task DeletePoiAsync(Guid planId, uint wireId, CancellationToken ct)
    {
        await StaffPlanAsync(planId, ct);
        MapPoi poi = await db.MapPois.FirstOrDefaultAsync(p => p.FactionPlanId == planId && p.WireId == wireId, ct) ?? throw Problems.NotFound("point");
        db.MapPois.Remove(poi);
        activity.Record(planId, "map.pointRemoved", poi.Name ?? poi.Icon.ToString());
        await db.SaveChangesAsync(ct);
    }

    // ── Rules ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The audience of a point or zone. <c>Leaders</c> is Planning's "Leaders (Planning only, not sent)":
    /// it is stored as the side's scope with the leaders-only flag, so Send can drop it by one column.
    /// A platoon or squad must be a unit of THIS plan.
    /// </summary>
    private async Task ApplyAudienceAsync(Guid planId, AudienceIn? a, Action<AudienceScope, Guid?, bool> set, CancellationToken ct)
    {
        string scope = (a?.Scope ?? "Faction").Trim();
        if (scope.Equals("Leaders", StringComparison.OrdinalIgnoreCase)) { set(AudienceScope.Faction, null, true); return; }
        if (!Enum.TryParse(scope, ignoreCase: true, out AudienceScope s))
            throw Problems.Invalid("badAudience", "Choose who sees it: everyone on the side, a platoon, a squad, or leaders.");
        if (s == AudienceScope.Faction) { set(s, null, false); return; }

        Guid unit = a?.UnitId ?? throw Problems.Invalid("audienceNeedsUnit", $"Choose which {s.ToString().ToLowerInvariant()}.");
        bool ok = s == AudienceScope.Platoon
            ? await db.Platoons.AnyAsync(p => p.Id == unit && p.FactionPlanId == planId, ct)
            : await db.Squads.AnyAsync(q => q.Id == unit && q.Platoon.FactionPlanId == planId, ct);
        if (!ok) throw Problems.NotFound(s == AudienceScope.Platoon ? "platoon" : "squad");
        set(s, unit, false);
    }

    private static async Task CapAsync<T>(IQueryable<T> layer, CancellationToken ct)
    {
        if (await layer.CountAsync(ct) >= MaxFeaturesPerLayer)
            throw new ApiProblemException(409, "tooManyFeatures", $"A map layer can hold at most {MaxFeaturesPerLayer} items.");
    }

    private static void RequireE7(int latE7, int lonE7)
    {
        if (latE7 is < -900_000_000 or > 900_000_000 || lonE7 is < -1_800_000_000 or > 1_800_000_000)
            throw Problems.Invalid("badPosition", "That position is not on the map.");
    }

    /// <summary>Tracking's TryValidatePolygon: a Polygon, or a Feature wrapping one, with an outer ring of 3+ [lng, lat].</summary>
    public static void RequirePolygon(JsonElement body, string what)
    {
        if (body.ValueKind != JsonValueKind.Object) throw Problems.Invalid("badPolygon", $"The {what} must be a GeoJSON object.");
        JsonElement geom = body;
        if (body.TryGetProperty("type", out JsonElement t) && t.ValueKind == JsonValueKind.String
            && string.Equals(t.GetString(), "Feature", StringComparison.OrdinalIgnoreCase)
            && (!body.TryGetProperty("geometry", out geom) || geom.ValueKind != JsonValueKind.Object))
            throw Problems.Invalid("badPolygon", "The Feature has no geometry.");
        if (!geom.TryGetProperty("type", out JsonElement gt) || gt.ValueKind != JsonValueKind.String
            || !string.Equals(gt.GetString(), "Polygon", StringComparison.OrdinalIgnoreCase))
            throw Problems.Invalid("badPolygon", $"The {what} must be a Polygon.");
        if (!geom.TryGetProperty("coordinates", out JsonElement coords) || coords.ValueKind != JsonValueKind.Array || coords.GetArrayLength() == 0)
            throw Problems.Invalid("badPolygon", "The Polygon has no rings.");
        JsonElement outer = coords[0];
        if (outer.ValueKind != JsonValueKind.Array || outer.GetArrayLength() < 3)
            throw Problems.Invalid("badPolygon", "The Polygon's outer ring needs at least 3 positions.");
        foreach (JsonElement pos in outer.EnumerateArray())
            if (pos.ValueKind != JsonValueKind.Array || pos.GetArrayLength() < 2)
                throw Problems.Invalid("badPolygon", "Each position must be [lng, lat].");
    }

    private static void RequireLineString(JsonElement g)
    {
        if (g.ValueKind != JsonValueKind.Object || !g.TryGetProperty("type", out JsonElement t)
            || !string.Equals(t.GetString(), "LineString", StringComparison.OrdinalIgnoreCase)
            || !g.TryGetProperty("coordinates", out JsonElement c) || c.ValueKind != JsonValueKind.Array || c.GetArrayLength() < 2)
            throw Problems.Invalid("badLine", "A street must be a GeoJSON LineString with at least 2 positions.");
    }

    /// <summary>Tracking's TryValidateBasemap, rule for rule.</summary>
    private static EventBasemapDto ValidateBasemap(BasemapIn req)
    {
        if (req.Attested != true)
            throw Problems.Invalid("notAttested", "Confirm you own or are licensed to use this imagery for this event.");
        string url = req.TileUrl?.Trim() ?? "";
        if (url.Length == 0) throw Problems.Invalid("badTileUrl", "Enter the tile URL.");
        if (url.Length > BasemapUrlMax) throw Problems.Invalid("badTileUrl", $"The tile URL can be at most {BasemapUrlMax} characters.");
        foreach (string token in new[] { "{z}", "{x}", "{y}" })
            if (!url.Contains(token, StringComparison.Ordinal)) throw Problems.Invalid("badTileUrl", $"The tile URL must contain {token}.");
        string probe = url.Replace("{z}", "0").Replace("{x}", "0").Replace("{y}", "0").Replace("{s}", "a");
        if (probe.Contains('{') || probe.Contains('}'))
            throw Problems.Invalid("badTileUrl", "The tile URL may only use the {z}, {x}, {y} and {s} placeholders.");
        if (!Uri.TryCreate(probe, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host))
            throw Problems.Invalid("badTileUrl", "The tile URL must be an absolute https:// address.");
        int min = req.MinZoom ?? 0, max = req.MaxZoom ?? 18;
        if (min is < 0 or > BasemapZoomMax || max is < 0 or > BasemapZoomMax)
            throw Problems.Invalid("badZoom", $"Zoom levels are 0 to {BasemapZoomMax}.");
        if (min > max) throw Problems.Invalid("badZoom", "The lowest zoom must not be above the highest.");
        string name = req.Name?.Trim() is { Length: > 0 } n ? n : "Event map";
        if (name.Length > BasemapNameMax) throw Problems.Invalid("badName", $"The name can be at most {BasemapNameMax} characters.");
        string attribution = req.Attribution?.Trim() ?? "";
        if (attribution.Length > BasemapAttributionMax) throw Problems.Invalid("badAttribution", $"The attribution can be at most {BasemapAttributionMax} characters.");
        return new EventBasemapDto(name, url, attribution, min, max, null);
    }

    /// <summary>Tracking's default zone colors (ZoneEndpoints.DefaultColor).</summary>
    public static int DefaultZoneColor(ZoneType type) => type switch
    {
        ZoneType.OutOfPlay => 0xEF4444,
        ZoneType.Staging => 0x3B82F6,
        ZoneType.Spawn => 0x22C55E,
        ZoneType.NoFire => 0xF59E0B,
        ZoneType.Objective => 0xA855F7,
        _ => 0x9CA3AF,
    };

    // ── Shapes ─────────────────────────────────────────────────────────────────────────────────

    private static JsonElement? Parse(string? json) => json is null ? null : JsonDocument.Parse(json).RootElement.Clone();

    internal static AoConfigDto Ao(FactionPlan p) => new(
        Parse(p.AoBoundaryGeoJson),
        new GridConfigDto(p.GridMode.ToString(), p.GridCellMeters, p.GridOriginLatE7, p.GridOriginLonE7,
            p.GridLabelPlacement.ToString(), p.GridLabelSize.ToString(), p.GridLineWidthPx, p.GridLineOpacityPct, p.GridLineColor),
        p.BasemapJson is null ? null : JsonSerializer.Deserialize<EventBasemapDto>(p.BasemapJson, Json));

    private static RouteDto ToDto(MapRoute r) => new(r.WireId, r.Label, r.Color,
        r.Points.OrderBy(p => p.Ordinal).Select(p => new RoutePointDto(p.LatE7, p.LonE7)).ToList(), r.AuthorWireId, r.CreatedAt);

    private static AudienceDto Audience(AudienceScope s, Guid? unit, bool leaders) =>
        new(leaders ? "Leaders" : s.ToString(), null, unit);

    private static ZoneDto ToDto(MapZone z) => new(z.Id, z.Type.ToString(), Parse(z.PolygonJson)!.Value, z.FillColorRgb, z.FillOpacityPct, z.Label, z.CreatedAt,
        Audience(z.AudienceScope, z.AudienceUnitId, z.LeadersOnly), z.LeadersOnly, !z.LeadersOnly);

    private static StructureDto ToDto(MapStructure s) => new(s.Id, s.Number, s.LatE7, s.LonE7, Parse(s.FootprintJson), s.Label, s.Source.ToString(), s.CreatedAt);

    private static StreetDto ToDto(MapStreetLabel s) => new(s.Id, s.Name, Parse(s.GeometryJson)!.Value, s.Source.ToString(), s.CreatedAt);

    private static PoiDto ToDto(MapPoi p) => new(p.WireId, p.Icon.ToString(), p.Color, p.Affiliation.ToString(), p.LatE7, p.LonE7, p.RadiusM,
        Audience(p.AudienceScope, p.AudienceUnitId, p.LeadersOnly) with { UnitWireId = p.AudienceUnitWireId },
        p.IsObjective, p.Name, p.ExpireT, p.Retracted, p.AuthorWireId, p.CreatedAt, p.LeadersOnly, !p.LeadersOnly);
}
