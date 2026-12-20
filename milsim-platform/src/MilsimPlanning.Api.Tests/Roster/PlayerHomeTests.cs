using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Roster;

/// <summary>
/// The player home (P05, P06, #1037): a player sees their own side and assignment and nothing more,
/// and giving up a place frees it for the waitlist.
/// </summary>
public class PlayerHomeTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private Guid _squad11, _squad21;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
        (_, _squad11) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        (_, _squad21) = await _f.AddUnitsAsync(_planId, "2nd Platoon", "2-1 Mako");
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private async Task<(Person Who, Guid Row)> PlayerAsync(string name, string callsign, Guid? squad, UnitRole unit = UnitRole.Player)
    {
        (Person who, Guid row) = await _f.NewPlayerAsync(_planId, name, callsign, unit);
        Guid? platoon = squad is null ? null : await _f.DbAsync(db => db.Squads.Where(s => s.Id == squad).Select(s => (Guid?)s.PlatoonId).SingleAsync());
        await _f.DbAsync(db => db.EventPlayers.Where(p => p.Id == row).ExecuteUpdateAsync(x => x.SetProperty(p => p.SquadId, squad).SetProperty(p => p.PlatoonId, platoon)));
        return (who, row);
    }

    [Fact]
    public async Task A_player_sees_their_own_assignment_squad_nets_and_news_and_nothing_else()
    {
        (Person viper, _) = await PlayerAsync("Dana Ruiz", "VIPER", _squad11, UnitRole.SquadLeader);
        (Person wren, Guid wrenRow) = await PlayerAsync("Al Diaz", "WREN", _squad11);
        await PlayerAsync("Rae Lin", "ROOK", _squad21);
        (await wren.Client.PostAsJsonAsync($"api/plans/{_planId}/change-requests", new { note = "1-2 please" })).EnsureSuccessStatusCode();

        Guid platoon1 = await _f.DbAsync(db => db.Squads.Where(s => s.Id == _squad11).Select(s => s.PlatoonId).SingleAsync());
        Guid platoon2 = await _f.DbAsync(db => db.Squads.Where(s => s.Id == _squad21).Select(s => s.PlatoonId).SingleAsync());
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/radio/nets", new { name = "Hammer", platoonId = platoon1, primaryChannel = "FRS1" })).EnsureSuccessStatusCode();
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/radio/nets", new { name = "Anvil", platoonId = platoon2, primaryChannel = "FRS3" })).EnsureSuccessStatusCode();
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/announcements", new { subject = "Gate moves", body = "06:30" })).EnsureSuccessStatusCode();
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/announcements", new { subject = "Leaders call", body = "20:00", audience = "coLeaders" })).EnsureSuccessStatusCode();

        HttpResponseMessage res = await wren.Client.GetAsync($"api/plans/{_planId}/my-home");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        string raw = await res.Content.ReadAsStringAsync();
        JsonElement home = JsonDocument.Parse(raw).RootElement;

        home.GetProperty("callsign").GetString().Should().Be("WREN");
        home.GetProperty("squadName").GetString().Should().Be("1-1 Viper");
        home.GetProperty("platoonName").GetString().Should().Be("1st Platoon");
        home.GetProperty("changeRequestPending").GetBoolean().Should().BeTrue();
        home.GetProperty("squad").EnumerateArray().Select(m => m.GetProperty("callsign").GetString()).Should().BeEquivalentTo("VIPER", "WREN");
        home.GetProperty("squad").EnumerateArray().Single(m => m.GetProperty("callsign").GetString() == "WREN").GetProperty("askedToMove").GetBoolean().Should().BeTrue();
        home.GetProperty("nets").EnumerateArray().Select(n => n.GetProperty("name").GetString()).Should().Equal("Hammer");
        home.GetProperty("announcements").EnumerateArray().Select(a => a.GetProperty("subject").GetString()).Should().Equal("Gate moves");

        // Nobody's address, not even their own squad's; no other squad's people.
        raw.Should().NotContain("@").And.NotContain("ROOK").And.NotContain("Anvil").And.NotContain("Leaders call");

        // Another side's home is not theirs to open.
        (_, Guid otherPlan) = await _f.NewPlanAsync();
        (await wren.Client.GetAsync($"api/plans/{otherPlan}/my-home")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        _ = viper;
        _ = wrenRow;
    }

    /// <summary>
    /// A teammate's request to move is not shown to a plain player; their own is (the control), and
    /// the squad leader sees the teammate's, as P06 draws it (Wolf, review of #1165).
    /// </summary>
    [Fact]
    public async Task Only_the_player_and_their_squad_leader_see_who_asked_to_move()
    {
        (Person viper, _) = await PlayerAsync("Dana Ruiz", "VIPER", _squad11, UnitRole.SquadLeader);
        (Person wren, _) = await PlayerAsync("Al Diaz", "WREN", _squad11);
        (Person shade, _) = await PlayerAsync("Ed Cole", "SHADE", _squad11);
        (await wren.Client.PostAsJsonAsync($"api/plans/{_planId}/change-requests", new { note = "1-2 please" })).EnsureSuccessStatusCode();

        async Task<Dictionary<string, bool>> FlagsSeenBy(Person who)
        {
            JsonElement home = await who.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/my-home");
            return home.GetProperty("squad").EnumerateArray()
                .ToDictionary(m => m.GetProperty("callsign").GetString()!, m => m.GetProperty("askedToMove").GetBoolean());
        }

        (await FlagsSeenBy(shade)).Should().BeEquivalentTo(new Dictionary<string, bool> { ["VIPER"] = false, ["WREN"] = false, ["SHADE"] = false },
            "a teammate's request is not another player's to read");
        (await FlagsSeenBy(wren))["WREN"].Should().BeTrue("the player sees their own request");
        (await FlagsSeenBy(viper))["WREN"].Should().BeTrue("the squad leader sees it, as P06 draws it");
    }

    [Fact]
    public async Task Giving_up_a_place_frees_it_and_offers_it_to_the_waitlist()
    {
        (Person wren, Guid wrenRow) = await PlayerAsync("Al Diaz", "WREN", _squad11);
        await PlayerAsync("Ed Cole", "SHADE", _squad11);
        (await wren.Client.PostAsJsonAsync($"api/plans/{_planId}/change-requests", new { note = "x" })).EnsureSuccessStatusCode();

        // A full side of two with somebody waiting, and the link open.
        Guid waiting = await _f.AddRosterRowAsync(_planId, "waiting@example.com", "Wait Er");
        await _f.DbAsync(async db =>
        {
            FactionPlan plan = await db.FactionPlans.SingleAsync(p => p.Id == _planId);
            plan.Cap = 2;
            plan.WaitlistWhenFull = true;
            plan.JoinSlug = "raven-" + Guid.NewGuid().ToString("N")[..8];
            EventPlayer w = await db.EventPlayers.SingleAsync(p => p.Id == waiting);
            w.Status = RosterStatus.Waitlisted;
            w.JoinedByLinkAt = DateTimeOffset.UtcNow;
            return await db.SaveChangesAsync();
        });

        (await wren.Client.PostAsync($"api/plans/{_planId}/give-up-place", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        EventPlayer mine = await _f.RowAsync(wrenRow);
        mine.Status.Should().Be(RosterStatus.Lapsed);
        mine.SquadId.Should().BeNull();
        (await _f.RowAsync(waiting)).Status.Should().Be(RosterStatus.Offered, "the freed place goes to the person who waited");
        (await _f.DbAsync(db => db.RosterChangeRequests.CountAsync(r => r.EventPlayerId == wrenRow))).Should().Be(0);
        (await _f.DbAsync(db => db.PlanActivities.AnyAsync(a => a.FactionPlanId == _planId && a.Action == "roster.gaveUpPlace"))).Should().BeTrue();

        // Their place is gone, so the plan is closed to them now.
        (await wren.Client.GetAsync($"api/plans/{_planId}/my-home")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private async Task<string> OpenSlugAsync(int cap)
    {
        string slug = "raven-" + Guid.NewGuid().ToString("N")[..8];
        await _f.DbAsync(async db =>
        {
            FactionPlan plan = await db.FactionPlans.SingleAsync(p => p.Id == _planId);
            plan.Cap = cap;
            plan.WaitlistWhenFull = true;
            plan.JoinSlug = slug;
            return await db.SaveChangesAsync();
        });
        return slug;
    }

    [Fact]
    public async Task A_person_who_gave_up_a_place_cannot_take_it_back_past_the_cap()
    {
        // M4 of the M1b review (#1250): "give up my place" must not be undone by the same person.
        (Person wren, Guid wrenRow) = await PlayerAsync("Al Diaz", "WREN", _squad11);
        await PlayerAsync("Ed Cole", "SHADE", _squad11);
        Guid waiting = await _f.AddRosterRowAsync(_planId, "waiting@example.com", "Wait Er");
        string slug = await OpenSlugAsync(cap: 2);
        await _f.DbAsync(async db =>
        {
            EventPlayer w = await db.EventPlayers.SingleAsync(p => p.Id == waiting);
            w.Status = RosterStatus.Waitlisted;
            w.JoinedByLinkAt = DateTimeOffset.UtcNow;
            return await db.SaveChangesAsync();
        });
        (await wren.Client.PostAsync($"api/plans/{_planId}/give-up-place", null)).EnsureSuccessStatusCode();
        (await _f.RowAsync(waiting)).Status.Should().Be(RosterStatus.Offered);

        await _f.ConfirmEmailAsync(wren.Client, wren.Email);
        (await wren.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "Al Diaz" })).EnsureSuccessStatusCode();

        EventPlayer after = await _f.RowAsync(wrenRow);
        after.Status.Should().Be(RosterStatus.Waitlisted, "the place is held for the person it was offered to");
        after.HoldsAPlace.Should().BeFalse();
        (await _f.RowAsync(waiting)).Status.Should().Be(RosterStatus.Offered, "the rejoin does not take the offered place");
        (await wren.Client.GetAsync($"api/plans/{_planId}/my-home")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_person_who_gave_up_a_place_may_join_again_when_a_place_is_free()
    {
        // Control for the test above: with room under the cap the same rejoin works, so that test
        // fails because of the cap and not because rejoining is blocked outright.
        (Person wren, Guid wrenRow) = await PlayerAsync("Al Diaz", "WREN", _squad11);
        string slug = await OpenSlugAsync(cap: 2);
        (await wren.Client.PostAsync($"api/plans/{_planId}/give-up-place", null)).EnsureSuccessStatusCode();

        await _f.ConfirmEmailAsync(wren.Client, wren.Email);
        (await wren.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "Al Diaz" })).EnsureSuccessStatusCode();

        (await _f.RowAsync(wrenRow)).Status.Should().Be(RosterStatus.OnTheSide);
    }

    [Fact]
    public async Task An_assistant_cannot_give_up_somebodys_place()
    {
        (Person wren, Guid row) = await PlayerAsync("Al Diaz", "WREN", _squad11);
        HttpClient bot = _f.ClientWith(_f.Tracking.ApiToken(wren.Id, wren.Email, scope: "write"));
        HttpResponseMessage res = await bot.PostAsync($"api/plans/{_planId}/give-up-place", null);
        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await res.ReasonAsync()).Should().Be("interactiveOnly");
        (await _f.RowAsync(row)).Status.Should().Be(RosterStatus.OnTheSide);
    }
}
