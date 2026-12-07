using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Join;

/// <summary>
/// #1006, boards P03, P03b and P04: where one person stands with one side.
/// </summary>
public class MyJoinStateTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private string _slug = "";

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true);
        await _owner.Client.PostAsync($"api/plans/{_planId}/recruiting/link", null);
        _slug = await _f.DbAsync(async db =>
            (await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == _planId)).JoinSlug ?? "");
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private async Task<(string Email, HttpClient Client)> JoinerAsync()
    {
        (_, string email, HttpClient client, _) = await _f.NewUserAsync();
        await _f.ConfirmEmailAsync(client, email, _planId);
        return (email, client);
    }

    private Task<JsonElement> StateAsync(HttpClient c) =>
        c.GetFromJsonAsync<JsonElement>($"api/join/{_slug}/me")!;

    private Task SetStatusAsync(string email, RosterStatus status, DateTimeOffset? joinedAt = null) =>
        _f.DbAsync(async db =>
        {
            EventPlayer row = await db.EventPlayers.FirstAsync(p => p.FactionPlanId == _planId && p.Email == email);
            row.Status = status;
            if (joinedAt is not null) row.JoinedByLinkAt = joinedAt;
            return await db.SaveChangesAsync();
        });

    [Fact]
    public async Task Somebody_who_has_not_joined_gets_the_public_facts_and_no_status()
    {
        /* P03's "full" and "closed" cards are drawn for exactly this person. */
        (_, HttpClient client) = await JoinerAsync();

        JsonElement s = await StateAsync(client);
        s.GetProperty("status").GetString().Should().Be("none");
        s.GetProperty("planId").ValueKind.Should().Be(JsonValueKind.Null);
        s.GetProperty("sideName").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task A_full_side_says_so()
    {
        await _f.DbAsync(async db =>
        {
            var plan = await db.FactionPlans.FirstAsync(p => p.Id == _planId);
            plan.Cap = 0;
            return await db.SaveChangesAsync();
        });

        (_, HttpClient client) = await JoinerAsync();
        (await StateAsync(client)).GetProperty("sideIsFull").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task A_waitlisted_player_is_told_their_own_place_in_the_queue()
    {
        /* P03b: "You are 3rd on the waitlist." Counted the same way the offers are handed out,
         * longest wait first, so the number predicts what it says it predicts. */
        DateTimeOffset t0 = DateTimeOffset.UtcNow.AddHours(-3);
        var clients = new List<(string Email, HttpClient Client)>();
        for (int i = 0; i < 3; i++)
        {
            (string email, HttpClient c) = await JoinerAsync();
            await c.PostAsJsonAsync($"api/join/{_slug}", new { Name = $"P{i}", Callsign = $"C{i}" });
            await SetStatusAsync(email, RosterStatus.Waitlisted, t0.AddMinutes(i * 10));
            clients.Add((email, c));
        }

        (await StateAsync(clients[0].Client)).GetProperty("waitlistPosition").GetInt32().Should().Be(1);
        (await StateAsync(clients[1].Client)).GetProperty("waitlistPosition").GetInt32().Should().Be(2);
        (await StateAsync(clients[2].Client)).GetProperty("waitlistPosition").GetInt32().Should().Be(3);
    }

    [Fact]
    public async Task A_position_is_not_given_to_somebody_who_is_not_waiting()
    {
        // The control: "always count the queue" would pass the test above.
        (string email, HttpClient client) = await JoinerAsync();
        await client.PostAsJsonAsync($"api/join/{_slug}", new { Name = "Dana", Callsign = "VIPER" });
        await SetStatusAsync(email, RosterStatus.OnTheSide);

        (await StateAsync(client)).GetProperty("waitlistPosition").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task The_state_says_nothing_about_anybody_else()
    {
        /* Somebody waiting for approval may not see the roster, and a queue position must not
         * become a way to read one. */
        await _f.AddRosterRowAsync(_planId, "someone.else@example.com", "Someone Else", callsign: "GHOST");
        (string email, HttpClient client) = await JoinerAsync();
        await client.PostAsJsonAsync($"api/join/{_slug}", new { Name = "Dana", Callsign = "VIPER" });
        await SetStatusAsync(email, RosterStatus.WaitingForApproval);

        string body = await client.GetStringAsync($"api/join/{_slug}/me");
        body.Should().Contain("status", "the state must be here to be checked");
        body.Should().NotContain("someone.else@example.com");
        body.Should().NotContain("Someone Else");
        body.Should().NotContain("GHOST");
    }

    [Fact]
    public async Task Declining_an_offer_frees_the_place_for_the_next_person()
    {
        /* P03b's "No thanks". The alternative is letting the offer sit until it expires, which
         * holds a place nobody wants while the next person waits for a timer. */
        await _f.DbAsync(async db =>
        {
            var plan = await db.FactionPlans.FirstAsync(p => p.Id == _planId);
            plan.Cap = 1;
            plan.WaitlistWhenFull = true;
            return await db.SaveChangesAsync();
        });

        (string first, HttpClient c1) = await JoinerAsync();
        await c1.PostAsJsonAsync($"api/join/{_slug}", new { Name = "First", Callsign = "ONE" });
        (string second, HttpClient c2) = await JoinerAsync();
        await c2.PostAsJsonAsync($"api/join/{_slug}", new { Name = "Second", Callsign = "TWO" });

        await SetStatusAsync(first, RosterStatus.Offered);
        await SetStatusAsync(second, RosterStatus.Waitlisted, DateTimeOffset.UtcNow.AddHours(-1));

        HttpResponseMessage res = await c1.PostAsync($"api/join/offers/{_planId}/leave", null);
        res.StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);

        string gone = await _f.DbAsync(async db =>
            (await db.EventPlayers.AsNoTracking()
                .FirstAsync(p => p.FactionPlanId == _planId && p.Email == first)).Status.ToString());
        gone.Should().Be("Lapsed", "they said no");

        /* THE POINT OF SAYING NO: the next person gets it in the same request. */
        string next = await _f.DbAsync(async db =>
            (await db.EventPlayers.AsNoTracking()
                .FirstAsync(p => p.FactionPlanId == _planId && p.Email == second)).Status.ToString());
        next.Should().Be("Offered", "the freed place goes straight to the next person waiting");
    }

    [Fact]
    public async Task Somebody_on_the_side_cannot_leave_through_the_waitlist_door()
    {
        /* The control, and it matters. Taking a confirmed player off their side with one
         * unticked tap is a different action with a different screen, and P03b does not draw
         * it. Without this, "let anybody leave" passes the test above. */
        (string email, HttpClient client) = await JoinerAsync();
        await client.PostAsJsonAsync($"api/join/{_slug}", new { Name = "Dana", Callsign = "VIPER" });
        await SetStatusAsync(email, RosterStatus.OnTheSide);

        HttpResponseMessage res = await client.PostAsync($"api/join/offers/{_planId}/leave", null);
        res.StatusCode.Should().Be(System.Net.HttpStatusCode.Conflict);

        string still = await _f.DbAsync(async db =>
            (await db.EventPlayers.AsNoTracking()
                .FirstAsync(p => p.FactionPlanId == _planId && p.Email == email)).Status.ToString());
        still.Should().Be("OnTheSide", "their place is untouched");
    }

    [Fact]
    public async Task P04_knows_whether_the_side_has_gone_to_tracking()
    {
        (string email, HttpClient client) = await JoinerAsync();
        await client.PostAsJsonAsync($"api/join/{_slug}", new { Name = "Dana", Callsign = "VIPER" });

        (await StateAsync(client)).GetProperty("sentToTracking").GetBoolean().Should().BeFalse();

        await _f.DbAsync(async db =>
        {
            var plan = await db.FactionPlans.FirstAsync(p => p.Id == _planId);
            plan.Status = PlanStatus.InTracking;
            return await db.SaveChangesAsync();
        });

        (await StateAsync(client)).GetProperty("sentToTracking").GetBoolean().Should().BeTrue();
        email.Should().NotBeNullOrEmpty();
    }
}
