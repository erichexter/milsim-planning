using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Maps;
using MilsimPlanning.Api.Tests.Fixtures;
using Box = MilsimPlanning.Api.Maps.MapPackService.Box;

namespace MilsimPlanning.Api.Tests.Maps;

/// <summary>
/// MP1 (#1027): the offline pack estimate, the zoom range per base layer, and the tile test against
/// a fake tile server (<see cref="FakeTileServer"/>) under the real HTTP tile fetcher.
///
/// THE EXPECTED COUNTS ARE TRACKING'S OWN TEST VECTORS, copied from airsoft-app at 10db35a
/// (apps/android/app/src/test/kotlin/com/airsoft/field/map/OfflineTilesTest.kt). If Planning's
/// estimate drifts from the number players see on their phones, these fail.
/// </summary>
public class MapPackTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    // About 1.54 km by 1.55 km near Austin: the README's 2.4 km² sample AO.
    private const string Ao = """{"type":"Polygon","coordinates":[[[-97.800,30.250],[-97.784,30.250],[-97.784,30.264],[-97.800,30.264],[-97.800,30.250]]]}""";

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private string P(string path) => $"api/plans/{_planId}/map/{path}";

    private static async Task<JsonElement> OkAsync(HttpResponseMessage res)
    {
        res.IsSuccessStatusCode.Should().BeTrue(await res.Content.ReadAsStringAsync());
        return await res.JsonAsync();
    }

    private static Box BBox(double w, double s, double e, double n) => new(s, w, n, e);

    private async Task DrawAoAsync() =>
        await OkAsync(await _owner.Client.PutAsJsonAsync(P("boundary"), JsonDocument.Parse(Ao).RootElement));

    private string[] Fetched() => _f.Tiles.Requests.Select(u => u.ToString()).ToArray();

    [Fact]
    public void The_estimate_matches_Trackings_vectors_and_the_README_sample()
    {
        // OfflineTilesTest: "the shared vectors produce exactly these tile counts".
        MapPackService.TileCount(BBox(-84.41, 33.755, -84.375, 33.785), 13, 16).Should().Be(97);
        MapPackService.TileCount(BBox(-84.50, 33.70, -84.30, 33.85), 13, 16).Should().Be(1_696);
        MapPackService.TileCount(BBox(-85.0, 33.4, -84.0, 34.1), 13, 16).Should().Be(37_671);
        // "each zoom level contributes its own span product": 2x2, 3x3, 5x4, 8x8.
        Box small = BBox(-84.41, 33.755, -84.375, 33.785);
        new[] { 13, 14, 15, 16 }.Select(z => MapPackService.TileCount(small, z, z)).Should().Equal(4, 9, 20, 64);
        // iOS's boxes. The first is the README's sample: about 30 tiles, about 1.5 MB.
        MapPackService.TileCount(BBox(-97.80, 30.25, -97.78, 30.27), 13, 16).Should().Be(30);
        MapPackService.TileCount(BBox(-98.0, 30.0, -97.5, 30.5), 13, 16).Should().Be(13_120);
        MapPackService.TileCount(BBox(-97.8, 30.2, -97.7, 30.3), 13, 16).Should().Be(585);
        MapPackService.TileCount(BBox(-84.4, 33.7, -84.4, 33.7), 13, 16).Should().Be(0);

        PackEstimate sample = MapPackService.Estimate(BBox(-97.80, 30.25, -97.78, 30.27), 13, 16);
        sample.Tiles.Should().Be(30);
        sample.Bytes.Should().Be(1_536_000); // 30 × 50 KiB: "about 1.5 MB"
        sample.Warn.Should().BeFalse();
        sample.TopZoomDropped.Should().BeFalse();

        PackEstimate warns = MapPackService.Estimate(BBox(-98.0, 30.0, -97.5, 30.5), 13, 16);
        warns.Warn.Should().BeTrue("13,120 tiles is above Tracking's 12,000");
        warns.TopZoomDropped.Should().BeFalse();

        // "past the hard cap": above 40,000 the top zoom comes off until it fits.
        PackEstimate big = MapPackService.Estimate(BBox(-85.5, 33.2, -83.5, 34.4), 13, 16);
        big.TopZoomDropped.Should().BeTrue();
        big.EffectiveMaxZoom.Should().Be(15);
        big.Tiles.Should().BeLessThanOrEqualTo(MapPackService.HardCapTiles);
        big.Tiles.Should().Be((int)MapPackService.TileCount(BBox(-85.5, 33.2, -83.5, 34.4), 13, 15));
    }

    [Fact]
    public void The_pack_region_is_the_AO_padded_like_Tracking()
    {
        // AoCamera.frame: 12% a side.
        Box padded = MapPackService.Pad(BBox(-84.41, 33.755, -84.375, 33.785));
        padded.West.Should().BeApproximately(-84.41 - 0.035 * 0.12, 1e-12);
        padded.North.Should().BeApproximately(33.785 + 0.03 * 0.12, 1e-12);
        // A sliver still gets at least 0.00045° a side.
        Box sliver = MapPackService.Pad(BBox(-84.4, 33.7, -84.4, 33.7001));
        sliver.East.Should().BeApproximately(-84.4 + 0.00045, 1e-12);
    }

    [Fact]
    public async Task The_summary_shows_the_AO_the_layer_the_range_and_the_pack()
    {
        JsonElement empty = await OkAsync(await _owner.Client.GetAsync(P("summary")));
        empty.GetProperty("hasAo").GetBoolean().Should().BeFalse();
        empty.GetProperty("pack").ValueKind.Should().Be(JsonValueKind.Null);
        empty.GetProperty("baseLayer").GetString().Should().Be("Satellite");
        (empty.GetProperty("minZoom").GetInt32(), empty.GetProperty("maxZoom").GetInt32()).Should().Be((13, 16));

        await DrawAoAsync();
        JsonElement s = await OkAsync(await _owner.Client.GetAsync(P("summary")));
        s.GetProperty("hasAo").GetBoolean().Should().BeTrue();
        s.GetProperty("areaKm2").GetDouble().Should().BeApproximately(2.39, 0.02);
        (s.GetProperty("minZoomAllowed").GetInt32(), s.GetProperty("maxZoomAllowed").GetInt32()).Should().Be((13, 16));
        long expected = MapPackService.TileCount(MapPackService.Pad(MapPackService.Bounds(Ao)!.Value), 13, 16);
        s.GetProperty("pack").GetProperty("tiles").GetInt32().Should().Be((int)expected);
        s.GetProperty("pack").GetProperty("bytes").GetInt64().Should().Be(expected * 51_200);
        s.GetProperty("tileTest").ValueKind.Should().Be(JsonValueKind.Null, "no base layer or range was saved yet");
    }

    [Fact]
    public async Task Saving_the_range_tests_the_AO_center_tile_at_the_lowest_and_highest_zoom()
    {
        await DrawAoAsync();
        JsonElement s = await OkAsync(await _owner.Client.PutAsJsonAsync(P("pack-range"), new { minZoom = 13, maxZoom = 16 }));

        Fetched().Should().Equal(
            "https://tiles.hexception.com/usgs/imagery/13/3373/1870",
            "https://tiles.hexception.com/usgs/imagery/16/26984/14965");
        JsonElement t = s.GetProperty("tileTest");
        t.GetProperty("passed").GetBoolean().Should().BeTrue();
        t.GetProperty("at").GetDateTimeOffset().Should().Be(_f.Clock.GetUtcNow());
        (t.GetProperty("minZoom").GetInt32(), t.GetProperty("maxZoom").GetInt32()).Should().Be((13, 16));

        // The result is stored: the summary shows it later without testing again.
        JsonElement later = await OkAsync(await _owner.Client.GetAsync(P("summary")));
        later.GetProperty("tileTest").GetProperty("passed").GetBoolean().Should().BeTrue();
        _f.Tiles.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_layer_that_fails_says_which_zoom_and_why()
    {
        await DrawAoAsync();

        _f.Tiles.Missing.Add(16);
        JsonElement t = (await OkAsync(await _owner.Client.PostAsync(P("tile-test"), null))).GetProperty("tileTest");
        t.GetProperty("passed").GetBoolean().Should().BeFalse();
        t.GetProperty("error").GetString().Should().Be("Zoom 16 failed: the tile server answered 404.");

        _f.Tiles.Missing.Clear();
        _f.Tiles.ContentType = "text/html";
        t = (await OkAsync(await _owner.Client.PostAsync(P("tile-test"), null))).GetProperty("tileTest");
        t.GetProperty("error").GetString().Should().Be("Zoom 13 failed: the tile server sent text/html, not an image.");

        _f.Tiles.ContentType = "image/png";
        _f.Tiles.Down = true;
        t = (await OkAsync(await _owner.Client.PostAsync(P("tile-test"), null))).GetProperty("tileTest");
        t.GetProperty("error").GetString().Should().Be("Zoom 13 failed: the tile server did not answer.");

        _f.Tiles.Down = false;
        t = (await OkAsync(await _owner.Client.PostAsync(P("tile-test"), null))).GetProperty("tileTest");
        t.GetProperty("passed").GetBoolean().Should().BeTrue();
        t.GetProperty("error").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Satellite_stops_at_16_and_only_the_event_map_goes_to_18()
    {
        await DrawAoAsync();
        (await (await _owner.Client.PutAsJsonAsync(P("pack-range"), new { minZoom = 13, maxZoom = 17 })).ReasonAsync()).Should().Be("badZoomRange");
        (await (await _owner.Client.PutAsJsonAsync(P("pack-range"), new { minZoom = 12, maxZoom = 16 })).ReasonAsync()).Should().Be("badZoomRange");
        (await (await _owner.Client.PutAsJsonAsync(P("pack-range"), new { minZoom = 16, maxZoom = 14 })).ReasonAsync()).Should().Be("badZoomRange");

        // Saving the base layer runs the tile test, against the leader's own layer.
        await OkAsync(await _owner.Client.PutAsJsonAsync(P("basemap"),
            new { name = "Drone ortho", tileUrl = "https://drone.example.com/kestrel/{z}/{x}/{y}.png", attribution = "BARON", minZoom = 12, maxZoom = 20, attested = true }));
        Fetched().Should().Equal(
            "https://drone.example.com/kestrel/13/1870/3373.png",
            "https://drone.example.com/kestrel/16/14965/26984.png");

        JsonElement s = await OkAsync(await _owner.Client.PutAsJsonAsync(P("pack-range"), new { minZoom = 13, maxZoom = 18 }));
        s.GetProperty("baseLayer").GetString().Should().Be("Event map");
        (s.GetProperty("minZoomAllowed").GetInt32(), s.GetProperty("maxZoomAllowed").GetInt32()).Should().Be((13, 18));
        Fetched().Last().Should().Be("https://drone.example.com/kestrel/18/59862/107937.png");
        (await (await _owner.Client.PutAsJsonAsync(P("pack-range"), new { minZoom = 13, maxZoom = 19 })).ReasonAsync()).Should().Be("badZoomRange");

        // Back to Satellite: the range comes back down to 16.
        (await _owner.Client.PutAsync(P("basemap"), JsonContent.Create<object?>(null))).StatusCode.Should().Be(HttpStatusCode.OK);
        s = await OkAsync(await _owner.Client.GetAsync(P("summary")));
        (s.GetProperty("minZoom").GetInt32(), s.GetProperty("maxZoom").GetInt32()).Should().Be((13, 16));
        Fetched().Last().Should().Be("https://tiles.hexception.com/usgs/imagery/16/26984/14965");
    }

    [Fact]
    public async Task An_event_map_with_fewer_zooms_narrows_the_range()
    {
        await OkAsync(await _owner.Client.PutAsJsonAsync(P("basemap"),
            new { name = "Field map", tileUrl = "https://maps.example.com/{z}/{x}/{y}.png", attribution = "Kestrel", minZoom = 14, maxZoom = 17, attested = true }));
        JsonElement s = await OkAsync(await _owner.Client.GetAsync(P("summary")));
        (s.GetProperty("minZoomAllowed").GetInt32(), s.GetProperty("maxZoomAllowed").GetInt32()).Should().Be((14, 17));
        (s.GetProperty("minZoom").GetInt32(), s.GetProperty("maxZoom").GetInt32()).Should().Be((14, 16));
        _f.Tiles.Requests.Should().BeEmpty("there is no AO to test against yet");
    }

    [Fact]
    public async Task The_tile_test_needs_an_AO_and_staff()
    {
        (await (await _owner.Client.PostAsync(P("tile-test"), null)).ReasonAsync()).Should().Be("noAo");
        await DrawAoAsync();
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        (await player.Client.GetAsync(P("summary"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await player.Client.PostAsync(P("tile-test"), null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await player.Client.PutAsJsonAsync(P("pack-range"), new { minZoom = 13, maxZoom = 16 })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _f.Tiles.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.20.0.1", false)]
    [InlineData("192.168.2.50", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.100.1.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("::1", false)]
    [InlineData("fd7a:115c:a1e0::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("::ffff:192.168.1.1", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("104.16.0.1", true)]
    [InlineData("2606:4700::1111", true)]
    public void The_tile_test_reaches_only_public_addresses(string ip, bool allowed) =>
        PublicOnlyConnect.IsPublic(IPAddress.Parse(ip)).Should().Be(allowed);
}
