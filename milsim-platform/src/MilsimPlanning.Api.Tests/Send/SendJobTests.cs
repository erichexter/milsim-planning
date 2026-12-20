using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Send;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// The persisted send job (#1051), against <see cref="FakeTrackingGame"/>: a Tracking with state, under
/// the real client. NO TEST HERE CAN REACH A REAL TRACKING: the handler under the client is the fake.
///
/// <para>THE QUESTIONS THIS ANSWERS. Does every part of the handoff land in Tracking, checked by reading
/// the fake's own state and not the job's word for it? Does a send never carry what must stay home
/// (leaders-only points and zones, unclaimed places, zones that would show to everybody)? Does running
/// it again, after a failure or after the answer to a write was lost, add nothing twice? Does it run as
/// the sender and never lower the owner? Does a restart resume it? Does one send at a time hold?</para>
/// </summary>
public class SendJobTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId;
    private ReadySide _side = null!;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true" });
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        (_owner, _planId) = await _f.NewPlanAsync();
        _game.OwnerEmail = _owner.Email.ToLowerInvariant();
        _side = await SendFixture.ReadyAsync(_f, _owner, _planId);
    }

    /* THE DATABASE OUTLIVES EACH TEST (#1282). One database serves the whole class and each test makes a new
     * host. A test that ends while its send still runs (the "control" starts, "two at once") left the job
     * Queued or Running. The NEXT host's start-up scan then ran that job against the next test's fake
     * Tracking, so a Single() on PUT /boundary found two. It showed only when the machine was slow, because
     * only then was the job still live at dispose. So wait for every job to settle first, and fail loudly if
     * one never does, instead of leaking it. */
    public async Task DisposeAsync()
    {
        await SendFixture.DisposeSettledAsync(_f);
    }

    private string Route(string path = "") => $"api/plans/{_planId}/send{path}";

    private async Task<JsonElement> StartAsync(object? body = null, HttpClient? who = null)
    {
        HttpResponseMessage res = await (who ?? _owner.Client).PostAsJsonAsync(Route(), body ?? new { });
        res.StatusCode.Should().Be(HttpStatusCode.Accepted, await res.Content.ReadAsStringAsync());
        return await res.JsonAsync();
    }

    private async Task<JsonElement> WaitAsync(params string[] states)
    {
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            HttpResponseMessage res = await _owner.Client.GetAsync(Route());
            if (res.StatusCode == HttpStatusCode.OK)
            {
                JsonElement job = await res.JsonAsync();
                if (states.Contains(job.GetProperty("state").GetString())) return job;
                if (DateTime.UtcNow > until) throw new TimeoutException($"the send stayed {job.GetProperty("state").GetString()}: {job}");
            }
            await Task.Delay(100);
        }
    }

    private static string StepState(JsonElement job, string key) =>
        job.GetProperty("steps").EnumerateArray().Single(s => s.GetProperty("key").GetString() == key).GetProperty("state").GetString()!;

    private Guid TheGame() => _game.GameIds().Should().ContainSingle().Subject;

    private IEnumerable<SeenRequest> TrackingCalls => _f.TrackingApi.Requests.Where(r => r.PathAndQuery.StartsWith("/events"));

    /// <summary>The sender retries the failed part, through the route (#1052).</summary>
    private async Task RetryAsync(HttpClient? who = null)
    {
        HttpResponseMessage res = await (who ?? _owner.Client).PostAsync(Route("/retry"), null);
        res.StatusCode.Should().Be(HttpStatusCode.Accepted, await res.Content.ReadAsStringAsync());
    }

    // ── Everything lands ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_send_puts_every_row_of_the_handoff_in_Tracking_and_it_is_checked_by_reading_Tracking()
    {
        JsonElement started = await StartAsync();
        started.GetProperty("state").GetString().Should().BeOneOf("queued", "running");
        JsonElement job = await WaitAsync("done", "stopped");
        job.GetProperty("state").GetString().Should().Be("done", job.ToString());

        Guid id = TheGame();
        (int games, int units, int members, int pois, int zones, int orders) = _game.Counts(id);

        // 1. The game, and who it belongs to.
        _f.TrackingApi.Requests.Count(r => r.Method == "POST" && r.PathAndQuery == "/events").Should().Be(1);
        // 2. Co-leaders, at their own role: the sender (the owner) and Atlas.
        _game.Roster(id).Should().Contain(r => r.Email == _owner.Email.ToLowerInvariant() && r.Role == "FactionLeader");
        _game.Roster(id).Should().Contain(r => r.Email == _side.Atlas.Email.ToLowerInvariant() && r.Role == "FactionLeader");
        // 3. Units, then the roster: 3 platoons and 2 squads, and the four players who have a unit or not.
        _game.UnitNames(id).Should().BeEquivalentTo("Platoon:1st Platoon", "Platoon:2nd Platoon", "Platoon:3rd Platoon", "Squad:1-1 Viper", "Squad:1-2 Cobra");
        members.Should().Be(2 + 4, "the owner, Atlas, and four players");
        // 4. The AO.
        // 5. Points and zones: shown below. 6. The first order.
        orders.Should().Be(1);

        job.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("state").GetString()).Should().Equal("done", "done", "done", "done", "skipped", "done", "done");
        job.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("title").GetString())
            .Should().Equal("Game and co-leaders", "Units and roster", "AO boundary, grid, base layer", "Points and zones", "Event briefing", "First order", "Emails and walk-up code");
        job.GetProperty("steps")[1].GetProperty("detail").GetString().Should().Be("3 platoons, 2 squads · 4 players");
        job.GetProperty("log").EnumerateArray().Select(l => l.GetProperty("text").GetString()).Should().Contain("Raven is in BLUFOR Tracking");

        // The game is the plan's: its name, and its start as one instant (Saturday 09:00 in Chicago in December is 15:00 UTC).
        JsonElement made = JsonDocument.Parse(_f.TrackingApi.Requests.Single(r => r.Method == "POST" && r.PathAndQuery == "/events").Body!).RootElement;
        made.GetProperty("name").GetString().Should().Be("OP: KESTREL RIDGE · Raven");
        made.GetProperty("startsAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero));
        made.GetProperty("location").GetString().Should().Be("Kestrel Ranch");
        (await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.Status).SingleAsync())).Should().Be(PlanStatus.InTracking);
        games.Should().Be(1);
        _ = (units, pois, zones);
    }

    [Fact]
    public async Task The_roster_gets_the_roles_the_units_and_only_the_people_who_are_sent()
    {
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        Guid id = TheGame();
        var roster = _game.Roster(id).ToDictionary(r => r.Email);

        // Confirmed: the role Planning gave. Not confirmed: Soldier, whatever Planning said (Q18).
        roster[_side.Dana.Email.ToLowerInvariant()].Should().Be((_side.Dana.Email.ToLowerInvariant(), "SquadLeader", "1st Platoon/1-1 Viper"));
        roster["sam@example.com"].Should().Be(("sam@example.com", "Soldier", "2nd Platoon"), "a platoon leader whose email is not confirmed goes in with no role");
        roster["kai@example.com"].Should().Be(("kai@example.com", "Soldier", "1st Platoon/1-2 Cobra"));
        roster["larry@example.com"].Should().Be(("larry@example.com", "Soldier", null));

        // Not sent: a place nobody claimed (no email), and somebody still waiting for a place.
        roster.Keys.Should().NotContain("w@example.com");
        roster.Should().HaveCount(6);

        // The owner is the sender, on their own roster as a player too: they are NOT re-imported, so they stay Faction leader.
        roster[_owner.Email.ToLowerInvariant()].Role.Should().Be("FactionLeader");
        string rosterBodies = string.Join("\n", TrackingCalls.Where(c => c.PathAndQuery.EndsWith("/roster") && c.Method == "POST").Select(c => c.Body));
        rosterBodies.Should().NotContain(_owner.Email.ToLowerInvariant(), "the sender's row is never sent");
        rosterBodies.Should().Contain("\"role\":\"FactionLeader\"").And.Contain("ATLAS");
    }

    [Fact]
    public async Task Leaders_only_points_and_zones_never_reach_Tracking_and_neither_does_a_zone_that_would_show_to_everybody()
    {
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        Guid id = TheGame();

        // The control: what is meant for the side, a platoon and a squad IS there.
        _game.PointNames(id).Should().BeEquivalentTo("Rally point", "Platoon cache", "Squad RP");
        _game.ZoneLabels(id).Should().BeEquivalentTo("Raven spawn");

        // Never: leaders only, in the game's state AND in anything that was ever sent.
        string everything = string.Join("\n", _f.TrackingApi.Requests.Select(r => r.Body ?? ""));
        everything.Should().NotContain("Leaders cache").And.NotContain("Leaders zone");
        // A zone for one platoon has no audience in Tracking, so it would show to everybody: it stays home.
        everything.Should().NotContain("1st Platoon zone");
        // A point for a platoon nobody is in cannot be read back, so it is not sent.
        everything.Should().NotContain("Empty platoon point");

        (await WaitAsync("done")).GetProperty("steps")[3].GetProperty("detail").GetString()
            .Should().Be("3 points, 1 zone (2 held back: points for a unit nobody is in, zones for one platoon or squad)");
    }

    [Fact]
    public async Task A_platoon_point_and_a_squad_point_arrive_with_the_right_audience_and_the_right_people_see_them()
    {
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        Guid id = TheGame();
        var posts = TrackingCalls.Where(c => c.Method == "POST" && c.PathAndQuery.EndsWith("/pois")).Select(c => JsonDocument.Parse(c.Body!).RootElement).ToList();

        JsonElement platoon = posts.Single(p => p.GetProperty("name").GetString() == "Platoon cache");
        (platoon.GetProperty("audienceScope").GetString(), platoon.GetProperty("audienceUnitWireId").GetInt32()).Should().Be(("Platoon", 1), "the 1st Platoon is Tracking's first unit");
        JsonElement squad = posts.Single(p => p.GetProperty("name").GetString() == "Squad RP");
        squad.GetProperty("audienceScope").GetString().Should().Be("Squad");
        posts.Single(p => p.GetProperty("name").GetString() == "Rally point").GetProperty("audienceScope").GetString().Should().Be("Faction");
        posts.Should().OnlyContain(p => p.GetProperty("authorWireId").GetInt32() == 1, "the sender is the author");
    }

    [Fact]
    public async Task The_AO_the_grid_and_the_order_are_what_the_plan_and_the_check_say()
    {
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        TrackingCalls.Single(c => c.Method == "PUT" && c.PathAndQuery.EndsWith("/boundary")).Body.Should().Contain("-97.753");
        JsonElement grid = JsonDocument.Parse(TrackingCalls.Single(c => c.Method == "PUT" && c.PathAndQuery.EndsWith("/grid")).Body!).RootElement;
        (grid.GetProperty("mode").GetString(), grid.GetProperty("cellMeters").GetInt32()).Should().Be(("Military", 100));
        JsonElement order = JsonDocument.Parse(TrackingCalls.Single(c => c.Method == "POST" && c.PathAndQuery.EndsWith("/orders")).Body!).RootElement;
        // #1060: the order links Tracking's help page, at the site root (the factory's base is https://blufor.example.invalid/plan).
        order.GetProperty("text").GetString().Should().Be("Download the event map before you drive out. Help page: https://blufor.example.invalid/airsoft/help/download-map");
        order.GetProperty("audienceScope").GetString().Should().Be("Faction");
        order.GetProperty("clientId").GetString().Should().StartWith("send-").And.EndWith("-first-order");
    }

    // ── As the sender ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Every_call_to_the_game_is_made_with_the_senders_own_token_and_never_the_session()
    {
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        string secret = _f.TrackingApi.Tokens!.All.Single().Secret;
        string session = _owner.Client.DefaultRequestHeaders.Authorization!.Parameter!;

        TrackingCalls.Where(c => c.PathAndQuery != "/events/mine").Should().NotBeEmpty().And.OnlyContain(c => c.Authorization == $"Bearer {secret}");
        // The one call made in the request, before the job starts, is the sender's own list of games.
        TrackingCalls.Where(c => c.Authorization == $"Bearer {session}").Should().OnlyContain(c => c.PathAndQuery == "/events/mine");
        _f.Logs.Lines.Should().NotContain(l => l.Contains(secret) || l.Contains(session), "no log line holds a token");
    }

    [Fact]
    public async Task A_sender_whose_token_cannot_be_opened_stops_with_a_clear_message_and_sends_nothing()
    {
        (await _owner.Client.PostAsync(Route("/token"), null)).EnsureSuccessStatusCode();
        await _f.DbAsync(async db => { foreach (SenderToken t in db.SenderTokens.Where(t => t.FactionPlanId == _planId)) t.Cipher = "not-a-sealed-token"; await db.SaveChangesAsync(); return 0; });
        // A queued job, as a restart would find it. It is run directly, so no runner races this test.
        Guid jobId = await _f.DbAsync(async db =>
        {
            var j = new SendJob { FactionPlanId = _planId, SenderAccountId = _owner.Id, State = SendJobState.Queued, CreatedAt = DateTimeOffset.UtcNow };
            int n = 0;
            foreach ((string key, _) in SendJobExecutor.Parts) j.Steps.Add(new SendStep { Key = key, Order = ++n });
            db.SendJobs.Add(j);
            await db.SaveChangesAsync();
            return j.Id;
        });
        using (IServiceScope scope = _f.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<SendJobExecutor>().RunAsync(jobId, default);

        SendJob job = await _f.DbAsync(db => db.SendJobs.Include(j => j.Steps).SingleAsync(j => j.Id == jobId));
        job.State.Should().Be(SendJobState.Stopped);
        job.Error.Should().Contain("Tracking access is missing");
        job.Steps.OrderBy(s => s.Order).First().State.Should().Be(SendStepState.Failed);
        TrackingCalls.Should().BeEmpty("with no usable token nothing is sent");
        _game.GameIds().Should().BeEmpty();
    }

    // ── Doing it twice adds nothing ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Running_the_whole_job_again_over_the_same_game_adds_nothing()
    {
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        Guid id = TheGame();
        var before = _game.Counts(id);
        before.Pois.Should().Be(3);

        // Every part back to pending, as after a crash that lost all the notes (the unit and the point are in Tracking, the job does not know).
        await _f.DbAsync(async db =>
        {
            SendJob j = await db.SendJobs.Include(x => x.Steps).SingleAsync(x => x.FactionPlanId == _planId);
            foreach (SendStep s in j.Steps) s.State = SendStepState.Pending;
            j.State = SendJobState.Queued;
            await db.SaveChangesAsync();
            return 0;
        });
        using (IServiceScope scope = _f.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<SendJobExecutor>().RunAsync(
                await _f.DbAsync(db => db.SendJobs.Where(j => j.FactionPlanId == _planId).Select(j => j.Id).SingleAsync()), default);

        _game.Counts(id).Should().Be(before, "the same units, members, points, zones and order as before");
        _game.GameIds().Should().ContainSingle();
    }

    [Theory]
    [InlineData("POST units", 3, Fault.DropAfter)]    // the 4th unit is made and the answer is lost
    [InlineData("POST units", 2, Fault.Error500)]
    [InlineData("POST pois", 1, Fault.DropAfter)]     // the 2nd point is made and the answer is lost
    [InlineData("POST pois", 2, Fault.DropBefore)]
    [InlineData("POST zones", 0, Fault.DropAfter)]
    [InlineData("POST roster", 1, Fault.DropAfter)]   // the players are in; the answer is lost
    [InlineData("PUT boundary", 0, Fault.DropAfter)]
    [InlineData("POST orders", 0, Fault.DropAfter)]   // the order is in; the answer is lost
    public async Task A_part_that_fails_stops_the_job_and_the_retry_adds_nothing_twice(string route, int afterCalls, Fault kind)
    {
        _game.Inject(route, afterCalls, kind);
        await StartAsync();
        JsonElement stopped = await WaitAsync("stopped", "done");
        stopped.GetProperty("state").GetString().Should().Be("stopped", $"{route} was made to fail: {stopped}");
        stopped.GetProperty("error").GetString().Should().NotBeNullOrEmpty();
        string failed = stopped.GetProperty("steps").EnumerateArray().Single(s => s.GetProperty("state").GetString() == "failed").GetProperty("key").GetString()!;
        stopped.GetProperty("log").EnumerateArray().Last().GetProperty("text").GetString().Should().StartWith("stopped");
        (await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.Status).SingleAsync())).Should().NotBe(PlanStatus.InTracking, "a send that stopped is not a send that arrived");

        _game.ClearFaults();
        await RetryAsync();
        JsonElement done = await WaitAsync("done", "stopped");
        done.GetProperty("state").GetString().Should().Be("done", done.ToString());
        _ = failed;

        Guid id = TheGame();
        var c = _game.Counts(id);
        (c.Units, c.Pois, c.Zones, c.Orders, c.Members).Should().Be((5, 3, 1, 1, 6), "nothing was added twice, whichever write failed");
        _game.PointNames(id).Should().OnlyHaveUniqueItems();
        _game.GameIds().Should().ContainSingle();
    }

    [Fact]
    public async Task Stopping_the_send_after_the_map_step_and_retrying_adds_nothing_twice()
    {
        _game.Inject("POST pois", 0, Fault.DropBefore);   // the first point never arrives: the map part is done, the points part is not
        await StartAsync();
        JsonElement stopped = await WaitAsync("stopped", "done");
        stopped.GetProperty("state").GetString().Should().Be("stopped");
        stopped.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("state").GetString()).Should().Equal("done", "done", "done", "failed", "pending", "pending", "pending");
        stopped.GetProperty("canRetry").GetBoolean().Should().BeTrue();
        int boundaryBefore = TrackingCalls.Count(c => c.Method == "PUT" && c.PathAndQuery.EndsWith("/boundary"));

        _game.ClearFaults();
        await RetryAsync();
        JsonElement done = await WaitAsync("done", "stopped");
        done.GetProperty("state").GetString().Should().Be("done", done.ToString());

        // The parts that had arrived were not run again.
        TrackingCalls.Count(c => c.Method == "PUT" && c.PathAndQuery.EndsWith("/boundary")).Should().Be(boundaryBefore);
        TrackingCalls.Count(c => c.Method == "POST" && c.PathAndQuery == "/events").Should().Be(1);
        var counts = _game.Counts(TheGame());
        (counts.Units, counts.Pois, counts.Zones, counts.Orders, counts.Members).Should().Be((5, 3, 1, 1, 6));
        done.GetProperty("log").EnumerateArray().Select(l => l.GetProperty("text").GetString()).Should().Contain("retry started");
        done.GetProperty("canRetry").GetBoolean().Should().BeFalse("a finished send has nothing to retry");
    }

    [Fact]
    public async Task A_stopped_job_whose_id_is_queued_again_is_not_run_again_until_the_sender_retries()
    {
        // The id is in the queue twice when the start-up scan and a request both enqueue a new job (#1282).
        _game.Inject("POST units", 0, Fault.Error500, times: 99);
        await StartAsync();
        await WaitAsync("stopped");
        _game.ClearFaults();   // with the fault gone, a run that went ahead would now succeed
        int before = TrackingCalls.Count();
        Guid jobId = await _f.DbAsync(db => db.SendJobs.Where(j => j.FactionPlanId == _planId).Select(j => j.Id).SingleAsync());

        using (IServiceScope scope = _f.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<SendJobExecutor>().RunAsync(jobId, default);

        (await _f.DbAsync(db => db.SendJobs.Where(j => j.Id == jobId).Select(j => j.State).SingleAsync())).Should().Be(SendJobState.Stopped);
        TrackingCalls.Count().Should().Be(before, "a stopped job makes no call until the sender retries");

        await RetryAsync();   // the control: Retry still runs it
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        TrackingCalls.Count().Should().BeGreaterThan(before);
    }

    [Fact]
    public async Task Only_the_sender_can_retry_and_only_a_send_that_stopped()
    {
        (await _owner.Client.PostAsync(Route("/retry"), null)).StatusCode.Should().Be(HttpStatusCode.Conflict);   // nothing to retry yet
        _game.Inject("POST units", 0, Fault.Error500, times: 99);
        await StartAsync();
        await WaitAsync("stopped");

        HttpResponseMessage other = await _side.Atlas.Client.PostAsync(Route("/retry"), null);
        other.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await other.ReasonAsync()).Should().Be("notYourSend");
        (await other.Content.ReadAsStringAsync()).Should().Contain("Only BARON can retry this send");
        JsonElement theirView = await _side.Atlas.Client.GetFromJsonAsync<JsonElement>(Route());
        (theirView.GetProperty("mine").GetBoolean(), theirView.GetProperty("canRetry").GetBoolean()).Should().Be((false, false));

        HttpClient bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "write"));
        (await (await bot.PostAsync(Route("/retry"), null)).ReasonAsync()).Should().Be("interactiveOnly");

        _game.ClearFaults();
        await RetryAsync();   // the control: the sender can
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        (await _owner.Client.PostAsync(Route("/retry"), null)).StatusCode.Should().Be(HttpStatusCode.Conflict);   // finished: nothing to retry
    }

    [Fact]
    public async Task A_send_stopped_by_a_revoked_token_is_retried_with_a_new_one()
    {
        (await _owner.Client.PostAsync(Route("/token"), null)).EnsureSuccessStatusCode();
        string dead = _f.TrackingApi.Tokens!.All.Single().Secret;
        _game.RevokedBearers.Add(dead);   // revoked in Tracking's Settings

        await StartAsync();
        JsonElement stopped = await WaitAsync("stopped", "done");
        stopped.GetProperty("state").GetString().Should().Be("stopped");
        stopped.GetProperty("error").GetString().Should().Contain("no longer accepts the sender's access");
        (await _f.DbAsync(db => db.SenderTokens.SingleAsync(t => t.FactionPlanId == _planId && t.RevokedAt == null))).RevokeRequestedAt.Should().NotBeNull("the dead token is marked for replacement");

        await RetryAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        _f.TrackingApi.Tokens!.All.Should().HaveCount(2, "a new token was made, in the sender's session");
        TrackingCalls.Last(c => c.PathAndQuery != "/events/mine").Authorization.Should().NotBe($"Bearer {dead}");
    }

    [Fact]
    public async Task A_game_that_was_made_but_whose_answer_was_lost_is_found_by_the_retry_not_made_again()
    {
        _game.Inject("POST events", 0, Fault.DropAfter);
        await StartAsync();
        (await WaitAsync("stopped", "done")).GetProperty("state").GetString().Should().Be("stopped");
        _game.GameIds().Should().ContainSingle("the game was made, and the job does not know");

        _game.ClearFaults();
        await RetryAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        _game.GameIds().Should().ContainSingle("the retry found the game it had made");
    }

    [Fact]
    public async Task A_game_the_sender_already_had_with_the_same_name_is_not_taken_for_this_sends()
    {
        // Made in Tracking earlier, before the send: the same name and start.
        _game.AddOwnedGame("OP: KESTREL RIDGE · Raven", new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero));
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        _game.GameIds().Should().HaveCount(2, "the send made its own and left the old one alone");
    }

    [Fact]
    public async Task Two_games_that_both_look_like_this_sends_stop_it_rather_than_guess()
    {
        _game.Inject("POST events", 0, Fault.DropAfter, times: 1);
        await StartAsync();
        await WaitAsync("stopped");
        // Somebody (or a second lost answer) leaves a second game of the same name and start made after the send began.
        _game.AddOwnedGame("OP: KESTREL RIDGE · Raven", new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero));
        _game.ClearFaults();
        await RetryAsync();
        JsonElement job = await WaitAsync("stopped", "done");
        job.GetProperty("state").GetString().Should().Be("stopped");
        job.GetProperty("error").GetString().Should().Contain("2 games named").And.Contain("Delete the extra");
        _game.GameIds().Should().HaveCount(2, "nothing more was made");
    }

    // ── Into a game the sender owns ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Sending_into_a_game_the_sender_owns_makes_no_new_game_and_keeps_the_owner_the_owner()
    {
        Guid existing = _game.AddOwnedGame("My earlier game", new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        await StartAsync(new { into = existing.ToString() });
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");

        _game.GameIds().Should().ContainSingle().Which.Should().Be(existing);
        _f.TrackingApi.Requests.Should().NotContain(r => r.Method == "POST" && r.PathAndQuery == "/events");
        _game.Roster(existing).Should().Contain(r => r.Email == _owner.Email.ToLowerInvariant() && r.Role == "FactionLeader");
        _game.Counts(existing).Pois.Should().Be(3);
    }

    [Fact]
    public async Task A_game_the_sender_does_not_own_is_refused_and_nothing_starts()
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(Route(), new { into = Guid.NewGuid().ToString() });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReasonAsync()).Should().Be("notYourGame");
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId))).Should().Be(0);
    }

    // ── The lock ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task While_a_send_is_live_a_second_start_is_refused_with_the_senders_name()
    {
        _game.Inject("POST units", 0, Fault.Error500, times: 99);   // keep the first send stopped on its second part
        await StartAsync();
        await WaitAsync("stopped");

        Person other = _side.Atlas;
        HttpResponseMessage res = await other.Client.PostAsJsonAsync(Route(), new { });
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.ReasonAsync()).Should().Be("sendInProgress");
        (await res.Content.ReadAsStringAsync()).Should().Contain("stopped on a part that did not arrive").And.Contain("can retry it");

        HttpResponseMessage mine = await _owner.Client.PostAsJsonAsync(Route(), new { });
        mine.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await mine.Content.ReadAsStringAsync()).Should().Contain("Your send stopped");
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId))).Should().Be(1);
    }

    [Fact]
    public async Task Two_starts_at_the_same_moment_make_one_send()
    {
        _game.Inject("POST units", 0, Fault.Error500, times: 99);
        Task<HttpResponseMessage>[] both = [_owner.Client.PostAsJsonAsync(Route(), new { }), _side.Atlas.Client.PostAsJsonAsync(Route(), new { })];
        HttpResponseMessage[] answers = await Task.WhenAll(both);

        answers.Select(a => a.StatusCode).Should().BeEquivalentTo([HttpStatusCode.Accepted, HttpStatusCode.Conflict]);
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId && j.State != SendJobState.Done))).Should().Be(1);
    }

    [Fact]
    public async Task A_finished_send_is_not_a_lock_but_the_side_is_then_in_Tracking()
    {
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId && j.State != SendJobState.Done))).Should().Be(0);
    }

    // ── A side is sent once; a stopped send is never stranded (#1268) ─────────────────────────────

    [Fact]
    public async Task A_second_send_is_refused_after_the_side_is_in_Tracking_and_makes_no_second_game()
    {
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        Guid game = TheGame();

        HttpResponseMessage again = await _owner.Client.PostAsJsonAsync(Route(), new { });
        again.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await again.ReasonAsync()).Should().Be("alreadySent");
        _game.GameIds().Should().Equal(game);   // still one game
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId))).Should().Be(1);
    }

    [Fact]
    public async Task A_withdrawn_side_cannot_be_sent_again_and_no_ended_game_is_adopted()
    {
        await _f.DbAsync(async db =>
        {
            (await db.FactionPlans.SingleAsync(p => p.Id == _planId)).Status = PlanStatus.Ended;
            await db.SaveChangesAsync();
            return 0;
        });
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(Route(), new { });
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.ReasonAsync()).Should().Be("planEnded");
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId))).Should().Be(0);
    }

    [Fact]
    public async Task A_stopped_send_whose_sender_left_the_staff_is_cancelled_by_the_owner_and_the_side_can_send_again()
    {
        _game.Inject("POST units", 0, Fault.Error500, times: 99);
        await StartAsync(who: _side.Atlas.Client);
        await WaitAsync("stopped");

        // Control: while the sender is still staff, the owner has nothing to cancel, and the lock holds.
        (await _owner.Client.DeleteAsync(Route("/schedule"))).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await _owner.Client.PostAsJsonAsync(Route(), new { })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await _owner.Client.DeleteAsync($"api/plans/{_planId}/staff/{_side.Atlas.Id}")).IsSuccessStatusCode.Should().BeTrue();

        // The owner cannot retry (the job runs as the sender), and the answer names the way out.
        HttpResponseMessage retry = await _owner.Client.PostAsync(Route("/retry"), null);
        retry.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await retry.Content.ReadAsStringAsync()).Should().Contain("can cancel the send");
        HttpResponseMessage locked = await _owner.Client.PostAsJsonAsync(Route(), new { });
        (await locked.Content.ReadAsStringAsync()).Should().Contain("no longer leads this side");

        // The owner cancels it. (The route needs the owner role: RequireAsync Owner.)
        (await _owner.Client.DeleteAsync(Route("/schedule"))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId))).Should().Be(0);

        _game.ClearFaults();
        await StartAsync();   // the side is free again
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");   // finish it, so no send runs on after the test
    }

    // ── Who may start one, and when ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Nothing_sends_unless_the_deployment_has_turned_sending_on()
    {
        using var off = new PlanningApiFactory(pg.ConnectionString);
        (Person owner, Guid plan) = await off.NewPlanAsync();
        HttpResponseMessage res = await owner.Client.PostAsJsonAsync($"api/plans/{plan}/send", new { });
        res.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await res.ReasonAsync()).Should().Be("sendNotOpen");
        (await off.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == plan))).Should().Be(0);
        off.TrackingApi.Requests.Where(r => r.PathAndQuery.StartsWith("/events")).Should().BeEmpty();
    }

    [Fact]
    public async Task A_player_a_stranger_and_an_API_token_cannot_start_a_send()
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId, "Pat", "PAT");
        Person stranger = await _f.PersonAsync();
        HttpClient bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "write"));

        (await player.Client.PostAsJsonAsync(Route(), new { })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await stranger.Client.PostAsJsonAsync(Route(), new { })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        HttpResponseMessage viaToken = await bot.PostAsJsonAsync(Route(), new { });
        viaToken.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viaToken.ReasonAsync()).Should().Be("interactiveOnly");

        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId))).Should().Be(0);
        TrackingCalls.Should().BeEmpty("nothing reached Tracking for a refused caller");
        (await _owner.Client.PostAsJsonAsync(Route(), new { })).StatusCode.Should().Be(HttpStatusCode.Accepted);   // the control
    }

    [Fact]
    public async Task A_side_that_fails_the_check_does_not_start()
    {
        await _f.AddRosterRowAsync(_planId, "dupe@example.com", "Dupe", "VIPER");   // a second VIPER
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(Route(), new { });
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.ReasonAsync()).Should().Be("notReady");
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId))).Should().Be(0);
        TrackingCalls.Where(c => c.Method == "POST").Should().BeEmpty();
    }

    [Fact]
    public async Task Sending_later_schedules_it_and_sends_nothing_now()
    {
        // #1054 opened this. The scheduled send's own tests are in SendScheduleTests; this pins that "later" is no longer refused and sends nothing at once.
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(Route(), new { when = "evening" });
        res.StatusCode.Should().Be(HttpStatusCode.Accepted, await res.Content.ReadAsStringAsync());
        (await res.JsonAsync()).GetProperty("state").GetString().Should().Be("scheduled");
        _f.TrackingApi.Requests.Should().NotContain(r => r.Method == "POST" && r.PathAndQuery == "/events");
    }

    [Fact]
    public async Task The_status_is_staff_only_and_204_before_any_send()
    {
        (await _owner.Client.GetAsync(Route())).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (Person player, _) = await _f.NewPlayerAsync(_planId, "Pat", "PAT");
        (await player.Client.GetAsync(Route())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await (await _f.PersonAsync()).Client.GetAsync(Route())).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── Unit rules ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_check_refuses_two_units_with_one_name_and_the_job_would_stop_if_it_ever_met_them()
    {
        await _f.DbAsync(async db => { db.Platoons.Add(new Platoon { FactionPlanId = _planId, Name = "1ST PLATOON", Order = 9 }); await db.SaveChangesAsync(); return 0; });

        // The check refuses it first, so nothing starts.
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(Route(), new { });
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.ReasonAsync()).Should().Be("notReady");

        // And the job itself does not rely on the check: run directly, it stops before it makes any unit.
        (await _owner.Client.PostAsync(Route("/token"), null)).EnsureSuccessStatusCode();
        Guid jobId = await _f.DbAsync(async db =>
        {
            var j = new SendJob { FactionPlanId = _planId, SenderAccountId = _owner.Id, State = SendJobState.Queued, CreatedAt = DateTimeOffset.UtcNow };
            int n = 0;
            foreach ((string key, _) in SendJobExecutor.Parts) j.Steps.Add(new SendStep { Key = key, Order = ++n });
            db.SendJobs.Add(j);
            await db.SaveChangesAsync();
            return j.Id;
        });
        using (IServiceScope scope = _f.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<SendJobExecutor>().RunAsync(jobId, default);
        SendJob job = await _f.DbAsync(db => db.SendJobs.Include(j => j.Steps).SingleAsync(j => j.Id == jobId));
        job.State.Should().Be(SendJobState.Stopped);
        job.Error.Should().Contain("Two platoons are called").And.Contain("Rename one");
        _game.Counts(TheGame()).Units.Should().Be(0, "it stopped before it made any unit");
    }
}

