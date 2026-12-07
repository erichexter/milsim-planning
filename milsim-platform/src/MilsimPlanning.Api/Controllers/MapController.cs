using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Maps;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// The side's map (MP2, #1028). The paths and bodies follow Tracking's (<c>/events/{id}/ao-config</c>,
/// <c>/boundary</c>, <c>/grid</c>, <c>/basemap</c>, <c>/routes</c>, <c>/zones</c>, <c>/structures</c>,
/// <c>/streets</c>) under <c>/api/plans/{planId}/map</c>, so the vendored editor's adapter only changes
/// the prefix. Permissions in <see cref="MapService"/>.
/// </summary>
[ApiController]
[Route("api/plans/{planId:guid}/map")]
[Authorize]
public sealed class MapController(MapService map, MapPackService pack, MapCheckService check, PlayerMapService playerMap) : ControllerBase
{
    /// <summary>
    /// The player map view (MP3, #1030): anyone on the side. Points and zones are filtered by
    /// audience in <see cref="PlayerMapService"/>, so a player never receives a leaders-only item.
    /// </summary>
    [HttpGet("player")]
    public Task<PlayerMapView> Player(Guid planId, CancellationToken ct) => playerMap.ViewAsync(planId, ct);

    [HttpGet("ao-config")]
    public Task<AoConfigDto> AoConfig(Guid planId, CancellationToken ct) => map.AoConfigAsync(planId, ct);

    /// <summary>The AO as a GeoJSON Polygon; null or {} clears it.</summary>
    [HttpPut("boundary")]
    public Task<AoConfigDto> Boundary(Guid planId, [FromBody] JsonElement body, CancellationToken ct) => map.PutBoundaryAsync(planId, body, ct);

    [HttpPut("grid")]
    public Task<AoConfigDto> Grid(Guid planId, GridConfigIn body, CancellationToken ct) => map.PutGridAsync(planId, body, ct);

    /// <summary>The leader's own tile layer; null clears it. Saved, not previewed in Planning.</summary>
    [HttpPut("basemap")]
    public async Task<AoConfigDto> Basemap(Guid planId, [FromBody] JsonElement body, CancellationToken ct)
    {
        AoConfigDto ao = await map.PutBasemapAsync(planId, body, ct);
        await pack.AfterBaseLayerSavedAsync(planId, ct);
        return ao;
    }

    // ── MP1 (#1027): the map at a glance, the offline pack range, and the tile test ──────────────

    [HttpGet("summary")]
    public Task<MapSummary> Summary(Guid planId, CancellationToken ct) => pack.SummaryAsync(planId, ct);

    [HttpPut("pack-range")]
    public Task<MapSummary> PackRange(Guid planId, [FromBody] PackRangeIn req, CancellationToken ct) => pack.SetRangeAsync(planId, req, ct);

    [HttpPost("tile-test")]
    public Task<MapSummary> TileTest(Guid planId, CancellationToken ct) => pack.TileTestAsync(planId, ct);

    /// <summary>
    /// G01's map rows (#1031): the same <see cref="MapCheckService"/> the MCP tool validate_map reads.
    /// It reports the last tile test and runs none; POST tile-test runs one.
    /// </summary>
    [HttpGet("check")]
    public Task<MapCheck> Check(Guid planId, CancellationToken ct) => check.CheckAsync(planId, ct);

    [HttpGet("routes")]
    public async Task<object> Routes(Guid planId, CancellationToken ct) => new { routes = await map.RoutesAsync(planId, ct) };

    [HttpPost("routes")]
    public async Task<IActionResult> CreateRoute(Guid planId, CreateRouteIn body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await map.CreateRouteAsync(planId, body, ct));

    [HttpPut("routes/{wireId:long}")]
    public Task<RouteDto> UpdateRoute(Guid planId, long wireId, UpdateRouteIn body, CancellationToken ct) =>
        map.UpdateRouteAsync(planId, checked((uint)wireId), body, ct);

    [HttpDelete("routes/{wireId:long}")]
    public async Task<IActionResult> DeleteRoute(Guid planId, long wireId, CancellationToken ct)
    {
        await map.DeleteRouteAsync(planId, checked((uint)wireId), ct);
        return NoContent();
    }

    [HttpGet("zones")]
    public async Task<object> Zones(Guid planId, CancellationToken ct) => new { zones = await map.ZonesAsync(planId, ct) };

    [HttpPost("zones")]
    public async Task<IActionResult> CreateZone(Guid planId, CreateZoneIn body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await map.CreateZoneAsync(planId, body, ct));

    [HttpPatch("zones/{zoneId:guid}")]
    public Task<ZoneDto> UpdateZone(Guid planId, Guid zoneId, UpdateZoneIn body, CancellationToken ct) => map.UpdateZoneAsync(planId, zoneId, body, ct);

    [HttpDelete("zones/{zoneId:guid}")]
    public async Task<IActionResult> DeleteZone(Guid planId, Guid zoneId, CancellationToken ct)
    {
        await map.DeleteZoneAsync(planId, zoneId, ct);
        return NoContent();
    }

    [HttpGet("structures")]
    public async Task<object> Structures(Guid planId, CancellationToken ct) => new { structures = await map.StructuresAsync(planId, ct) };

    [HttpPost("structures")]
    public async Task<IActionResult> CreateStructure(Guid planId, CreateStructureIn body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await map.CreateStructureAsync(planId, body, ct));

    [HttpPatch("structures/{structureId:guid}")]
    public Task<StructureDto> UpdateStructure(Guid planId, Guid structureId, UpdateStructureIn body, CancellationToken ct) =>
        map.UpdateStructureAsync(planId, structureId, body, ct);

    [HttpDelete("structures/{structureId:guid}")]
    public async Task<IActionResult> DeleteStructure(Guid planId, Guid structureId, CancellationToken ct)
    {
        await map.DeleteStructureAsync(planId, structureId, ct);
        return NoContent();
    }

    [HttpGet("streets")]
    public async Task<object> Streets(Guid planId, CancellationToken ct) => new { streets = await map.StreetsAsync(planId, ct) };

    [HttpPost("streets")]
    public async Task<IActionResult> CreateStreet(Guid planId, CreateStreetIn body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await map.CreateStreetAsync(planId, body, ct));

    [HttpPatch("streets/{streetId:guid}")]
    public Task<StreetDto> UpdateStreet(Guid planId, Guid streetId, UpdateStreetIn body, CancellationToken ct) =>
        map.UpdateStreetAsync(planId, streetId, body, ct);

    [HttpDelete("streets/{streetId:guid}")]
    public async Task<IActionResult> DeleteStreet(Guid planId, Guid streetId, CancellationToken ct)
    {
        await map.DeleteStreetAsync(planId, streetId, ct);
        return NoContent();
    }

    [HttpGet("pois")]
    public async Task<object> Pois(Guid planId, CancellationToken ct) => new { pois = await map.PoisAsync(planId, ct) };

    [HttpPost("pois")]
    public async Task<IActionResult> CreatePoi(Guid planId, CreatePoiIn body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await map.CreatePoiAsync(planId, body, ct));

    [HttpPatch("pois/{wireId:long}")]
    public Task<PoiDto> UpdatePoi(Guid planId, long wireId, UpdatePoiIn body, CancellationToken ct) =>
        map.UpdatePoiAsync(planId, checked((uint)wireId), body, ct);

    [HttpDelete("pois/{wireId:long}")]
    public async Task<IActionResult> DeletePoi(Guid planId, long wireId, CancellationToken ct)
    {
        await map.DeletePoiAsync(planId, checked((uint)wireId), ct);
        return NoContent();
    }
}
