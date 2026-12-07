using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Maps;

/// <summary>
/// The player map view (MP3, #1030): the audience filter runs on the server.
///
/// THE SEED HAS ONE ITEM FOR EACH AUDIENCE, named for who should see it, as a point AND as a zone.
/// Each reader's list is compared to the exact set it must see. A filter that drops too much fails
/// as surely as one that leaks, and the owner's full list is the control: if the seed did not land,
/// the owner sees fewer than seven and the test fails before any player assertion means anything.
/// </summary>
public class PlayerMapTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private Guid _platoonA, _squadA, _platoonB, _squadB;

    private const string Square = """{"type":"Polygon","coordinates":[[[-97.80,30.20],[-97.70,30.20],[-97.70,30.30],[-97.80,30.20]]]}""";
    private static JsonElement Poly => JsonDocument.Parse(Square).RootElement;

    private static readonly string[] All = ["side", "leaders", "platoonA", "squadA", "platoonB", "squadB", "sideToo"];

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
        (_platoonA, _squadA) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        (_platoonB, _squadB) = await _f.AddUnitsAsync(_planId, "2nd Platoon", "2-1 Cobra");

        (await _owner.Client.PutAsJsonAsync($"api/plans/{_planId}/map/boundary", Poly)).EnsureSuccessStatusCode();
        (await _owner.Client.PutAsJsonAsync($"api/plans/{_planId}/map/grid", new { mode = "Military", cellMeters = 100 })).EnsureSuccessStatusCode();

        foreach ((string name, object audience) in new (string, object)[]
                 {
                     ("side", new { scope = "Faction" }),
                     ("leaders", new { scope = "Leaders" }),
                     ("platoonA", new { scope = "Platoon", unitId = _platoonA }),
                     ("squadA", new { scope = "Squad", unitId = _squadA }),
                     ("platoonB", new { scope = "Platoon", unitId = _platoonB }),
                     ("squadB", new { scope = "Squad", unitId = _squadB }),
                     ("sideToo", new { scope = "Faction" }),
                 })
        {
            HttpResponseMessage poi = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/map/pois",
                new { icon = "Rally", color = 0x22c55e, latE7 = 302_500_000, lonE7 = -977_500_000, radiusM = 0, objective = false, name, audience });
            poi.StatusCode.Should().Be(HttpStatusCode.Created, await poi.Content.ReadAsStringAsync());
            HttpResponseMessage zone = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/map/zones",
                new { type = "Staging", polygon = Poly, label = name, audience });
            zone.StatusCode.Should().Be(HttpStatusCode.Created, await zone.Content.ReadAsStringAsync());
        }
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private async Task<JsonElement> ViewAsync(Person who)
    {
        HttpResponseMessage res = await who.Client.GetAsync($"api/plans/{_planId}/map/player");
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return await res.JsonAsync();
    }

    private static string[] Names(JsonElement view, string list, string field) =>
        view.GetProperty(list).EnumerateArray().Select(e => e.GetProperty(field).GetString()!).ToArray();

    private async Task<Person> PlayerInAsync(Guid? platoon, Guid? squad, UnitRole unit = UnitRole.Player)
    {
        (Person p, Guid row) = await _f.NewPlayerAsync(_planId, unit: unit);
        await _f.DbAsync(async db =>
        {
            EventPlayer r = await db.EventPlayers.FindAsync(row) ?? throw new InvalidOperationException("row");
            (r.PlatoonId, r.SquadId) = (platoon, squad);
            await db.SaveChangesAsync();
            return 0;
        });
        return p;
    }

    [Fact]
    public async Task A_plain_player_sees_the_side_and_their_own_units_and_never_a_leaders_only_item()
    {
        // Control first: the owner sees all seven, leaders-only included.
        JsonElement owner = await ViewAsync(_owner);
        Names(owner, "pois", "name").Should().BeEquivalentTo(All);
        Names(owner, "zones", "label").Should().BeEquivalentTo(All);

        Person player = await PlayerInAsync(_platoonA, _squadA);
        JsonElement view = await ViewAsync(player);
        string[] expected = ["side", "platoonA", "squadA", "sideToo"];
        Names(view, "pois", "name").Should().BeEquivalentTo(expected);
        Names(view, "zones", "label").Should().BeEquivalentTo(expected);
        view.GetRawText().Should().NotContain("\"leaders\"").And.NotContain("leadersOnly");
    }

    [Fact]
    public async Task A_player_known_only_by_squad_still_sees_their_platoons_items()
    {
        // An import can set the squad and leave the platoon empty; the squad's platoon counts.
        Person player = await PlayerInAsync(null, _squadA);
        Names(await ViewAsync(player), "pois", "name").Should().BeEquivalentTo("side", "platoonA", "squadA", "sideToo");
    }

    [Fact]
    public async Task A_player_with_no_unit_sees_only_the_sides_items()
    {
        Person player = await PlayerInAsync(null, null);
        JsonElement view = await ViewAsync(player);
        Names(view, "pois", "name").Should().BeEquivalentTo("side", "sideToo");
        Names(view, "zones", "label").Should().BeEquivalentTo("side", "sideToo");
    }

    [Fact]
    public async Task A_unit_leader_sees_the_leaders_only_items()
    {
        Person leader = await PlayerInAsync(_platoonA, _squadA, UnitRole.SquadLeader);
        Names(await ViewAsync(leader), "pois", "name").Should().BeEquivalentTo(All);
    }

    [Fact]
    public async Task The_view_carries_the_AO_and_grid_and_no_send_details()
    {
        JsonElement view = await ViewAsync(await PlayerInAsync(_platoonA, _squadA));
        view.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("boundary", "grid", "pois", "zones");
        view.GetProperty("boundary").GetProperty("type").GetString().Should().Be("Polygon");
        view.GetProperty("grid").GetProperty("mode").GetString().Should().Be("Military");
        view.GetProperty("pois")[0].EnumerateObject().Select(p => p.Name).Should().NotContain(["audience", "leadersOnly", "sendsToTracking"]);
    }

    [Fact]
    public async Task A_stranger_gets_404()
    {
        Person stranger = await _f.PersonAsync();
        (await stranger.Client.GetAsync($"api/plans/{_planId}/map/player")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