/// <summary>The send job, resumed by a restart (#1051): a new server finds the unfinished job and finishes it.</summary>
public class SendJobRestartTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>
{
    [Fact]
    public async Task A_job_that_was_running_when_the_server_stopped_is_finished_by_the_next_one()
    {
        string keys = Path.Combine(Path.GetTempPath(), "planning-test-keys-" + Guid.NewGuid().ToString("N"));
        var game = new FakeTrackingGame();
        var tokens = new FakeTrackingTokens();
        var config = () => new Dictionary<string, string?> { ["Send:Enabled"] = "true", ["DataProtection:KeysPath"] = keys };
        try
        {
            Guid planId;
            Person owner;
            await using (var first = new PlanningApiFactory(pg.ConnectionString, config()))
            {
                first.TrackingApi.Game = game;
                first.TrackingApi.Tokens = tokens;
                (owner, planId) = await first.NewPlanAsync();
                game.OwnerEmail = owner.Email.ToLowerInvariant();
                await SendFixture.ReadyAsync(first, owner, planId);
                // The server "stops" at the third write of the units part: the job is Running with parts 1 done.
                game.Inject("POST units", 1, Fault.DropBefore, times: 99);
                (await owner.Client.PostAsJsonAsync($"api/plans/{planId}/send", new { })).StatusCode.Should().Be(HttpStatusCode.Accepted);
                await WaitStateAsync(first, planId, SendJobState.Stopped);
                // Make it look like a crash, not a clean stop: the job and its failed part were Running when the power went.
                await first.DbAsync(async db =>
                {
                    SendJob j = await db.SendJobs.Include(x => x.Steps).SingleAsync(x => x.FactionPlanId == planId);
                    j.State = SendJobState.Running;
                    foreach (SendStep s in j.Steps.Where(s => s.State == SendStepState.Failed)) s.State = SendStepState.Running;
                    await db.SaveChangesAsync();
                    return 0;
                });
            }

            game.ClearFaults();
            await using var second = new PlanningApiFactory(pg.ConnectionString, config());
            second.TrackingApi.Game = game;
            second.TrackingApi.Tokens = tokens;
            _ = second.Services;   // the new server starts, and its runner picks up the unfinished job
            await WaitStateAsync(second, planId, SendJobState.Done);

            Guid id = game.GameIds().Should().ContainSingle().Subject;
            var c = game.Counts(id);
            (c.Units, c.Pois, c.Zones, c.Orders, c.Members).Should().Be((5, 3, 1, 1, 6), "finished once, with nothing twice");
            (await second.DbAsync(db => db.SendSteps.Where(s => s.SendJob.FactionPlanId == planId).OrderBy(s => s.Order).Select(s => s.State).ToListAsync()))
                .Should().Equal(SendStepState.Done, SendStepState.Done, SendStepState.Done, SendStepState.Done, SendStepState.Skipped, SendStepState.Done, SendStepState.Done);
        }
        finally { if (Directory.Exists(keys)) Directory.Delete(keys, true); }
    }

