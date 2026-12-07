using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Maps;

/// <summary>A point as a player sees it: where, what, and its name. No audience, no send flags.</summary>
public sealed record PlayerPoiDto(uint WireId, string Icon, int Color, string Affiliation, int LatE7, int LonE7, int RadiusM, bool Objective, string? Name);

/// <summary>A zone as a player sees it.</summary>
public sealed record PlayerZoneDto(Guid Id, string Type, JsonElement Polygon, int FillColorRgb, int FillOpacityPct, string? Label);

/// <summary>The AO and grid, and the points and zones this reader may see (MP3).</summary>
public sealed record PlayerMapView(JsonElement? Boundary, GridConfigDto Grid, IReadOnlyList<PlayerPoiDto> Pois, IReadOnlyList<PlayerZoneDto> Zones);

/// <summary>
/// The player map view (MP3, #1030). Anyone on the side reads it; the audience filter runs HERE, on
/// the server, so a point never reaches a phone that is not meant to see it.
///
/// <para>Who sees what:</para>
/// <list type="bullet">
///   <item>Staff and unit leaders see every point and zone, as on the radio page. "Leaders (Planning
///   only, not sent)" is written for them.</item>
///   <item>A plain player sees the side's points, their own platoon's, and their own squad's. They
///   never see a leaders-only item.</item>
/// </list>
///
/// <para>The leader's own "Event map" tile layer is left out: Planning's page security cannot show
/// it (see <see cref="MapService.PutBasemapAsync"/>), and a player has no use for its URL.</para>
/// </summary>
public sealed class PlayerMapService(AppDbContext db, IPlanAccess access, ICurrentUser me)
{
    public async Task<PlayerMapView> ViewAsync(Guid planId, CancellationToken ct = default)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.Player, ct);
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);

        IQueryable<MapPoi> pois = db.MapPois.AsNoTracking().Where(p => p.FactionPlanId == planId && !p.Retracted);
        IQueryable<MapZone> zones = db.MapZones.AsNoTracking().Where(z => z.FactionPlanId == planId);

        if (role < PlanRole.SquadLeader)
        {
            /* THE FILTER IS A WHERE CLAUSE, NOT A LOOP AFTER THE READ. Each rule is one line, so a
             * missing rule shows in review, and the leaders-only test in PlayerMapTests goes red
             * when the first line is removed. A player with no squad yet has no platoon or squad
             * here, so they see only the side's items. */
            Guid accountId = me.AccountId;
            var row = await db.EventPlayers.AsNoTracking()
                .Where(p => p.FactionPlanId == planId && p.AccountId == accountId && p.Status == RosterStatus.OnTheSide)
                .Select(p => new { p.SquadId, p.PlatoonId, SquadPlatoonId = p.Squad != null ? (Guid?)p.Squad.PlatoonId : null })
                .FirstOrDefaultAsync(ct);
            Guid? squad = row?.SquadId;
            Guid? platoon = row?.PlatoonId ?? row?.SquadPlatoonId;

            pois = pois.Where(p => !p.LeadersOnly
                && (p.AudienceScope == AudienceScope.Faction
                    || (p.AudienceScope == AudienceScope.Platoon && platoon != null && p.AudienceUnitId == platoon)
                    || (p.AudienceScope == AudienceScope.Squad && squad != null && p.AudienceUnitId == squad)));
            zones = zones.Where(z => !z.LeadersOnly
                && (z.AudienceScope == AudienceScope.Faction
                    || (z.AudienceScope == AudienceScope.Platoon && platoon != null && z.AudienceUnitId == platoon)
                    || (z.AudienceScope == AudienceScope.Squad && squad != null && z.AudienceUnitId == squad)));
        }

        List<PlayerPoiDto> poiList = (await pois.OrderBy(p => p.WireId).ToListAsync(ct))
            .Select(p => new PlayerPoiDto(p.WireId, p.Icon.ToString(), p.Color, p.Affiliation.ToString(), p.LatE7, p.LonE7, p.RadiusM, p.IsObjective, p.Name))
            .ToList();
        List<PlayerZoneDto> zoneList = (await zones.OrderBy(z => z.CreatedAt).ToListAsync(ct))
            .Select(z => new PlayerZoneDto(z.Id, z.Type.ToString(), JsonDocument.Parse(z.PolygonJson).RootElement.Clone(), z.FillColorRgb, z.FillOpacityPct, z.Label))
            .ToList();

        AoConfigDto ao = MapService.Ao(plan);
        return new PlayerMapView(ao.Boundary, ao.Grid,
            poiList, zoneList);
    }
}
