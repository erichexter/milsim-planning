using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Plans;

/// <summary>
/// The faction overview (E01/E02, #1009): the four counts, the readiness rows for the features that
/// exist, and who may read it. The fixture clock is fixed at 2026-12-05 18:00Z, so a Dec 12 start is
/// exactly 7 days out, the number the board draws.
/// </summary>
public class OverviewTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public async Task InitializeAsync() => _f = new PlanningApiFactory(pg.ConnectionString);

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private async Task<(Person Owner, Guid PlanId)> SeededPlanAsync()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        // Give it the event facts the overview reads for the stat cards and the facts banner.
        (await owner.Client.PutAsJsonAsync($"api/plans/{planId}", new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven", shortName = "Raven",
            startsOn = "2026-12-12", endsOn = "2026-12-13", timeZone = "America/Chicago",
            fieldName = "Kestrel Ranch", cap = 200,
        })).EnsureSuccessStatusCode();
        return (owner, planId);
    }

    [Fact]
    public async Task The_counts_match_the_roster()
    {
        (Person owner, Guid planId) = await SeededPlanAsync();
        (_, Guid squadId) = await _f.AddUnitsAsync(planId);

        await _f.DbAsync(async db =>
        {
            EventPlayer Row(string name, RosterStatus status, Guid? squad) => new()
            {
                FactionPlanId = planId, Name = name, Email = $"{name}@example.com".ToLowerInvariant(),
                Status = status, SquadId = squad,
            };
            db.EventPlayers.AddRange(
                // Three in a squad, two holding a place with no squad, one Offered (holds a place).
                Row("a", RosterStatus.OnTheSide, squadId),
                Row("b", RosterStatus.OnTheSide, squadId),
                Row("c", RosterStatus.OnTheSide, squadId),
                Row("d", RosterStatus.OnTheSide, null),
                Row("e", RosterStatus.OnTheSide, null),
                Row("f", RosterStatus.Offered, null),
                // The control: neither of these holds a place, so neither counts (BUILD-PLAN cap rule).
                Row("g", RosterStatus.WaitingForApproval, null),
                Row("h", RosterStatus.Waitlisted, squadId));
            return await db.SaveChangesAsync();
        });

        // One pending change request, and one already resolved that must not be counted.
        await _f.DbAsync(async db =>
        {
            Guid rowId = (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                .FirstAsync(db.EventPlayers, p => p.FactionPlanId == planId)).Id;
            db.RosterChangeRequests.AddRange(
                new RosterChangeRequest { FactionPlanId = planId, EventPlayerId = rowId, Note = "move me", Status = RosterChangeStatus.Pending, CreatedAt = DateTime.UtcNow },
                new RosterChangeRequest { FactionPlanId = planId, EventPlayerId = rowId, Note = "done", Status = RosterChangeStatus.Approved, CreatedAt = DateTime.UtcNow });
            return await db.SaveChangesAsync();
        });

        JsonElement counts = (await owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{planId}/overview"))
            .GetProperty("counts");

        counts.GetProperty("signedUp").GetInt32().Should().Be(6, "OnTheSide and Offered hold a place; waiting and waitlisted do not");
        counts.GetProperty("inASquad").GetInt32().Should().Be(3);
        counts.GetProperty("notAssigned").GetInt32().Should().Be(3);
        counts.GetProperty("cap").GetInt32().Should().Be(200);
        counts.GetProperty("changeRequestsWaiting").GetInt32().Should().Be(1, "only the pending request waits for a leader");
        counts.GetProperty("daysToEvent").GetInt32().Should().Be(7, "the clock is 2026-12-05 and the start is 2026-12-12");
    }

    [Fact]
    public async Task Days_to_event_is_null_when_no_start_date_is_set()
    {
        // The control for daysToEvent: a plan with no date must leave the card out, not show a guess.
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        JsonElement counts = (await owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{planId}/overview"))
            .GetProperty("counts");
        counts.GetProperty("daysToEvent").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Readiness_hides_rows_for_features_not_built_yet()
    {
        // #1009 acceptance: later features (Units, Briefing, Map, Radio) have no readiness row until
        // the issue that builds each adds one. M1a ships only these three.
        (Person owner, Guid planId) = await SeededPlanAsync();
        JsonElement view = await owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{planId}/overview");

        string[] keys = view.GetProperty("readiness").EnumerateArray()
            .Select(r => r.GetProperty("key").GetString()!).ToArray();

        keys.Should().BeEquivalentTo(["facts", "recruiting", "roster"]);
        keys.Should().NotContain("units").And.NotContain("briefing").And.NotContain("map").And.NotContain("radio");
        view.GetProperty("sendAvailable").GetBoolean().Should().BeFalse("Send to Tracking is a later milestone");
    }

    [Fact]
    public async Task A_stranger_cannot_see_the_overview()
    {
        (_, Guid planId) = await SeededPlanAsync();
        Person stranger = await _f.PersonAsync();
        HttpResponseMessage res = await stranger.Client.GetAsync($"api/plans/{planId}/overview");
        res.StatusCode.Should().Be(HttpStatusCode.NotFound, "no access is answered as not found, so ids cannot be probed");
    }

    [Fact]
    public async Task A_plain_player_cannot_see_the_overview()
    {
        /* The overview carries the staff's recent activity, the change requests waiting and a
         * staffer's address when they have no display name. That is for unit leaders and up, not
         * for every player on the side. The squad leader below is the control: without it, "refuse
         * everybody" would pass this test. */
        (_, Guid planId) = await SeededPlanAsync();
        (Person player, _) = await _f.NewPlayerAsync(planId, name: "Sam Patel", callsign: "SPARROW");
        (await player.Client.GetAsync($"api/plans/{planId}/overview"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "a plain player does not read the staff's overview");

        (Person leader, _) = await _f.NewPlayerAsync(planId, name: "Lee Moss", callsign: "HAWK", unit: UnitRole.SquadLeader);
        (await leader.Client.GetAsync($"api/plans/{planId}/overview"))
            .StatusCode.Should().Be(HttpStatusCode.OK, "a unit leader does");
    }

    [Fact]
    public async Task A_plain_player_loads_the_shell_view_without_the_staffs_data()
    {
        /* #1245: the workspace shell loaded the staff overview, so a plain player saw "The plan could not
         * be loaded" on every player page. The shell now asks for this view. It must open for a player
         * and must carry none of the staff's data. The owner's email is the control for the leak check:
         * if the view returned the staff list, the address would show up in the body. */
        (Person owner, Guid planId) = await SeededPlanAsync();
        (Person player, _) = await _f.NewPlayerAsync(planId, name: "Sam Patel", callsign: "SPARROW");

        HttpResponseMessage res = await player.Client.GetAsync($"api/plans/{planId}/overview/player");
        res.StatusCode.Should().Be(HttpStatusCode.OK, "a plain player must be able to load the shell");
        string body = await res.Content.ReadAsStringAsync();
        using JsonDocument doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;
        root.GetProperty("myRole").GetString().Should().Be("player");
        root.GetProperty("myCallsign").GetString().Should().Be("SPARROW");
        root.GetProperty("facts").GetProperty("sideName").GetString().Should().Be("Task Force Raven");
        root.GetProperty("facts").GetProperty("joinSlug").ValueKind.Should().Be(JsonValueKind.Null, "a player has no use for the join link");
        root.GetProperty("activity").GetArrayLength().Should().Be(0);
        root.GetProperty("readiness").GetArrayLength().Should().Be(0);
        root.GetProperty("counts").GetProperty("changeRequestsWaiting").GetInt32().Should().Be(0);
        body.Should().NotContain("accountId", "an account id is not for a plain player (M4, #1236)");
        body.Should().NotContain(owner.Email, "R01 keeps addresses to co-leaders and unit leaders");

        // The owner reads the same route (the shell is for everyone on the side), and a stranger does not.
        (await owner.Client.GetAsync($"api/plans/{planId}/overview/player")).StatusCode.Should().Be(HttpStatusCode.OK);
        Person stranger = await _f.PersonAsync();
        (await stranger.Client.GetAsync($"api/plans/{planId}/overview/player")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_unit_leader_views_the_overview_but_cannot_edit_the_facts()
    {
        // The basis for E03: a squad leader may view the side, so the overview loads; editing the event
        // facts is CoLeader and above, so it is refused. The page turns that refusal into the E03 card.
        (Person owner, Guid planId) = await SeededPlanAsync();
        (Person leader, _) = await _f.NewPlayerAsync(planId, name: "Dana Ruiz", callsign: "VIPER", unit: UnitRole.SquadLeader);

        (await leader.Client.GetAsync($"api/plans/{planId}/overview"))
            .StatusCode.Should().Be(HttpStatusCode.OK, "a unit leader can view the side");

        HttpResponseMessage edit = await leader.Client.PutAsJsonAsync($"api/plans/{planId}",
            new { eventName = "Changed", sideName = "Task Force Raven" });
        edit.StatusCode.Should().Be(HttpStatusCode.Forbidden, "roster and facts editing is for the leader and co-leaders");

        // The control: the owner CAN edit, so "403 for everyone" cannot pass as access control.
        (await owner.Client.PutAsJsonAsync($"api/plans/{planId}",
            new { eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_leaders_panel_lists_the_owner_and_co_leaders()
    {
        (Person owner, Guid planId) = await SeededPlanAsync();
        await _f.NewCoLeaderAsync(planId);

        JsonElement view = await owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{planId}/overview");
        view.GetProperty("leaderTotal").GetInt32().Should().Be(2);
        var roles = view.GetProperty("leaders").EnumerateArray().Select(l => l.GetProperty("roleLabel").GetString()).ToArray();
        roles.Should().Contain("Faction leader").And.Contain("Co-leader");
        view.GetProperty("myRole").GetString().Should().Be("owner");
    }

    [Fact]
    public async Task Recent_activity_reads_as_sentences_not_machine_codes()
    {
        // The log stores "plan.created"; the panel must show a sentence a leader reads.
        (Person owner, Guid planId) = await SeededPlanAsync();
        JsonElement view = await owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{planId}/overview");
        JsonElement activity = view.GetProperty("activity");
        activity.GetArrayLength().Should().BeGreaterThan(0, "creating and editing the plan both log a line");
        foreach (JsonElement row in activity.EnumerateArray())
            /* A RAW CODE, not any full stop: a rendered line can quote a detail that ends a sentence
             * ("The event moved."), and that is fine. What must never show is area.action. */
            row.GetProperty("text").GetString().Should().NotMatchRegex(@"\b[a-z]+\.[a-z][A-Za-z]+\b",
                "a machine code like plan.created must be rendered");
    }

    [Fact]
    public async Task The_activity_text_carries_no_invitee_address()
    {
        /* M5 (#1226): a squad leader reads this feed, and it printed the address of everybody
         * invited to co-lead. The log keeps the address for staff; the sentence never prints it. */
        (Person owner, Guid planId) = await SeededPlanAsync();
        (Person sl, _) = await _f.NewPlayerAsync(planId, name: "Squad leader", unit: UnitRole.SquadLeader);
        await _f.DbAsync(async db =>
        {
            foreach (string action in new[] { "staff.invite", "staff.inviteRevoked", "staff.inviteAccepted", "staff.inviteDeclined" })
                db.PlanActivities.Add(new PlanActivity
                {
                    FactionPlanId = planId, AccountId = owner.Id, Action = action,
                    Detail = "jo.invitee@example.com", Via = "web", At = _f.Clock.GetUtcNow(),
                });
            return await db.SaveChangesAsync();
        });

        JsonElement view = await sl.Client.GetFromJsonAsync<JsonElement>($"api/plans/{planId}/overview");
        string raw = view.GetProperty("activity").GetRawText();

        raw.Should().Contain("co-lead", "the control: the lines are still there");
        raw.Should().NotContain("jo.invitee");
        raw.Should().NotContain("@example.com");
    }
}
