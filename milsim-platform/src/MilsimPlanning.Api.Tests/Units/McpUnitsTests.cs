using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using System.Net.Http.Json;
using System.Text.Json;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Plans;

namespace MilsimPlanning.Api.Tests.Units;

/// <summary>
/// The MCP tools <c>get_units</c>, <c>move_player</c> and <c>set_units</c> (#1022, shipped with the
/// Units builder #1020) through /plan/mcp with an assistant's token. They call the same
/// HierarchyService the Units page calls, so these tests prove the assistant gets the same checks:
/// the list REPLACES the units, a bad name or a foreign id changes nothing, and a read token, a player
/// or a stranger is refused.
/// </summary>
public class McpUnitsTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private HttpClient _bot = null!;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
        _bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "write"));
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private Task<(JsonElement Answer, bool IsError)> ToolAsync(string tool, object args, HttpClient? c = null) =>
        McpCreatePlanTests.CallAsync(c ?? _bot, tool, args);

    private Task<int> PlatoonCountAsync() => _f.DbAsync(db => db.Platoons.CountAsync(p => p.FactionPlanId == _planId));

    [Fact]
    public async Task The_tools_are_registered_and_set_units_says_it_replaces()
    {
        (_, JsonElement list, _) = await McpTests.RpcAsync(_bot, "tools/list");
        var tools = list.GetProperty("result").GetProperty("tools").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);

        tools.Should().ContainKeys("get_units", "move_player", "set_units");
        tools["set_units"].GetProperty("description").GetString().Should().Contain("REPLACES").And.Contain("32 characters");
        tools["set_units"].GetProperty("inputSchema").GetProperty("required").EnumerateArray()
            .Select(r => r.GetString()).Should().BeEquivalentTo("planId", "platoons");
        tools["move_player"].GetProperty("description").GetString().Should().Contain("emailed");
    }

    [Fact]
    public async Task Set_units_keeps_renames_creates_and_deletes_and_frees_the_players_of_a_deleted_unit()
    {
        (Guid keepPlatoon, Guid keepSquad) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        (Guid dropPlatoon, Guid dropSquad) = await _f.AddUnitsAsync(_planId, "Doomed Platoon", "Doomed Squad");
        Guid inDropped = await _f.AddRosterRowAsync(_planId, "a@test.com", "In Doomed");
        await _owner.Client.PutAsJsonAsync($"api/plans/{_planId}/players/{inDropped}/squad", new { squadId = dropSquad });

        (JsonElement answer, bool isError) = await ToolAsync("set_units", new
        {
            planId = _planId,
            platoons = new object[]
            {
                new { id = keepPlatoon, name = "1st Platoon Renamed", squads = new object[]
                    { new { id = keepSquad, name = "1-1 Renamed" }, new { name = "1-2 New" } } },
                new { name = "3rd Platoon", isCommandElement = false },
            },
        });
        isError.Should().BeFalse(answer.ToString());

        // The answer is the side's units after the change, the same shape get_units returns.
        JsonElement platoons = answer.GetProperty("platoons");
        platoons.EnumerateArray().Select(p => p.GetProperty("name").GetString())
            .Should().Equal("1st Platoon Renamed", "3rd Platoon");
        platoons[0].GetProperty("squads").EnumerateArray().Select(s => s.GetProperty("name").GetString())
            .Should().Equal("1-1 Renamed", "1-2 New");

        (await _f.DbAsync(db => db.Platoons.AnyAsync(p => p.Id == dropPlatoon))).Should().BeFalse("a platoon left out is deleted");
        (await _f.DbAsync(db => db.Squads.AnyAsync(s => s.Id == dropSquad))).Should().BeFalse();
        // The player is not deleted: they are back in "Not assigned".
        (await _f.RowAsync(inDropped)).Should().Match<Api.Data.Entities.EventPlayer>(p => p.SquadId == null && p.PlatoonId == null);
        answer.GetProperty("unassignedPlayers").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).Should().Contain(inDropped);
    }

    /// <summary>A bad name or a foreign id anywhere refuses the whole call and leaves the units as they were.</summary>
    [Fact]
    public async Task A_bad_name_or_a_foreign_id_changes_nothing()
    {
        (Guid platoon, _) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        HttpResponseMessage other = await _owner.Client.PostAsJsonAsync("api/plans", new { eventName = "OP: OTHER", sideName = "Raven" });
        Guid planB = (await other.JsonAsync()).GetProperty("id").GetGuid();
        (Guid platoonB, Guid squadB) = await _f.AddUnitsAsync(planB, "B Platoon", "B Squad");

        string tooLong = new('x', Api.Units.UnitLimits.MaxName + 1);
        (JsonElement longName, bool longErr) = await ToolAsync("set_units", new
        {
            planId = _planId,
            platoons = new object[] { new { id = platoon, name = "Fine" }, new { name = tooLong } },
        });
        longErr.Should().BeTrue();
        longName.GetProperty("reason").GetString().Should().Be("nameTooLong");

        (JsonElement foreignPlatoon, bool pErr) = await ToolAsync("set_units", new
        {
            planId = _planId,
            platoons = new object[] { new { id = platoonB, name = "Stolen" } },
        });
        pErr.Should().BeTrue();
        foreignPlatoon.GetProperty("reason").GetString().Should().Be("notFound");

        (_, bool sErr) = await ToolAsync("set_units", new
        {
            planId = _planId,
            platoons = new object[] { new { id = platoon, name = "Fine", squads = new object[] { new { id = squadB, name = "Stolen" } } } },
        });
        sErr.Should().BeTrue();

        // Nothing moved: plan A still has its one platoon under its old name, and plan B is untouched.
        (await PlatoonCountAsync()).Should().Be(1);
        (await _f.DbAsync(db => db.Platoons.Where(p => p.Id == platoon).Select(p => p.Name).SingleAsync())).Should().Be("1st Platoon");
        (await _f.DbAsync(db => db.Platoons.Where(p => p.Id == platoonB).Select(p => p.Name).SingleAsync())).Should().Be("B Platoon");

        // Control: a name exactly at the cap, with the same plan and token, is accepted. Without this
        // the test would pass if the tool refused everything.
        (await ToolAsync("set_units", new
        {
            planId = _planId,
            platoons = new object[] { new { id = platoon, name = new string('y', Api.Units.UnitLimits.MaxName) } },
        })).IsError.Should().BeFalse();
    }

    [Fact]
    public async Task Move_player_puts_a_player_in_a_squad_a_platoon_hq_or_nowhere_and_refuses_two_targets()
    {
        (Guid platoon, Guid squad) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        Guid row = await _f.AddRosterRowAsync(_planId, "a@test.com", "Kai Lund");

        (await ToolAsync("move_player", new { planId = _planId, playerId = row, toSquadId = squad })).IsError.Should().BeFalse();
        (await _f.RowAsync(row)).SquadId.Should().Be(squad);

        (await ToolAsync("move_player", new { planId = _planId, playerId = row, toPlatoonId = platoon })).IsError.Should().BeFalse();
        Api.Data.Entities.EventPlayer hq = await _f.RowAsync(row);
        hq.PlatoonId.Should().Be(platoon);
        hq.SquadId.Should().BeNull();

        (JsonElement both, bool bothErr) = await ToolAsync("move_player", new { planId = _planId, playerId = row, toSquadId = squad, toPlatoonId = platoon });
        bothErr.Should().BeTrue();
        both.GetProperty("reason").GetString().Should().Be("oneTarget");

        (await ToolAsync("move_player", new { planId = _planId, playerId = row })).IsError.Should().BeFalse();
        Api.Data.Entities.EventPlayer none = await _f.RowAsync(row);
        none.PlatoonId.Should().BeNull();
        none.SquadId.Should().BeNull();

        // Audited as the assistant.
        (await _f.DbAsync(db => db.McpToolCalls.AnyAsync(c => c.Tool == "move_player" && c.FactionPlanId == _planId && c.Via == "AI assistant (Claude)" && c.Ok)))
            .Should().BeTrue();
    }

    [Fact]
    public async Task Get_units_returns_the_tree_and_never_an_email()
    {
        (_, Guid squad) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        Guid row = await _f.AddRosterRowAsync(_planId, "secret.address@test.com", "Kai Lund");
        await _owner.Client.PutAsJsonAsync($"api/plans/{_planId}/players/{row}/squad", new { squadId = squad });

        (JsonElement answer, bool isError) = await ToolAsync("get_units", new { planId = _planId });
        isError.Should().BeFalse(answer.ToString());
        answer.GetProperty("platoons")[0].GetProperty("squads")[0].GetProperty("players")[0].GetProperty("name").GetString().Should().Be("Kai Lund");
        answer.ToString().Should().NotContain("secret.address", "player emails never reach an assistant");
    }

    [Fact]
    public async Task A_read_token_a_player_and_a_stranger_are_refused_and_the_owner_is_not()
    {
        (Guid platoon, _) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        object keepAll = new { planId = _planId, platoons = new object[] { new { id = platoon, name = "1st Platoon" } } };

        HttpClient reader = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, scope: "read"));
        (await ToolAsync("set_units", keepAll, reader)).Answer.GetProperty("reason").GetString().Should().Be("readOnlyToken");

        (Person player, _) = await _f.NewPlayerAsync(_planId);
        HttpClient playerBot = _f.ClientWith(_f.Tracking.ApiToken(player.Id, player.Email, scope: "write"));
        (await ToolAsync("set_units", keepAll, playerBot)).Answer.GetProperty("reason").GetString().Should().Be("forbidden");

        Person stranger = await _f.PersonAsync();
        HttpClient strangerBot = _f.ClientWith(_f.Tracking.ApiToken(stranger.Id, stranger.Email, scope: "write"));
        (await ToolAsync("set_units", keepAll, strangerBot)).Answer.GetProperty("reason").GetString().Should().Be("notFound");
        (await ToolAsync("get_units", new { planId = _planId }, strangerBot)).Answer.GetProperty("reason").GetString().Should().Be("notFound");

        // Controls: the owner's write token works with the same call, and a player may READ the units.
        (await ToolAsync("set_units", keepAll)).IsError.Should().BeFalse();
        (await ToolAsync("get_units", new { planId = _planId }, playerBot)).IsError.Should().BeFalse();
    }
}
