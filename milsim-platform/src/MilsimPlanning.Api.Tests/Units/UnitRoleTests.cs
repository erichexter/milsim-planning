using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Send;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Plans;

namespace MilsimPlanning.Api.Tests.Units;

/// <summary>
/// M1b review B2 (#1247): nobody could ever become a squad leader or a platoon leader. The old tests
/// handed themselves the leader through <c>NewPlayerAsync(..., UnitRole.SquadLeader)</c>, the one thing the
/// product never did. EVERY leader in this file is made through the API or the assistant's tools, then
/// checked in the places a leader matters: the overview, the briefing audience and the roles in the send.
/// A plain player is the control in each check, so "nobody gets it" cannot pass.
/// </summary>
public class UnitRoleTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private HttpClient _bot = null!;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true);
        _bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "write"));
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private string P(string path) => $"api/plans/{_planId}/{path}";

    private Task<HttpResponseMessage> SetRoleAsync(HttpClient c, Guid row, string? role) =>
        c.PatchAsJsonAsync(P($"players/{row}/unit-role"), new { unitRole = role });

    private async Task PutInSquadAsync(Guid row, Guid squad) =>
        (await _owner.Client.PutAsJsonAsync(P($"players/{row}/squad"), new { squadId = squad })).StatusCode.Should().Be(HttpStatusCode.NoContent);

    private async Task<HttpStatusCode> OverviewAsync(Person p) => (await p.Client.GetAsync(P("overview"))).StatusCode;

    private async Task<List<string>> BriefingTitlesAsync(Person p) =>
        (await p.Client.GetFromJsonAsync<JsonElement>(P("info-sections")))
            .EnumerateArray().Select(s => s.GetProperty("title").GetString()!).ToList();

    private async Task<string> SendRoleAsync(string callsign)
    {
        var (rows, _) = await _f.DbAsync(async db => await SendRosterRows.BuildAsync(db, _planId, _owner.Email, CancellationToken.None));
        return rows.Single(r => r.Callsign == callsign).Role;
    }

    /// <summary>
    /// The finding, end to end. Made through the API only: the player has no leader rights, then one PATCH
    /// later the overview opens, the leaders-only briefing section shows and the send says SquadLeader.
    /// </summary>
    [Fact]
    public async Task A_squad_leader_made_through_the_API_gets_a_leaders_rights()
    {
        (_, Guid squad) = await _f.AddUnitsAsync(_planId);
        (Person knox, Guid knoxRow) = await _f.NewPlayerAsync(_planId, "Marcus Lee", "KNOX");
        (Person kai, Guid kaiRow) = await _f.NewPlayerAsync(_planId, "Kai Lund", "KAI");
        await PutInSquadAsync(knoxRow, squad);
        await PutInSquadAsync(kaiRow, squad);

        Guid annex = (await (await _owner.Client.PostAsJsonAsync(P("info-sections"), new { title = "Leaders annex", bodyMarkdown = "x", audience = "leaders" })).JsonAsync()).GetProperty("id").GetGuid();
        (await _owner.Client.PostAsync(P($"info-sections/{annex}/publish"), null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Before: both are plain players.
        (await OverviewAsync(knox)).Should().Be(HttpStatusCode.Forbidden);
        (await BriefingTitlesAsync(knox)).Should().NotContain("Leaders annex");
        (await SendRoleAsync("KNOX")).Should().Be("Soldier");

        (await SetRoleAsync(_owner.Client, knoxRow, "squadLeader")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // After: KNOX has leader rights in all three places. KAI, the control, has none of them.
        (await OverviewAsync(knox)).Should().Be(HttpStatusCode.OK);
        (await BriefingTitlesAsync(knox)).Should().Contain("Leaders annex");
        (await SendRoleAsync("KNOX")).Should().Be("SquadLeader");
        (await OverviewAsync(kai)).Should().Be(HttpStatusCode.Forbidden);
        (await BriefingTitlesAsync(kai)).Should().NotContain("Leaders annex");
        (await SendRoleAsync("KAI")).Should().Be("Soldier");

        // The units answer carries the role, so the Units page can show the badge from the real value.
        JsonElement units = await _owner.Client.GetFromJsonAsync<JsonElement>(P("units"));
        units.GetProperty("platoons")[0].GetProperty("squads")[0].GetProperty("players").EnumerateArray()
            .Single(p => p.GetProperty("id").GetGuid() == knoxRow).GetProperty("unitRole").GetString().Should().Be("SquadLeader");

        // And back: a plain player again.
        (await SetRoleAsync(_owner.Client, knoxRow, "player")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await OverviewAsync(knox)).Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_platoon_leader_made_through_the_API_is_sent_as_PlatoonLeader()
    {
        (Guid platoon, Guid squad) = await _f.AddUnitsAsync(_planId);
        (Person knox, Guid knoxRow) = await _f.NewPlayerAsync(_planId, "Marcus Lee", "KNOX");
        (_, Guid kaiRow) = await _f.NewPlayerAsync(_planId, "Kai Lund", "KAI");
        await PutInSquadAsync(knoxRow, squad);
        await PutInSquadAsync(kaiRow, squad);

        (await SetRoleAsync(_owner.Client, knoxRow, "platoonLeader")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await _f.RowAsync(knoxRow)).UnitRole.Should().Be(UnitRole.PlatoonLeader);
        (await _f.RowAsync(knoxRow)).PlatoonId.Should().Be(platoon);
        (await OverviewAsync(knox)).Should().Be(HttpStatusCode.OK);
        (await SendRoleAsync("KNOX")).Should().Be("PlatoonLeader");
        (await SendRoleAsync("KAI")).Should().Be("Soldier");
    }

    [Fact]
    public async Task A_leader_needs_a_unit_to_lead_and_a_unit_has_one_leader()
    {
        (_, Guid squad) = await _f.AddUnitsAsync(_planId);
        (_, Guid unassigned) = await _f.NewPlayerAsync(_planId, "Una Signed", "UNA");
        (_, Guid aRow) = await _f.NewPlayerAsync(_planId, "Ann Ash", "ASH");
        (_, Guid bRow) = await _f.NewPlayerAsync(_planId, "Ben Birch", "BIRCH");
        await PutInSquadAsync(aRow, squad);
        await PutInSquadAsync(bRow, squad);

        // Not in a squad: refused with a reason, and nothing changed.
        HttpResponseMessage refused = await SetRoleAsync(_owner.Client, unassigned, "squadLeader");
        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await refused.ReasonAsync()).Should().Be("leaderNeedsUnit");
        (await SetRoleAsync(_owner.Client, unassigned, "platoonLeader")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _f.RowAsync(unassigned)).UnitRole.Should().Be(UnitRole.Player);

        // Control: the same call for a player who IS in a squad works. Then naming B replaces A.
        (await SetRoleAsync(_owner.Client, aRow, "squadLeader")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SetRoleAsync(_owner.Client, bRow, "squadLeader")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _f.RowAsync(aRow)).UnitRole.Should().Be(UnitRole.Player, "the squad has one leader");
        (await _f.RowAsync(bRow)).UnitRole.Should().Be(UnitRole.SquadLeader);
    }

    [Theory]
    [InlineData("general")]
    [InlineData("7")]
    [InlineData("")]
    [InlineData(null)]
    public async Task A_made_up_unit_role_is_refused(string? role)
    {
        (_, Guid squad) = await _f.AddUnitsAsync(_planId);
        (_, Guid row) = await _f.NewPlayerAsync(_planId, "Kai Lund", "KAI");
        await PutInSquadAsync(row, squad);

        HttpResponseMessage res = await SetRoleAsync(_owner.Client, row, role);
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReasonAsync()).Should().Be("badUnitRole");
        (await _f.RowAsync(row)).UnitRole.Should().Be(UnitRole.Player);
    }

    /// <summary>A leader dragged out of the unit they lead stops leading it, so rights never follow a stale placement.</summary>
    [Fact]
    public async Task Moving_a_leader_out_of_their_unit_makes_them_a_player()
    {
        (Guid platoon, Guid squadA) = await _f.AddUnitsAsync(_planId);
        Guid squadB = (await (await _owner.Client.PostAsJsonAsync(P($"platoons/{platoon}/squads"), new { name = "1-2 Dagger" })).JsonAsync()).GetProperty("id").GetGuid();
        (Person knox, Guid row) = await _f.NewPlayerAsync(_planId, "Marcus Lee", "KNOX");
        await PutInSquadAsync(row, squadA);
        await SetRoleAsync(_owner.Client, row, "squadLeader");
        (await OverviewAsync(knox)).Should().Be(HttpStatusCode.OK, "control: he leads before the move");

        await PutInSquadAsync(row, squadB);
        (await _f.RowAsync(row)).UnitRole.Should().Be(UnitRole.Player);
        (await OverviewAsync(knox)).Should().Be(HttpStatusCode.Forbidden);

        // A platoon leader moved to the platoon HQ of the SAME platoon keeps the role; unassigned loses it.
        await SetRoleAsync(_owner.Client, row, "platoonLeader");
        (await _owner.Client.PutAsJsonAsync(P($"players/{row}/platoon"), new { platoonId = platoon })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _f.RowAsync(row)).UnitRole.Should().Be(UnitRole.PlatoonLeader);
        (await _owner.Client.PutAsJsonAsync(P($"players/{row}/squad"), new { squadId = (Guid?)null })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _f.RowAsync(row)).UnitRole.Should().Be(UnitRole.Player);
    }

    /// <summary>Only staff may make a leader. A squad leader must not be able to promote themselves.</summary>
    [Fact]
    public async Task Only_staff_can_set_a_unit_role()
    {
        (_, Guid squad) = await _f.AddUnitsAsync(_planId);
        (Person knox, Guid knoxRow) = await _f.NewPlayerAsync(_planId, "Marcus Lee", "KNOX");
        (Person kai, Guid kaiRow) = await _f.NewPlayerAsync(_planId, "Kai Lund", "KAI");
        await PutInSquadAsync(knoxRow, squad);
        await PutInSquadAsync(kaiRow, squad);
        await SetRoleAsync(_owner.Client, knoxRow, "squadLeader");
        Person stranger = await _f.PersonAsync();

        (await SetRoleAsync(kai.Client, kaiRow, "squadLeader")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SetRoleAsync(knox.Client, knoxRow, "platoonLeader")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SetRoleAsync(knox.Client, kaiRow, "squadLeader")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SetRoleAsync(stranger.Client, kaiRow, "squadLeader")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _f.RowAsync(kaiRow)).UnitRole.Should().Be(UnitRole.Player);
        (await _f.RowAsync(knoxRow)).UnitRole.Should().Be(UnitRole.SquadLeader);

        // Controls: a co-leader can, and an id from another plan is "not found" even for the owner.
        Person atlas = await _f.NewCoLeaderAsync(_planId);
        (await SetRoleAsync(atlas.Client, kaiRow, "squadLeader")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (_, Guid otherPlan) = await _f.NewPlanAsync();
        (await _owner.Client.PatchAsJsonAsync($"api/plans/{otherPlan}/players/{kaiRow}/unit-role", new { unitRole = "player" }))
            .StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
        (await _f.RowAsync(kaiRow)).UnitRole.Should().Be(UnitRole.SquadLeader);
    }

    // ── the assistant's tools ────────────────────────────────────────────────────────────────────

    private Task<(JsonElement Answer, bool IsError)> ToolAsync(string tool, object args, HttpClient? c = null) =>
        McpCreatePlanTests.CallAsync(c ?? _bot, tool, args);

    [Fact]
    public async Task Set_units_can_name_a_squad_leader_and_a_platoon_leader()
    {
        (Guid platoon, Guid squad) = await _f.AddUnitsAsync(_planId);
        (Person knox, Guid knoxRow) = await _f.NewPlayerAsync(_planId, "Marcus Lee", "KNOX");
        (Person dana, Guid danaRow) = await _f.NewPlayerAsync(_planId, "Dana Ruiz", "VIPER");
        await PutInSquadAsync(knoxRow, squad);
        await PutInSquadAsync(danaRow, squad);

        (JsonElement answer, bool isError) = await ToolAsync("set_units", new
        {
            planId = _planId,
            platoons = new object[]
            {
                new { id = platoon, name = "1st Platoon", leaderPlayerId = knoxRow, squads = new object[]
                    { new { id = squad, name = "1-1 Viper", leaderPlayerId = danaRow } } },
            },
        });
        isError.Should().BeFalse(answer.ToString());

        (await _f.RowAsync(knoxRow)).UnitRole.Should().Be(UnitRole.PlatoonLeader);
        (await _f.RowAsync(danaRow)).UnitRole.Should().Be(UnitRole.SquadLeader);
        (await OverviewAsync(knox)).Should().Be(HttpStatusCode.OK);
        (await OverviewAsync(dana)).Should().Be(HttpStatusCode.OK);
        (await SendRoleAsync("KNOX")).Should().Be("PlatoonLeader");
        (await SendRoleAsync("VIPER")).Should().Be("SquadLeader");
    }

    [Fact]
    public async Task Set_units_refuses_a_leader_who_is_not_in_the_unit_and_changes_nothing()
    {
        (Guid platoon, Guid squad) = await _f.AddUnitsAsync(_planId);
        (_, Guid inRow) = await _f.NewPlayerAsync(_planId, "Dana Ruiz", "VIPER");
        (_, Guid outRow) = await _f.NewPlayerAsync(_planId, "Kai Lund", "KAI");
        await PutInSquadAsync(inRow, squad);

        (JsonElement answer, bool isError) = await ToolAsync("set_units", new
        {
            planId = _planId,
            platoons = new object[]
            {
                new { id = platoon, name = "Renamed", squads = new object[] { new { id = squad, name = "1-1 Viper", leaderPlayerId = outRow } } },
            },
        });
        isError.Should().BeTrue(answer.ToString());
        answer.ToString().Should().Contain("leaderNotInUnit");
        (await _f.DbAsync(db => Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(db.Platoons, p => p.Name == "Renamed")))
            .Should().BeFalse("the whole call is refused");
        (await _f.RowAsync(outRow)).UnitRole.Should().Be(UnitRole.Player);

        // Control: the same call naming a player who IS in the squad goes through.
        (_, bool ok) = await ToolAsync("set_units", new
        {
            planId = _planId,
            platoons = new object[]
            {
                new { id = platoon, name = "Renamed", squads = new object[] { new { id = squad, name = "1-1 Viper", leaderPlayerId = inRow } } },
            },
        });
        ok.Should().BeFalse();
        (await _f.RowAsync(inRow)).UnitRole.Should().Be(UnitRole.SquadLeader);
    }

    [Fact]
    public async Task Move_player_can_move_and_name_a_leader_in_one_call()
    {
        (_, Guid squad) = await _f.AddUnitsAsync(_planId);
        (_, Guid row) = await _f.NewPlayerAsync(_planId, "Marcus Lee", "KNOX");

        (JsonElement answer, bool isError) = await ToolAsync("move_player", new { planId = _planId, playerId = row, toSquadId = squad, unitRole = "squadLeader" });
        isError.Should().BeFalse(answer.ToString());
        (await _f.RowAsync(row)).Should().Match<EventPlayer>(p => p.SquadId == squad && p.UnitRole == UnitRole.SquadLeader);

        // A read-only token cannot do it, and the player stays as they were.
        HttpClient reader = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Reader", scope: "read"));
        (_, bool refused) = await ToolAsync("move_player", new { planId = _planId, playerId = row, toSquadId = squad, unitRole = "player" }, reader);
        refused.Should().BeTrue();
        (await _f.RowAsync(row)).UnitRole.Should().Be(UnitRole.SquadLeader);
    }
}
