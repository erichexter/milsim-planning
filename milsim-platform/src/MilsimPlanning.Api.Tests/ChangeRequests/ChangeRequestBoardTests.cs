using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.ChangeRequests;

/// <summary>
/// R05 and the player's request (#1038): what a player asks for, the leaders' board with its three
/// tabs, unit leaders seeing their own unit's requests, and the player being told.
/// </summary>
public class ChangeRequestBoardTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private Guid _platoon1, _squad11, _squad12, _platoon2, _squad21;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
        (_platoon1, _squad11) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        _squad12 = await _f.DbAsync(async db =>
        {
            var s = new Squad { PlatoonId = _platoon1, Name = "1-2 Dagger", Order = 2 };
            db.Squads.Add(s);
            await db.SaveChangesAsync();
            return s.Id;
        });
        (_platoon2, _squad21) = await _f.AddUnitsAsync(_planId, "2nd Platoon", "2-1 Mako");
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private string P(string path = "") => $"api/plans/{_planId}/change-requests{path}";

    /// <summary>A player on the side, placed in a squad (or none), with a team.</summary>
    private async Task<(Person Who, Guid Row)> PlayerAsync(string name, string callsign, Guid? squad, string? team = null, UnitRole unit = UnitRole.Player)
    {
        (Person who, Guid row) = await _f.NewPlayerAsync(_planId, name, callsign, unit);
        Guid? platoon = squad is null ? null : await _f.DbAsync(db => db.Squads.Where(s => s.Id == squad).Select(s => (Guid?)s.PlatoonId).SingleAsync());
        await _f.DbAsync(db => db.EventPlayers.Where(p => p.Id == row).ExecuteUpdateAsync(x => x
            .SetProperty(p => p.SquadId, squad).SetProperty(p => p.PlatoonId, platoon).SetProperty(p => p.TeamAffiliation, team)));
        return (who, row);
    }

    private async Task<Guid> AskAsync(Person who, object body)
    {
        HttpResponseMessage res = await who.Client.PostAsJsonAsync(P(), body);
        res.StatusCode.Should().Be(HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.JsonAsync()).GetProperty("id").GetGuid();
    }

    private static string[] Callsigns(JsonElement board, string tab) =>
        board.GetProperty(tab).EnumerateArray().Select(r => r.GetProperty("player").GetProperty("callsign").GetString()!).ToArray();

    [Fact]
    public async Task A_player_asks_for_a_squad_and_sees_what_they_asked_for()
    {
        (Person wren, _) = await PlayerAsync("Al Diaz", "WREN", _squad11);
        await AskAsync(wren, new { note = "Please put me with my team in 1-2.", kind = "squad", targetSquadId = _squad12 });

        JsonElement mine = await wren.Client.GetFromJsonAsync<JsonElement>(P("/mine"));
        mine.GetProperty("status").GetString().Should().Be("Pending");
        mine.GetProperty("kind").GetString().Should().Be("squad");
        mine.GetProperty("target").GetString().Should().Be("1st Platoon · 1-2 Dagger");
    }

    [Fact]
    public async Task A_bad_kind_or_a_target_from_another_plan_is_refused()
    {
        (Person wren, _) = await PlayerAsync("Al Diaz", "WREN", _squad11);
        (_, Guid otherPlan) = await _f.NewPlanAsync();
        (_, Guid otherSquad) = await _f.AddUnitsAsync(otherPlan);

        HttpResponseMessage kind = await wren.Client.PostAsJsonAsync(P(), new { note = "x", kind = "opfor" });
        (await kind.ReasonAsync()).Should().Be("badKind");
        HttpResponseMessage foreign = await wren.Client.PostAsJsonAsync(P(), new { note = "x", kind = "squad", targetSquadId = otherSquad });
        foreign.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _f.DbAsync(db => db.RosterChangeRequests.CountAsync(r => r.FactionPlanId == _planId))).Should().Be(0);
    }

    [Fact]
    public async Task Staff_see_three_tabs_and_where_each_player_is_and_wants_to_go()
    {
        (Person wren, _) = await PlayerAsync("Al Diaz", "WREN", _squad11, "Bravo-6");
        (Person moose, _) = await PlayerAsync("Pat O'Neil", "MOOSE", null);
        (Person bishop, _) = await PlayerAsync("Kai Lund", "BISHOP", null);
        await PlayerAsync("Mate One", "M1", _squad12, "bravo-6");
        await PlayerAsync("Mate Two", "M2", _squad12, "Bravo-6");
        await PlayerAsync("Stranger", "S1", _squad12, "Alpha");

        Guid w = await AskAsync(wren, new { note = "Please put me with my team Bravo-6 in 1-2.", kind = "squad", targetSquadId = _squad12 });
        Guid m = await AskAsync(moose, new { note = "I can only make Saturday." });
        Guid b = await AskAsync(bishop, new { note = "Put me with Bravo-6 in 2nd Platoon.", kind = "platoon", targetPlatoonId = _platoon2 });

        (await _owner.Client.PostAsJsonAsync(P($"/{m}/approve"), new { platoonId = _platoon2, squadId = _squad21, notify = false }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _owner.Client.PostAsJsonAsync(P($"/{b}/deny"), new { commanderNote = "2nd Platoon is full." }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        JsonElement board = await _owner.Client.GetFromJsonAsync<JsonElement>(P("/board"));
        board.GetProperty("canDecide").GetBoolean().Should().BeTrue();
        Callsigns(board, "waiting").Should().Equal("WREN");
        Callsigns(board, "approved").Should().Equal("MOOSE");
        Callsigns(board, "denied").Should().Equal("BISHOP");

        JsonElement card = board.GetProperty("waiting")[0];
        card.GetProperty("player").GetProperty("now").GetString().Should().Be("1st Platoon · 1-1 Viper");
        card.GetProperty("target").GetString().Should().Be("1st Platoon · 1-2 Dagger");
        card.GetProperty("teamMatesBySquad").GetProperty(_squad12.ToString()).GetInt32().Should().Be(2, "team names match without case; the Alpha player is not counted");
        board.GetProperty("denied")[0].GetProperty("commanderNote").GetString().Should().Be("2nd Platoon is full.");
        board.GetProperty("squads").EnumerateArray().Single(s => s.GetProperty("id").GetGuid() == _squad12)
            .GetProperty("players").GetInt32().Should().Be(3);

        // notify=false recorded the decision and sent nothing; the denial was emailed.
        await _f.Email.WaitForAsync(mail => mail.To == bishop.Email && mail.Subject.Contains("denied"));
        _f.Email.Sent.Should().NotContain(mail => mail.To == moose.Email && mail.Subject.Contains("Roster change"));
    }

    /// <summary>
    /// Unit leaders see their own unit's requests and decide nothing. Each reader's list is compared
    /// whole, so an empty one cannot pass, and staff are the positive control.
    /// </summary>
    [Fact]
    public async Task Unit_leaders_see_requests_for_their_unit_only()
    {
        (Person viper, _) = await PlayerAsync("Viper lead", "VIPER", _squad11, unit: UnitRole.SquadLeader);
        (Person knox, _) = await PlayerAsync("Knox", "KNOX", _squad11, unit: UnitRole.PlatoonLeader);
        (Person mako, _) = await PlayerAsync("Mako lead", "MAKO", _squad21, unit: UnitRole.SquadLeader);
        (Person wren, _) = await PlayerAsync("Al Diaz", "WREN", _squad11);
        (Person dagger, _) = await PlayerAsync("Dagger man", "DAGGER", _squad12);
        (Person rook, _) = await PlayerAsync("Ana Diaz", "ROOK", _squad21);
        Guid w = await AskAsync(wren, new { note = "a" });
        await AskAsync(dagger, new { note = "b" });
        await AskAsync(rook, new { note = "c" });

        Callsigns(await _owner.Client.GetFromJsonAsync<JsonElement>(P("/board")), "waiting").Should().BeEquivalentTo("WREN", "DAGGER", "ROOK");

        JsonElement platoon = await knox.Client.GetFromJsonAsync<JsonElement>(P("/board"));
        Callsigns(platoon, "waiting").Should().BeEquivalentTo("WREN", "DAGGER");
        platoon.GetProperty("canDecide").GetBoolean().Should().BeFalse();

        Callsigns(await viper.Client.GetFromJsonAsync<JsonElement>(P("/board")), "waiting").Should().Equal("WREN");
        Callsigns(await mako.Client.GetFromJsonAsync<JsonElement>(P("/board")), "waiting").Should().Equal("ROOK");

        (await wren.Client.GetAsync(P("/board"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await knox.Client.PostAsJsonAsync(P($"/{w}/approve"), new { platoonId = _platoon1, squadId = _squad12 }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await (await _f.PersonAsync()).Client.GetAsync(P("/board"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