    private static async Task WaitStateAsync(PlanningApiFactory f, Guid planId, SendJobState state)
    {
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            SendJobState? s = await f.DbAsync(db => db.SendJobs.Where(j => j.FactionPlanId == planId).Select(j => (SendJobState?)j.State).FirstOrDefaultAsync());
            if (s == state) return;
            if (DateTime.UtcNow > until) throw new TimeoutException($"the send stayed {s}");
            await Task.Delay(100);
        }
    }
}

/// <summary>The pure rules of what Planning sends (#1051), without a database or a network.</summary>
public class TrackingSendPlanTests
{
    [Fact]
    public void The_game_name_is_the_event_and_the_side_and_never_over_120_characters()
    {
        TrackingSendPlan.GameName("OP: KESTREL RIDGE", "Raven").Should().Be("OP: KESTREL RIDGE · Raven");
        string name = TrackingSendPlan.GameName(new string('E', 200), "Raven");
        name.Length.Should().BeLessThanOrEqualTo(120);
        name.Should().EndWith(" · Raven").And.Contain("…");
    }

    [Theory]
    [InlineData("2026-12-12", "09:00", "America/Chicago", "2026-12-12T15:00:00Z")]    // winter: UTC-6
    [InlineData("2026-07-11", "09:00", "America/Chicago", "2026-07-11T14:00:00Z")]    // summer: UTC-5
    [InlineData("2026-12-12", "09:00", "UTC", "2026-12-12T09:00:00Z")]
    [InlineData("2026-03-08", "02:30", "America/Chicago", "2026-03-08T08:30:00Z")]    // the hour that does not exist: it moves to 03:30 CDT
    public void The_start_is_the_fields_own_time_as_one_instant(string date, string time, string zone, string expected) =>
        TrackingSendPlan.StartUtc(DateOnly.Parse(date), TimeOnly.Parse(time), zone).Should().Be(DateTimeOffset.Parse(expected));

