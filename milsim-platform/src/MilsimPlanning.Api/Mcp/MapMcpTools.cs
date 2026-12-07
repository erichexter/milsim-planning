using System.ComponentModel;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Maps;

namespace MilsimPlanning.Api.Mcp;

public sealed record McpGrid(
    [property: Description("\"None\", \"Simple\" (letters and numbers) or \"Military\" (MGRS-style).")] string Mode,
    [property: Description("Cell size in meters, for example 100. More than 0 unless the mode is None.")] int CellMeters,
    [property: Description("Optional grid origin latitude x 10^7. Leave out to start at the AO's south-west corner.")] int? OriginLatE7 = null,
    [property: Description("Optional grid origin longitude x 10^7.")] int? OriginLonE7 = null);

public sealed record McpAudience(
    [property: Description("\"Faction\" (everyone on the side), \"Platoon\", \"Squad\", or \"Leaders\" (stays in Planning, never sent to Tracking).")] string Scope,
    [property: Description("The platoon or squad id, from the plan's units. Needed for Platoon and Squad.")] Guid? UnitId = null);

public sealed record McpPoint(
    [property: Description("Point type: Rally, Objective, Medic, Hazard, and the other Tracking icons.")] string Icon,
    [property: Description("Latitude x 10^7, for example 302500000 for 30.25.")] int LatE7,
    [property: Description("Longitude x 10^7, for example -977500000 for -97.75.")] int LonE7,
    [property: Description("The label players see, for example \"CP1\". At most 120 characters.")] string? Name = null,
    [property: Description("Color as a number 0xRRGGBB. Default green.")] int? Color = null,
    [property: Description("Radius in meters, 0 to 10000. Default 0.")] int? RadiusM = null,
    [property: Description("True for an objective. The Objective icon is always one.")] bool? Objective = null,
    [property: Description("Unknown, Friendly, Enemy or Neutral. Default Unknown.")] string? Affiliation = null,
    [property: Description("Who sees it. Default: everyone on the side.")] McpAudience? Audience = null);

public sealed record McpZone(
    [property: Description("OutOfPlay, Staging, Spawn, NoFire, Objective or Custom.")] string Type,
    [property: Description("A GeoJSON Polygon, coordinates as [longitude, latitude].")] JsonElement Polygon,
    [property: Description("The label players see. At most 120 characters.")] string? Label = null,
    [property: Description("Fill color 0xRRGGBB. Default: the type's color.")] int? FillColorRgb = null,
    [property: Description("Fill opacity 0 to 100. Default 25.")] int? FillOpacityPct = null,
    [property: Description("Who sees it. Default: everyone on the side.")] McpAudience? Audience = null);

public sealed record McpEventMap(
    [property: Description("Name shown in Tracking's layer list. At most 60 characters.")] string? Name,
    [property: Description("An https:// tile URL with {z}, {x} and {y}.")] string TileUrl,
    [property: Description("Credit line for the imagery. At most 200 characters.")] string? Attribution,
    [property: Description("Lowest zoom the server has, 0 to 22.")] int? MinZoom,
    [property: Description("Highest zoom the server has, 0 to 22.")] int? MaxZoom,
    [property: Description("True only if the person confirms they own or may use this imagery for this event.")] bool Attested);

/// <summary>What set_map answers: the map as saved, and the check on it.</summary>
public sealed record SetMapResult(AoConfigDto Ao, IReadOnlyList<PoiDto> Points, IReadOnlyList<ZoneDto> Zones, MapCheck Check);

/// <summary>What validate_map answers: the check, and whether this call ran the tile test.</summary>
public sealed record ValidateMapResult(IReadOnlyList<MapCheckRow> Rows, IReadOnlyList<string> NotSent, bool TileTestRun, string? Note);

public sealed partial class PlanningMcpTools
{
    public const string SetMapTool = "set_map";
    public const string ValidateMapTool = "validate_map";

