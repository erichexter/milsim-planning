using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Maps;

/// <summary>
/// The side's map (MP2, #1028): tables and wire shapes like Tracking's, Tracking's rules, the
/// audiences, and leaders-only features flagged as never sent.
///
/// THE TRACKING SHAPES ARE WRITTEN OUT HERE, from airsoft-app at 10db35a: the Event AO columns
/// (Domain.cs), Route/Zone/Structure/StreetLabel/Poi (Gameplan.cs), and the web types the editor reads
/// (apps/web/src/api.ts). If Planning drifts from them, Send to Tracking would need a translation,
/// and these tests fail first.
/// </summary>
public class MapFeatureTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    private const string Square = """{"type":"Polygon","coordinates":[[[-97.80,30.20],[-97.70,30.20],[-97.70,30.30],[-97.80,30.20]]]}""";
    private static JsonElement Poly => JsonDocument.Parse(Square).RootElement;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private string P(string path) => $"api/plans/{_planId}/map/{path}";

    private async Task<JsonElement> OkAsync(HttpResponseMessage res)
    {
        res.IsSuccessStatusCode.Should().BeTrue(await res.Content.ReadAsStringAsync());
        return await res.JsonAsync();
    }

    private static string[] Keys(JsonElement e) => e.EnumerateObject().Select(p => p.Name).ToArray();

    [Fact]
    public void The_tables_have_Trackings_columns()
    {
        string[] Props<T>() => typeof(T).GetProperties().Select(p => p.Name).Where(n => n != "FactionPlanId").ToArray();

        // Tracking's columns minus EventId/Event (Planning has FactionPlanId), then Planning's additions.
        Props<MapRoute>().Should().BeEquivalentTo("Id", "WireId", "Label", "Color", "AuthorWireId", "CreatedAt", "Points");
        Props<MapRoutePoint>().Should().BeEquivalentTo("Id", "RouteId", "Ordinal", "LatE7", "LonE7");
        Props<MapZone>().Should().BeEquivalentTo("Id", "Type", "PolygonJson", "FillColorRgb", "FillOpacityPct", "Label", "CreatedAt",
            /* Planning */ "AudienceScope", "AudienceUnitId", "LeadersOnly");
        Props<MapStructure>().Should().BeEquivalentTo("Id", "Number", "LatE7", "LonE7", "FootprintJson", "Label", "Source", "CreatedAt");
        Props<MapStreetLabel>().Should().BeEquivalentTo("Id", "GeometryJson", "Name", "Source", "CreatedAt");
        Props<MapPoi>().Should().BeEquivalentTo("Id", "WireId", "Icon", "Color", "Affiliation", "Name", "LatE7", "LonE7", "RadiusM",
            "AudienceScope", "AudienceUnitWireId", "IsObjective", "ExpireT", "Retracted", "AuthorWireId", "CreatedAt",
            /* Planning */ "AudienceUnitId", "LeadersOnly");

        string[] ao = ["AoBoundaryGeoJson", "GridMode", "GridCellMeters", "GridOriginLatE7", "GridOriginLonE7", "GridLabelPlacement",
            "GridLabelSize", "GridLineWidthPx", "GridLineOpacityPct", "GridLineColor", "BasemapJson", "CenterLatE7", "CenterLonE7"];
        typeof(FactionPlan).GetProperties().Select(p => p.Name).Should().Contain(ao);

        // Enum names and numbers are Tracking's.
        Enum.GetValues<ZoneType>().Select(v => $"{v}={(int)v}").Should().Equal("OutOfPlay=0", "Staging=1", "Spawn=2", "NoFire=3", "Objective=4", "Custom=5");
        Enum.GetValues<GridMode>().Select(v => $"{v}={(int)v}").Should().Equal("None=0", "Simple=1", "Military=2");
        Enum.GetValues<AudienceScope>().Select(v => $"{v}={(int)v}").Should().Equal("Faction=1", "Platoon=2", "Squad=3");
        Enum.GetValues<IconType>().Should().HaveCount(14);
        ((int)IconType.Medic).Should().Be(13);
    }

    [Fact]
    public async Task The_wire_shapes_are_the_ones_Trackings_editor_reads()
    {
        JsonElement ao = await OkAsync(await _owner.Client.PutAsJsonAsync(P("boundary"), Poly));
        Keys(ao).Should().BeEquivalentTo("boundary", "grid", "basemap");
        Keys(ao.GetProperty("grid")).Should().BeEquivalentTo("mode", "cellMeters", "originLatE7", "originLonE7", "labelPlacement",
            "labelSize", "lineWidthPx", "lineOpacityPct", "lineColor");
        ao.GetProperty("boundary").GetProperty("type").GetString().Should().Be("Polygon");

        JsonElement route = await OkAsync(await _owner.Client.PostAsJsonAsync(P("routes"),
            new { label = "Axis Hammer", color = 0x22c55e, points = new[] { new { latE7 = 302_000_000, lonE7 = -977_000_000 }, new { latE7 = 302_100_000, lonE7 = -977_100_000 } } }));
        Keys(route).Should().BeEquivalentTo("wireId", "label", "color", "points", "authorWireId", "createdAt");
        route.GetProperty("wireId").GetUInt32().Should().Be(1);

        JsonElement zone = await OkAsync(await _owner.Client.PostAsJsonAsync(P("zones"), new { type = "Spawn", polygon = Poly, label = "Raven staging" }));
        Keys(zone).Should().Contain(["id", "type", "polygon", "fillColorRgb", "fillOpacityPct", "label", "createdAt"]);
        zone.GetProperty("fillColorRgb").GetInt32().Should().Be(0x22C55E, "Tracking's default color for a Spawn zone");
        zone.GetProperty("fillOpacityPct").GetInt32().Should().Be(25);

        JsonElement structure = await OkAsync(await _owner.Client.PostAsJsonAsync(P("structures"), new { latE7 = 302_000_000, lonE7 = -977_000_000, label = "Barn" }));
        Keys(structure).Should().BeEquivalentTo("id", "number", "latE7", "lonE7", "footprint", "label", "source", "createdAt");
        structure.GetProperty("source").GetString().Should().Be("Manual");

        JsonElement street = await OkAsync(await _owner.Client.PostAsJsonAsync(P("streets"),
            new { name = "Ranch Rd", geometry = new { type = "LineString", coordinates = new[] { new[] { -97.8, 30.2 }, new[] { -97.7, 30.2 } } } }));
        Keys(street).Should().BeEquivalentTo("id", "name", "geometry", "source", "createdAt");

        JsonElement poi = await OkAsync(await _owner.Client.PostAsJsonAsync(P("pois"), new { icon = "Fob", color = 0x2ec4b6, latE7 = 302_000_000, lonE7 = -977_000_000, radiusM = 0, name = "FOB North" }));
        Keys(poi).Should().Contain(["wireId", "icon", "color", "affiliation", "latE7", "lonE7", "radiusM", "audience", "objective", "name", "expireT", "retracted", "authorWireId", "createdAt"]);
        Keys(poi.GetProperty("audience")).Should().Contain(["scope", "unitWireId"]);

        // And the lists come wrapped the way Tracking wraps them.
        foreach ((string path, string key) in new[] { ("routes", "routes"), ("zones", "zones"), ("structures", "structures"), ("streets", "streets"), ("pois", "pois") })
            (await _owner.Client.GetFromJsonAsync<JsonElement>(P(path))).GetProperty(key).GetArrayLength().Should().Be(1, path);
    }

    [Fact]
    public async Task Points_and_zones_take_an_audience_and_leaders_only_is_flagged_as_never_sent()
    {
        (Guid platoon, Guid squad) = await _f.AddUnitsAsync(_planId);
        JsonElement everyone = await OkAsync(await _owner.Client.PostAsJsonAsync(P("pois"), new { icon = "Rally", latE7 = 1, lonE7 = 1, radiusM = 0 }));
        everyone.GetProperty("audience").GetProperty("scope").GetString().Should().Be("Faction");
        everyone.GetProperty("sendsToTracking").GetBoolean().Should().BeTrue();

        JsonElement platoonPoi = await OkAsync(await _owner.Client.PostAsJsonAsync(P("pois"), new { icon = "Rally", latE7 = 1, lonE7 = 1, radiusM = 0, audience = new { scope = "Platoon", unitId = platoon } }));
        platoonPoi.GetProperty("audience").GetProperty("unitId").GetGuid().Should().Be(platoon);

        JsonElement cache = await OkAsync(await _owner.Client.PostAsJsonAsync(P("pois"), new { icon = "Cache", latE7 = 1, lonE7 = 1, radiusM = 0, name = "Cache 1", audience = new { scope = "Leaders" } }));
        cache.GetProperty("leadersOnly").GetBoolean().Should().BeTrue();
        cache.GetProperty("sendsToTracking").GetBoolean().Should().BeFalse("leaders-only points stay in Planning");
        cache.GetProperty("audience").GetProperty("scope").GetString().Should().Be("Leaders");
        (await _f.DbAsync(db => db.MapPois.SingleAsync(p => p.FactionPlanId == _planId && p.Name == "Cache 1"))).LeadersOnly.Should().BeTrue();

        JsonElement zone = await OkAsync(await _owner.Client.PostAsJsonAsync(P("zones"), new { type = "OutOfPlay", polygon = Poly, audience = new { scope = "Squad", unitId = squad } }));
        zone.GetProperty("audience").GetProperty("scope").GetString().Should().Be("Squad");
        JsonElement leadersZone = await OkAsync(await _owner.Client.PatchAsJsonAsync(P($"zones/{zone.GetProperty("id").GetGuid()}"), new { audience = new { scope = "Leaders" } }));
        leadersZone.GetProperty("sendsToTracking").GetBoolean().Should().BeFalse();

        // A unit from another plan, or a platoon audience with no unit, is refused.
        (_, Guid otherPlan) = await _f.NewPlanAsync();
        (Guid otherPlatoon, _) = await _f.AddUnitsAsync(otherPlan);
        (await _owner.Client.PostAsJsonAsync(P("pois"), new { icon = "Rally", latE7 = 1, lonE7 = 1, radiusM = 0, audience = new { scope = "Platoon", unitId = otherPlatoon } }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await _owner.Client.PostAsJsonAsync(P("pois"), new { icon = "Rally", latE7 = 1, lonE7 = 1, radiusM = 0, audience = new { scope = "Platoon" } }))
            .ReasonAsync()).Should().Be("audienceNeedsUnit");
    }

    [Fact]
    public async Task Trackings_rules_refuse_what_Tracking_would_refuse()
    {
        foreach ((string path, object body, string reason) in new (string, object, string)[]
                 {
                     ("zones", new { type = "Spawn", polygon = new { type = "LineString", coordinates = new[] { new[] { 0.0, 0.0 }, new[] { 1.0, 1.0 } } } }, "badPolygon"),
                     ("zones", new { type = "Lava", polygon = Poly }, "badZoneType"),
                     ("routes", new { label = "One point", color = 0, points = new[] { new { latE7 = 1, lonE7 = 1 } } }, "routeTooShort"),
                     ("routes", new { label = new string('x', 121), color = 0, points = new[] { new { latE7 = 1, lonE7 = 1 }, new { latE7 = 2, lonE7 = 2 } } }, "labelTooLong"),
                     ("pois", new { icon = "Rally", latE7 = 950_000_000, lonE7 = 1, radiusM = 0 }, "badPosition"),
                     ("pois", new { icon = "Spaceship", latE7 = 1, lonE7 = 1, radiusM = 0 }, "badIcon"),
                 })
        {
            HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(P(path), body);
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest, reason);
            (await res.ReasonAsync()).Should().Be(reason);
        }

        (await (await _owner.Client.PutAsJsonAsync(P("grid"), new { mode = "Hex", cellMeters = 100 })).ReasonAsync()).Should().Be("badGridMode");
        (await (await _owner.Client.PutAsJsonAsync(P("grid"), new { mode = "Military", cellMeters = 0 })).ReasonAsync()).Should().Be("badCellSize");
        (await (await _owner.Client.PutAsJsonAsync(P("basemap"), new { tileUrl = "http://tiles.example/{z}/{x}/{y}.png", attested = true })).ReasonAsync()).Should().Be("badTileUrl");
        (await (await _owner.Client.PutAsJsonAsync(P("basemap"), new { tileUrl = "https://tiles.example/{z}/{x}.png", attested = true })).ReasonAsync()).Should().Be("badTileUrl");
        (await (await _owner.Client.PutAsJsonAsync(P("basemap"), new { tileUrl = "https://tiles.example/{z}/{x}/{y}.png" })).ReasonAsync()).Should().Be("notAttested");

        // Nothing refused was stored.
        (await _f.DbAsync(db => db.MapZones.CountAsync(z => z.FactionPlanId == _planId))).Should().Be(0);
        (await _f.DbAsync(db => db.MapRoutes.CountAsync(z => z.FactionPlanId == _planId))).Should().Be(0);
        (await _f.DbAsync(db => db.MapPois.CountAsync(z => z.FactionPlanId == _planId))).Should().Be(0);
    }

    [Fact]
    public async Task The_AO_grid_and_base_layer_round_trip_and_the_boundary_clears()
    {
        await OkAsync(await _owner.Client.PutAsJsonAsync(P("boundary"), Poly));
        await OkAsync(await _owner.Client.PutAsJsonAsync(P("grid"), new { mode = "military", cellMeters = 100, labelPlacement = "Edge", lineColor = "black" }));
        JsonElement ao = await OkAsync(await _owner.Client.PutAsJsonAsync(P("basemap"),
            new { name = "Kestrel event map", tileUrl = "https://tiles.example/{z}/{x}/{y}.png", attribution = "Kestrel Ranch", minZoom = 13, maxZoom = 18, attested = true }));

        ao.GetProperty("grid").GetProperty("mode").GetString().Should().Be("Military");
        ao.GetProperty("grid").GetProperty("labelPlacement").GetString().Should().Be("Edge");
        ao.GetProperty("grid").GetProperty("lineColor").GetString().Should().Be("black");
        ao.GetProperty("basemap").GetProperty("maxZoom").GetInt32().Should().Be(18);
        ao.GetProperty("basemap").GetProperty("attestedAt").ValueKind.Should().Be(JsonValueKind.String);

        JsonElement read = await _owner.Client.GetFromJsonAsync<JsonElement>(P("ao-config"));
        read.GetProperty("boundary").ToString().Should().Be(ao.GetProperty("boundary").ToString());

        JsonElement cleared = await OkAsync(await _owner.Client.PutAsync(P("boundary"), JsonContent.Create<object?>(null)));
        cleared.GetProperty("boundary").ValueKind.Should().Be(JsonValueKind.Null);
        (await _f.DbAsync(db => db.PlanActivities.CountAsync(a => a.FactionPlanId == _planId && a.Action.StartsWith("map.") && a.Action != "map.tileTest"))).Should().Be(4);
    }

    [Fact]
    public async Task Only_staff_read_or_change_the_map_here()
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        Person stranger = await _f.PersonAsync();
        Person coLeader = await _f.NewCoLeaderAsync(_planId);

        (await coLeader.Client.GetAsync(P("ao-config"))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await coLeader.Client.PostAsJsonAsync(P("pois"), new { icon = "Rally", latE7 = 1, lonE7 = 1, radiusM = 0 })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await player.Client.GetAsync(P("ao-config"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await player.Client.PostAsJsonAsync(P("pois"), new { icon = "Rally", latE7 = 1, lonE7 = 1, radiusM = 0 })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await stranger.Client.GetAsync(P("pois"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
