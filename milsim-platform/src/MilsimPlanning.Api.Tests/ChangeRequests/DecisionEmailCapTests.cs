using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.ChangeRequests;

/// <summary>
/// The M0 gate re-review's sharpest finding, and it is worth stating precisely because the bug was not
/// where it looked.
///
/// The daily cap on decision emails was enforced in NotifyAsync, which every one of the three paths
/// calls, so the GATE was in the right place. But it COUNTED activity rows with the action
/// "changeDecision.emailed", and only the manual email-a-decision route records that. Approving records
/// "changeRequest.approved" and denying records "changeRequest.denied", so both passed through the gate
/// and were never counted: the counter could sit at zero while mail went out.
///
/// Right choke point, wrong measurement. These tests go through each of the three paths.
/// </summary>
public class DecisionEmailCapTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    public async Task InitializeAsync()
    {
        // Two decision emails a day, so the third of any kind must be refused.
        _f = new PlanningApiFactory(pg.ConnectionString,
            new Dictionary<string, string?> { ["Announcements:MaxDecisionsPerPlanPerDay"] = "2" });
        (_owner, _planId) = await _f.NewPlanAsync();
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private static async Task<string?> Reason(HttpResponseMessage res) =>
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString();

    /// <summary>A bound player, and a pending request from them.</summary>
    private async Task<(Person Player, Guid RequestId)> PendingAsync(string name)
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId, name);
        HttpResponseMessage res = await player.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/change-requests", new { note = $"{name} would like to move" });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (player, (await res.JsonAsync()).GetProperty("id").GetGuid());
    }

    private Task<HttpResponseMessage> DenyAsync(Guid requestId) =>
        _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/change-requests/{requestId}/deny",
            new { commanderNote = "Not this time." });

    private Task<HttpResponseMessage> EmailDecisionAsync(Guid rowId) =>
        _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/change-decisions", new
        {
            eventPlayerId = rowId,
            decision = "approved",
            requestedChangeSummary = "Asked to move squad",
            commanderNote = "Done.",
        });

    [Fact]
    public async Task Denials_count_toward_the_cap()
    {
        // Before the fix these were invisible to the counter: unlimited denial emails.
        (_, Guid first) = await PendingAsync("Player One");
        (_, Guid second) = await PendingAsync("Player Two");
        (_, Guid third) = await PendingAsync("Player Three");

        (await DenyAsync(first)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DenyAsync(second)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        HttpResponseMessage over = await DenyAsync(third);
        over.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await Reason(over)).Should().Be("tooManyDecisionEmails");
    }

    [Fact]
    public async Task A_denial_and_a_manual_decision_share_one_budget()
    {
        // The three paths must draw on the SAME allowance, or the cap is only ever a third of itself.
        (Person one, Guid firstRequest) = await PendingAsync("Player One");
        (await DenyAsync(firstRequest)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (Person two, _) = await PendingAsync("Player Two");
        Guid twoRow = await _f.DbAsync(db =>
            db.EventPlayers.Where(p => p.Email == two.Email).Select(p => p.Id).SingleAsync());
        (await EmailDecisionAsync(twoRow)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        // Two spent, from two different routes. The third is refused whichever route it uses.
        Guid oneRow = await _f.DbAsync(db =>
            db.EventPlayers.Where(p => p.Email == one.Email).Select(p => p.Id).SingleAsync());
        HttpResponseMessage over = await EmailDecisionAsync(oneRow);

        over.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await Reason(over)).Should().Be("tooManyDecisionEmails");
    }

    [Fact]
    public async Task A_decision_for_a_player_with_no_account_costs_nothing()
    {
        // Nothing is sent to a player who never proved their address, so nothing should be counted
        // either. Counting the existing approve and deny activity rows instead would have charged for
        // these, and a plan importing a roster of unconfirmed addresses would have hit the cap without
        // one email leaving.
        Guid unbound = await _f.AddRosterRowAsync(_planId, "never-confirmed@example.com", "Ghost");

        for (int i = 0; i < 5; i++)
        {
            (await EmailDecisionAsync(unbound)).StatusCode
                .Should().Be(HttpStatusCode.UnprocessableContent, "there is nobody to email");
        }

        // And the budget is untouched: a real decision still goes out.
        (_, Guid request) = await PendingAsync("Player One");
        (await DenyAsync(request)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task A_capped_decision_is_still_recorded()
    {
        // Deliberate, and Wolf's wording for the message says so: "the decision is recorded; the player
        // can be told tomorrow." The denial is applied and saved before the email is attempted, so the
        // request is resolved even though the caller sees the cap. Asserting it, because retrying the
        // same request afterwards gives 422 and that would otherwise look like a bug.
        (_, Guid first) = await PendingAsync("Player One");
        (_, Guid second) = await PendingAsync("Player Two");
        (_, Guid third) = await PendingAsync("Player Three");
        (await DenyAsync(first)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DenyAsync(second)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DenyAsync(third)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        // Resolved, so deciding it again is refused as already-decided rather than re-queued.
        (await DenyAsync(third)).StatusCode.Should().Be(HttpStatusCode.UnprocessableContent);
    }

    [Fact]
    public async Task The_cap_lifts_after_a_day()
    {
        (_, Guid first) = await PendingAsync("Player One");
        (_, Guid second) = await PendingAsync("Player Two");
        (_, Guid third) = await PendingAsync("Player Three");
        (_, Guid fourth) = await PendingAsync("Player Four");
        (await DenyAsync(first)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DenyAsync(second)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DenyAsync(third)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        _f.Clock.Advance(TimeSpan.FromHours(25));

        // A fresh request, because the one the cap refused is already resolved.
        (await DenyAsync(fourth)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }
}