    /// <summary>
    /// MP2 for an assistant (#1031): the same <see cref="MapService"/> the editor saves through, so the
    /// same polygon, grid, base layer, label and audience rules.
    ///
    /// <para><b>ALL OR NOTHING.</b> The steps run in one database transaction. A refused point after an
    /// AO was saved would otherwise leave half a map, and the assistant would read the refusal as
    /// "nothing changed".</para>
    ///
    /// <para><b>NO CONFIRM STEP.</b> A map emails nobody, sends nothing to Tracking and changes nobody's
    /// access (#1016), as for the radio plan. It still needs a write token, and the audit filter
    /// records every call.</para>
    /// </summary>
    [McpServerTool(Name = SetMapTool, Title = "Set the side's map", ReadOnly = false, Destructive = true, Idempotent = true)]
    [Description("Sets a side's map: the AO polygon, the grid, the base layer, the points and the zones. Every argument " +
                 "except planId is optional, and a left-out argument keeps what is saved. The points list REPLACES all " +
                 "points, and the zones list REPLACES all zones; send an empty list to remove them all. Each point and " +
                 "zone has an audience: everyone on the side, a platoon, a squad, or \"Leaders\", which stays in " +
                 "Planning and is never sent to Tracking. Labels are at most 120 characters. Nothing is changed if any " +
                 "part is refused. Returns the saved map and the same check as validate_map. Faction leader and " +
                 "co-leaders only; needs a token with write access.")]
    public Task<CallToolResult> SetMap(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        [Description("The AO as a GeoJSON Polygon, coordinates [longitude, latitude]. Send {} to clear it.")] JsonElement? boundary = null,
        [Description("The grid over the AO.")] McpGrid? grid = null,
        [Description("\"Satellite\" (the default, packs zoom 13 to 16) or \"EventMap\" (your own tiles, give eventMap).")] string? baseLayer = null,
        [Description("Your own tile layer. Needed when baseLayer is \"EventMap\".")] McpEventMap? eventMap = null,
        [Description("All the points. Replaces the saved points.")] McpPoint[]? points = null,
        [Description("All the zones. Replaces the saved zones.")] McpZone[]? zones = null,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            RequireWrite();
            var map = Service<MapService>();
            var db = Service<AppDbContext>();
            await Service<IPlanAccess>().RequireAsync(planId, PlanRole.CoLeader, ct);

            JsonElement? basemapBody = baseLayer?.Trim().ToLowerInvariant() switch
            {
                null => null,
                "satellite" => JsonDocument.Parse("null").RootElement,
                "eventmap" => JsonSerializer.SerializeToElement(eventMap
                    ?? throw Problems.Invalid("eventMapMissing", "Give eventMap with the tile URL when baseLayer is EventMap."), Json),
                _ => throw Problems.Invalid("badBaseLayer", "The base layer is Satellite or EventMap."),
            };

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (boundary is { } b) await map.PutBoundaryAsync(planId, b, ct);
            if (grid is not null)
                await map.PutGridAsync(planId, new GridConfigIn(grid.Mode, grid.CellMeters, grid.OriginLatE7, grid.OriginLonE7), ct);
            if (basemapBody is { } body)
            {
                await map.PutBasemapAsync(planId, body, ct);
                await Service<MapPackService>().AfterBaseLayerSavedAsync(planId, ct);
            }
            if (points is not null)
            {
                db.MapPois.RemoveRange(await db.MapPois.Where(p => p.FactionPlanId == planId).ToListAsync(ct));
                await db.SaveChangesAsync(ct);
                foreach (McpPoint p in points)
                    await map.CreatePoiAsync(planId, new CreatePoiIn(p.Icon, p.Color ?? 0x22c55e, p.LatE7, p.LonE7, p.RadiusM ?? 0,
                        p.Objective ?? false, p.Name, p.Affiliation, Audience(p.Audience)), ct);
            }
            if (zones is not null)
            {
                db.MapZones.RemoveRange(await db.MapZones.Where(z => z.FactionPlanId == planId).ToListAsync(ct));
                await db.SaveChangesAsync(ct);
                foreach (McpZone z in zones)
                    await map.CreateZoneAsync(planId, new CreateZoneIn(z.Type, z.Polygon, z.FillColorRgb, z.FillOpacityPct, z.Label, Audience(z.Audience)), ct);
            }
            await tx.CommitAsync(ct);

            return new SetMapResult(await map.AoConfigAsync(planId, ct), await map.PoisAsync(planId, ct), await map.ZonesAsync(planId, ct),
                await Service<MapCheckService>().CheckAsync(planId, ct));
        });

    private static AudienceIn? Audience(McpAudience? a) => a is null ? null : new AudienceIn(a.Scope, a.UnitId);

    /// <summary>
    /// G01's map rows for an assistant (#1031). The rows come from <see cref="MapCheckService"/>, the
    /// same code as <c>GET map/check</c>, so the assistant and the page read the same findings.
    ///
    /// <para><b>THE TILE TEST IS A WRITE.</b> It calls the tile server and saves the result and an
    /// activity row. So a read token gets the saved result and a note, not a new test.</para>
    /// </summary>
    [McpServerTool(Name = ValidateMapTool, Title = "Check the side's map", ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Checks a side's map the way the Send to Tracking check does, and returns its rows: AO boundary, base " +
                 "layer tile test, map pack within Tracking limits (tile count and zoom range), and names within " +
                 "Tracking's limits. Each row has a key, a state (ok, warn or fail), a title and a detail. notSent " +
                 "lists what stays in Planning: leaders-only points and zones. With runTileTest (the default) and a " +
                 "write token, it first loads the base layer's tile at the AO's center at the lowest and highest " +
                 "zoom and saves the result; a read token gets the last saved result. Faction leader and co-leaders only.")]
    public Task<CallToolResult> ValidateMap(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        [Description("Run the tile test now. Default true. Needs a write token.")] bool runTileTest = true,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            await Service<IPlanAccess>().RequireAsync(planId, PlanRole.CoLeader, ct);
            bool ran = false;
            string? note = null;
            if (runTileTest)
            {
                var me = Service<ICurrentUser>();
                bool hasAo = (await Service<MapService>().AoConfigAsync(planId, ct)).Boundary is not null;
                if (me.IsApiToken && me.TokenScope != "write") note = "This token can only read, so the tile test was not run. The row shows the last saved result.";
                else if (!hasAo) note = "There is no AO, so the tile test was not run.";
                else { await Service<MapPackService>().TileTestAsync(planId, ct); ran = true; }
            }
            MapCheck check = await Service<MapCheckService>().CheckAsync(planId, ct);
            return new ValidateMapResult(check.Rows, check.NotSent, ran, note);
        });
}
