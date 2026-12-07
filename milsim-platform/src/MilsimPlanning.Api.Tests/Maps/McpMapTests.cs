using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Plans;

namespace MilsimPlanning.Api.Tests.Maps;

/// <summary>
/// The MCP tools <c>set_map</c> and <c>validate_map</c> (#1031) through /plan/mcp with an assistant's
/// token: the editor's rules, all or nothing, a read token refused, and validate_map giving the SAME
/// rows as <c>GET map/check</c>, the one place G01's map rows come from.
/// </summary>
public class McpMapTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private HttpClient _bot = null!;

    private static readonly double[][] Ring = [[-97.753, 30.247], [-97.744, 30.2462], [-97.7448, 30.253], [-97.7538, 30.2537], [-97.753, 30.247]];
    private static object Ao => new { type = "Polygon", coordinates = new[] { Ring } };

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
        _bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "write"));
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private Task<(JsonElement Answer, bool IsError)> CallAsync(string tool, object args, HttpClient? c = null) =>
        McpCreatePlanTests.CallAsync(c ?? _bot, tool, args);

    private object FullMap(Guid squad) => new
    {
        planId = _planId,
        boundary = Ao,
        grid = new { mode = "Military", cellMeters = 100 },
        baseLayer = "Satellite",
        points = new object[]
        {
            new { icon = "Objective", latE7 = 302_515_000, lonE7 = -977_470_000, name = "CP1" },
            new { icon = "Rally", latE7 = 302_485_000, lonE7 = -977_515_000, name = "Viper RP", audience = new { scope = "Squad", unitId = squad } },
            new { icon = "Hazard", latE7 = 302_500_000, lonE7 = -977_500_000, name = "Cache", audience = new { scope = "Leaders" } },
        },
        zones = new object[]
        {
            new { type = "Spawn", polygon = Ao, label = "Raven spawn" },
        },
    };

    private static string[] Keys(JsonElement rows) => rows.EnumerateArray().Select(r => r.GetProperty("key").GetString()!).ToArray();
    private static JsonElement Row(JsonElement rows, string key) => rows.EnumerateArray().Single(r => r.GetProperty("key").GetString() == key);

    [Fact]
    public async Task Both_tools_are_registered_with_an_input_schema_and_a_description()
    {
        (_, JsonElement list, _) = await McpTests.RpcAsync(_bot, "tools/list");
        JsonElement[] tools = list.GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();

        JsonElement set = tools.Single(t => t.GetProperty("name").GetString() == "set_map");
        set.GetProperty("description").GetString().Should().Contain("REPLACES").And.Contain("never sent to Tracking");
        set.GetProperty("inputSchema").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .Should().Contain(["planId", "boundary", "grid", "baseLayer", "eventMap", "points", "zones"]);
        set.GetProperty("inputSchema").GetProperty("required").EnumerateArray().Select(r => r.GetString()).Should().BeEquivalentTo("planId");

        JsonElement validate = tools.Single(t => t.GetProperty("name").GetString() == "validate_map");
        validate.GetProperty("description").GetString().Should().Contain("tile test").And.Contain("notSent");
        validate.GetProperty("inputSchema").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo("planId", "runTileTest");
    }

    [Fact]
    public async Task Set_map_saves_the_AO_grid_points_and_zones_as_the_editor_would()
    {
        (_, Guid squad) = await _f.AddUnitsAsync(_planId);
        (JsonElement answer, bool isError) = await CallAsync("set_map", FullMap(squad));
        isError.Should().BeFalse(answer.ToString());

        // What the editor reads back is what the tool saved.
        JsonElement ao = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/map/ao-config");
        ao.GetProperty("boundary").GetProperty("type").GetString().Should().Be("Polygon");
        ao.GetProperty("grid").GetProperty("mode").GetString().Should().Be("Military");
        JsonElement pois = (await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/map/pois")).GetProperty("pois");
        pois.EnumerateArray().Select(p => (p.GetProperty("name").GetString(), p.GetProperty("audience").GetProperty("scope").GetString()))
            .Should().BeEquivalentTo([("CP1", "Faction"), ("Viper RP", "Squad"), ("Cache", "Leaders")]);
        pois.EnumerateArray().Single(p => p.GetProperty("name").GetString() == "CP1").GetProperty("objective").GetBoolean().Should().BeTrue();
        (await _f.DbAsync(db => db.MapZones.CountAsync(z => z.FactionPlanId == _planId))).Should().Be(1);

        // The answer carries the check, and the leaders-only point is listed as not sent.
        answer.GetProperty("check").GetProperty("notSent").EnumerateArray().Single().GetString().Should().Be("1 leaders-only point: Cache");

        // Audited as the assistant, and the changes are in the plan's activity as the assistant's.
        (await _f.DbAsync(db => db.McpToolCalls.AnyAsync(c => c.Tool == "set_map" && c.FactionPlanId == _planId && c.Via == "AI assistant (Claude)" && c.Ok)))
            .Should().BeTrue();
        (await _f.DbAsync(db => db.PlanActivities.CountAsync(a => a.FactionPlanId == _planId && a.Action.StartsWith("map.") && a.Via == "AI assistant (Claude)")))
            .Should().BeGreaterThanOrEqualTo(5);

        // A second call with a shorter list replaces, not appends.
        (answer, isError) = await CallAsync("set_map", new { planId = _planId, points = new[] { new { icon = "Rally", latE7 = 302_500_000, lonE7 = -977_500_000, name = "RP2" } } });
        isError.Should().BeFalse(answer.ToString());
        answer.GetProperty("points").EnumerateArray().Select(p => p.GetProperty("name").GetString()).Should().Equal("RP2");
        answer.GetProperty("ao").GetProperty("boundary").ValueKind.Should().Be(JsonValueKind.Object, "a left-out boundary keeps the saved one");
    }

    [Fact]
    public async Task Set_map_changes_nothing_when_one_part_is_refused()
    {
        (JsonElement answer, bool isError) = await CallAsync("set_map", new
        {
            planId = _planId,
            boundary = Ao,
            points = new object[]
            {
                new { icon = "Rally", latE7 = 302_500_000, lonE7 = -977_500_000, name = "Good" },
                new { icon = "Rally", latE7 = 302_500_000, lonE7 = -977_500_000, name = new string('x', 121) },
            },
        });
        isError.Should().BeTrue();
        answer.GetProperty("reason").GetString().Should().Be("nameTooLong");
        (await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.AoBoundaryGeoJson).SingleAsync())).Should().BeNull();
        (await _f.DbAsync(db => db.MapPois.CountAsync(p => p.FactionPlanId == _planId))).Should().Be(0);
    }

    [Fact]
    public async Task A_read_token_cannot_set_the_map_and_a_player_cannot_check_it()
    {
        HttpClient reader = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Reader", scope: "read"));
        (JsonElement answer, bool isError) = await CallAsync("set_map", new { planId = _planId, boundary = Ao }, reader);
        isError.Should().BeTrue();
        answer.GetProperty("reason").GetString().Should().Be("readOnlyToken");
        (await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.AoBoundaryGeoJson).SingleAsync())).Should().BeNull();

        (Person player, _) = await _f.NewPlayerAsync(_planId);
        HttpClient playerBot = _f.ClientWith(_f.Tracking.ApiToken(player.Id, player.Email, name: "Claude", scope: "write"));
        (answer, isError) = await CallAsync("validate_map", new { planId = _planId }, playerBot);
        isError.Should().BeTrue();
        answer.GetProperty("status").GetInt32().Should().Be(403);
        (answer, isError) = await CallAsync("set_map", new { planId = _planId, boundary = Ao }, playerBot);
        isError.Should().BeTrue();
        answer.GetProperty("status").GetInt32().Should().Be(403);

        // Control: the owner's own assistant gets the check.
        (_, isError) = await CallAsync("validate_map", new { planId = _planId });
        isError.Should().BeFalse();
    }

    [Fact]
    public async Task Validate_map_runs_the_tile_test_and_gives_the_same_rows_as_the_check_endpoint()
    {
        (_, Guid squad) = await _f.AddUnitsAsync(_planId);
        (await CallAsync("set_map", FullMap(squad))).IsError.Should().BeFalse();
        int before = _f.Tiles.Requests.Count;

        (JsonElement answer, bool isError) = await CallAsync("validate_map", new { planId = _planId });
        isError.Should().BeFalse(answer.ToString());
        answer.GetProperty("tileTestRun").GetBoolean().Should().BeTrue();
        _f.Tiles.Requests.Count.Should().Be(before + 2, "zoom 13 and zoom 16, at the AO's center");

        JsonElement rows = answer.GetProperty("rows");
        Keys(rows).Should().Equal("ao", "tileTest", "pack", "names");
        rows.EnumerateArray().Select(r => r.GetProperty("state").GetString()).Should().AllBe("ok");
        Row(rows, "ao").GetProperty("detail").GetString().Should().StartWith("Drawn · 0.");
        Row(rows, "tileTest").GetProperty("detail").GetString().Should().StartWith("Satellite loaded at zoom 13 and 16");
        Row(rows, "pack").GetProperty("detail").GetString().Should().MatchRegex(@"^≈ \d+ tiles · zoom 13–16 \(Satellite packs stop at 16\)$");

        // THE SAME FINDINGS as the endpoint G01 reads, field for field.
        JsonElement page = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/map/check");
        // Compared as values: the two serializers escape "·" differently, which is not a difference.
        static string[] Flat(JsonElement rs) => rs.EnumerateArray().Select(r =>
            string.Join("|", r.EnumerateObject().Select(p => $"{p.Name}={p.Value.GetString()}"))).ToArray();
        Flat(rows).Should().Equal(Flat(page.GetProperty("rows")));
        answer.GetProperty("notSent").EnumerateArray().Select(n => n.GetString())
            .Should().Equal(page.GetProperty("notSent").EnumerateArray().Select(n => n.GetString())).And.HaveCount(1);
    }

    [Fact]
    public async Task A_failed_tile_test_and_a_unit_name_too_long_for_Tracking_fail_their_rows()
    {
        (await CallAsync("set_map", new { planId = _planId, boundary = Ao })).IsError.Should().BeFalse();
        _f.Tiles.Missing.Add(16);
        // Planning takes a unit name up to 100 characters; Tracking takes 32.
        await _f.AddUnitsAsync(_planId, "1st Platoon", "Second squad of the first platoon, north");
        (JsonElement answer, _) = await CallAsync("validate_map", new { planId = _planId });
        JsonElement rows = answer.GetProperty("rows");
        Row(rows, "tileTest").GetProperty("state").GetString().Should().Be("fail");
        Row(rows, "tileTest").GetProperty("detail").GetString().Should().StartWith("Zoom 16 failed");
        Row(rows, "names").GetProperty("state").GetString().Should().Be("fail");
        Row(rows, "names").GetProperty("detail").GetString().Should().Be("1 unit label longer than 32 characters: 1st Platoon/Second squad of the first platoon, north. Shorten the unit names.");
        // Control: the AO row is still fine, so the fails are about these two things.
        Row(rows, "ao").GetProperty("state").GetString().Should().Be("ok");
    }

    [Fact]
    public async Task A_read_token_gets_the_saved_tile_test_and_runs_none()
    {
        (await CallAsync("set_map", new { planId = _planId, boundary = Ao })).IsError.Should().BeFalse();
        int before = _f.Tiles.Requests.Count;
        HttpClient reader = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Reader", scope: "read"));

        (JsonElement answer, bool isError) = await CallAsync("validate_map", new { planId = _planId }, reader);
        isError.Should().BeFalse(answer.ToString());
        answer.GetProperty("tileTestRun").GetBoolean().Should().BeFalse();
        answer.GetProperty("note").GetString().Should().Contain("can only read");
        _f.Tiles.Requests.Count.Should().Be(before);
    }

    [Fact]
    public async Task With_no_map_every_row_says_what_to_do()
    {
        (JsonElement answer, bool isError) = await CallAsync("validate_map", new { planId = _planId });
        isError.Should().BeFalse(answer.ToString());
        answer.GetProperty("note").GetString().Should().Be("There is no AO, so the tile test was not run.");
        JsonElement rows = answer.GetProperty("rows");
        Row(rows, "ao").GetProperty("state").GetString().Should().Be("fail");
        Row(rows, "tileTest").GetProperty("state").GetString().Should().Be("fail");
        Row(rows, "pack").GetProperty("state").GetString().Should().Be("fail");
        answer.GetProperty("notSent").GetArrayLength().Should().Be(0);
    }
}