    [Fact]
    public void A_start_with_something_missing_or_an_unknown_zone_is_none()
    {
        TrackingSendPlan.StartUtc(null, new TimeOnly(9, 0), "UTC").Should().BeNull();
        TrackingSendPlan.StartUtc(new DateOnly(2026, 12, 12), null, "UTC").Should().BeNull();
        TrackingSendPlan.StartUtc(new DateOnly(2026, 12, 12), new TimeOnly(9, 0), null).Should().BeNull();
        TrackingSendPlan.StartUtc(new DateOnly(2026, 12, 12), new TimeOnly(9, 0), "Mars/Olympus").Should().BeNull();
    }

    [Theory]
    [InlineData(UnitRole.PlatoonLeader, true, "PlatoonLeader")]
    [InlineData(UnitRole.SquadLeader, true, "SquadLeader")]
    [InlineData(UnitRole.Player, true, "Soldier")]
    [InlineData(UnitRole.PlatoonLeader, false, "Soldier")]
    [InlineData(UnitRole.SquadLeader, false, "Soldier")]
    public void A_role_above_Soldier_needs_a_confirmed_email(UnitRole role, bool confirmed, string expected) =>
        TrackingSendPlan.Role(role, confirmed).Should().Be(expected);

    [Fact]
    public void A_co_leader_callsign_is_theirs_else_their_name_folded_and_always_unique()
    {
        var taken = new HashSet<string> { "ATLAS" };
        TrackingSendPlan.CoLeaderCallsign("KITE", "Atlas Smith", "a@x.com", taken).Should().Be("KITE");
        TrackingSendPlan.CoLeaderCallsign(null, "Atlas Smith", "a@x.com", taken).Should().Be("ATLAS-2", "ATLAS is taken");
        TrackingSendPlan.CoLeaderCallsign(null, "Atlas Smith", "a@x.com", taken).Should().Be("ATLAS-3");
        TrackingSendPlan.CoLeaderCallsign(null, "Żubr Kowalski", "z@x.com", taken).Should().Be("ZUBR", "folded to what Tracking stores");
        TrackingSendPlan.CoLeaderCallsign(null, null, "jane.doe@gmail.com", taken).Should().NotContain("@");
        TrackingSendPlan.CoLeaderCallsign(new string('x', 40), "Pat", "p@x.com", taken).Should().Be("PAT", "an unusable roster callsign is not used");
    }

    [Fact]
    public void Polygons_compare_by_their_numbers_however_they_were_written()
    {
        JsonElement A(string s) => JsonDocument.Parse(s).RootElement;
        TrackingSendPlan.SamePolygon(A("""{"type":"Polygon","coordinates":[[[1,2],[3,4],[5,6],[1,2]]]}"""), A("""{"type":"Feature","geometry":{"type":"Polygon","coordinates":[[[1.0,2.0],[3,4],[5,6],[1,2]]]}}""")).Should().BeTrue();
        TrackingSendPlan.SamePolygon(A("""{"type":"Polygon","coordinates":[[[1,2],[3,4],[5,6],[1,2]]]}"""), A("""{"type":"Polygon","coordinates":[[[1,2],[3,4],[5,7],[1,2]]]}""")).Should().BeFalse();
    }
}
