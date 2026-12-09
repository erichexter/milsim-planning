using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// G03, the side in Tracking (#1056).
///
/// <para>THE QUESTIONS. Before game day, does any number leave the server that Tracking cannot really know
/// (a "signed in" or "checked in" count)? Does the page say In Tracking, then Live in Tracking? Does it show
/// the walk-up code's use and expiry and never the code? Do the counts match what Tracking and Planning
/// hold? Does a failed read of Tracking still show Planning's own numbers? Who may ask?</para>
/// </summary>
public class TrackingStatusTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    private string Route => $"api/plans/{_planId}/send/tracking";

    private async Task SendAsync()
    {
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            HttpResponseMessage res = await _owner.Client.GetAsync($"api/plans/{_planId}/send");
            if (res.StatusCode == HttpStatusCode.OK)
            {
                string state = (await res.JsonAsync()).GetProperty("state").GetString()!;
                if (state == "done") return;
                if (state == "stopped" || DateTime.UtcNow > until) throw new InvalidOperationException("send " + state);
            }
            await Task.Delay(100);
        }
    }

    private async Task<(JsonElement Json, string Raw)> ReadAsync(Person? who = null)
    {
        HttpResponseMessage res = await (who ?? _owner).Client.GetAsync(Route);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        string raw = await res.Content.ReadAsStringAsync();
        return (JsonDocument.Parse(raw).RootElement, raw);
    }

    private IEnumerable<string> LiveEmails() => _game.Roster(_game.GameIds().Single()).Select(r => r.Email);

    [Fact]
    public async Task A_side_that_was_never_sent_says_so_and_has_no_numbers()
    {
        (JsonElement j, _) = await ReadAsync();
        j.GetProperty("sent").GetBoolean().Should().BeFalse();
        j.GetProperty("inTracking").ValueKind.Should().Be(JsonValueKind.Null);
        j.GetProperty("players").GetArrayLength().Should().Be(0);
        j.GetProperty("trackingEventId").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task After_the_send_the_view_names_the_game_in_Tracking_so_Open_in_Tracking_opens_it()
    {
        // #1372: "Open in Tracking" opened the Games list. The page needs the game's id to link the game.
        await SendAsync();
        (JsonElement j, _) = await ReadAsync();
        j.GetProperty("trackingEventId").GetGuid().Should().Be(_game.GameIds().Single());
    }

    [Fact]
    public async Task After_the_send_the_counts_are_what_Tracking_and_Planning_hold_and_the_state_word_is_In_Tracking()
    {
        await SendAsync();
        (JsonElement j, _) = await ReadAsync();
        j.GetProperty("sent").GetBoolean().Should().BeTrue();
        j.GetProperty("stateWord").GetString().Should().Be("In Tracking");
        j.GetProperty("read").GetString().Should().Be("ok");

        int live = LiveEmails().Count();
        live.Should().BeGreaterThan(4, "the count is only meaningful if the game has more than the four players");
        j.GetProperty("inTracking").GetInt32().Should().Be(live);
        // Only Dana is mailed: she confirmed. Sam, Kai and Larry are in the game with no role, and get no mail (M1c review M7). The sender owns the game and is not mailed.
        j.GetProperty("emailed").GetInt32().Should().Be(1);
        // Sam, kai and larry have no confirmed account, so Tracking got them with no leader role. Dana confirmed.
        j.GetProperty("notConfirmed").GetInt32().Should().Be(3);
        j.GetProperty("players").GetArrayLength().Should().Be(1);
        j.GetProperty("players").EnumerateArray().Should().OnlyContain(p => p.GetProperty("email").GetString() == "sent");
    }

    [Fact]
    public async Task Before_game_day_no_signed_in_or_checked_in_number_leaves_the_server_even_when_Tracking_reports_one()
    {
        await SendAsync();
        Guid id = _game.GameIds().Single();
        _game.MarkPlayers(id, signedUp: true, checkedIn: true, [.. LiveEmails()]);

        (JsonElement j, string raw) = await ReadAsync();
        j.GetProperty("gameDay").ValueKind.Should().Be(JsonValueKind.Null, "it is 5 December and the game is on 12 December");
        raw.Should().NotContainEquivalentOf("signedIn").And.NotContainEquivalentOf("signedUp").And.NotContainEquivalentOf("checkedIn");

        // The control: on game day the same data shows, so the silence above is the rule and not a broken read.
        _f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero));
        (JsonElement day, _) = await ReadAsync();
        day.GetProperty("gameDay").GetProperty("checkedIn").GetInt32().Should().Be(LiveEmails().Count());
        day.GetProperty("gameDay").GetProperty("total").GetInt32().Should().Be(LiveEmails().Count());
    }

    [Fact]
    public async Task The_state_word_follows_the_game_in_Tracking()
    {
        await SendAsync();
        Guid id = _game.GameIds().Single();
        foreach ((string tracking, string word) in new[] { ("Scheduled", "In Tracking"), ("Active", "Live in Tracking"), ("Paused", "Live in Tracking"), ("Ended", "Ended in Tracking") })
        {
            _game.SetState(id, tracking);
            (await ReadAsync()).Json.GetProperty("stateWord").GetString().Should().Be(word, tracking);
        }
    }

    [Fact]
    public async Task The_walk_up_code_shows_its_use_expiry_and_the_join_link_the_send_kept()
    {
        await SendAsync();
        Guid id = _game.GameIds().Single();
        _game.UseWalkUpCode(id, 3);
        string code = _game.JoinCodes(id).Single().Id.ToString("N")[..6];

        (JsonElement j, string raw) = await ReadAsync();
        JsonElement w = j.GetProperty("walkUp");
        w.GetProperty("uses").GetInt32().Should().Be(3);
        w.GetProperty("maxUses").GetInt32().Should().Be(7);
        w.GetProperty("expiresAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 12, 13, 15, 0, 0, TimeSpan.Zero));
        // #1271: Planning made the code, so it shows the link the send kept (board G03), not just Tracking's 4-character hint.
        w.GetProperty("joinUrl").GetString().Should().Be("https://example.invalid/join?c=WALK-" + code);
        // Kept sealed: the database holds no clear code.
        SendJob job = await _f.DbAsync(db => db.SendJobs.SingleAsync(j => j.FactionPlanId == _planId));
        job.JoinLinkCipher.Should().NotBeNullOrEmpty().And.NotContain("WALK-");
    }

    [Fact]
    public async Task A_sealed_link_that_does_not_open_shows_no_link_and_no_error()
    {
        await SendAsync();
        await _f.DbAsync(async db => { (await db.SendJobs.SingleAsync(j => j.FactionPlanId == _planId)).JoinLinkCipher = "not-a-sealed-value"; await db.SaveChangesAsync(); return 0; });
        (JsonElement j, _) = await ReadAsync();
        j.GetProperty("walkUp").GetProperty("joinUrl").ValueKind.Should().Be(JsonValueKind.Null);
        j.GetProperty("walkUp").GetProperty("uses").GetInt32().Should().BeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task When_Tracking_cannot_be_read_the_page_still_shows_what_Planning_holds()
    {
        await SendAsync();
        await _f.DbAsync(async db => { foreach (SenderToken t in await db.SenderTokens.ToListAsync()) t.RevokedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); return 0; });

        (JsonElement j, _) = await ReadAsync();
        j.GetProperty("read").GetString().Should().Be("unavailable");
        j.GetProperty("readProblem").GetString().Should().NotBeNullOrEmpty();
        j.GetProperty("inTracking").ValueKind.Should().Be(JsonValueKind.Null, "no number is guessed");
        j.GetProperty("gameDay").ValueKind.Should().Be(JsonValueKind.Null);
        j.GetProperty("emailed").GetInt32().Should().Be(1, "Planning's own count does not need Tracking");
    }

    [Fact]
    public async Task A_game_that_Tracking_does_not_answer_for_shows_unavailable_not_an_error()
    {
        await SendAsync();
        _game.Inject("GET events/{id}", 0, Fault.Error500);
        (JsonElement j, _) = await ReadAsync();
        j.GetProperty("read").GetString().Should().Be("unavailable");
        j.GetProperty("emailed").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Changes_made_after_the_send_are_counted_by_kind_and_none_before_it()
    {
        await SendAsync();
        (await ReadAsync()).Json.GetProperty("pending").GetArrayLength().Should().Be(0, "nothing changed since the send");

        _f.Clock.Advance(TimeSpan.FromMinutes(5));
        (await _owner.Client.PutAsJsonAsync($"api/plans/{_planId}/map/grid", new { mode = "Military", cellMeters = 200 })).EnsureSuccessStatusCode();
        (JsonElement j, _) = await ReadAsync();
        JsonElement[] pending = [.. j.GetProperty("pending").EnumerateArray()];
        pending.Should().ContainSingle(p => p.GetProperty("kind").GetString() == "map" && p.GetProperty("count").GetInt32() == 1);
    }

    [Fact]
    public async Task An_update_that_sent_a_change_clears_it_from_the_card_and_an_unsent_change_stays()
    {
        await SendAsync();
        _f.Clock.Advance(TimeSpan.FromMinutes(5));
        // The roster edit leaves a row in the activity log, as the real edit does; the old card counted those rows.
        await _f.DbAsync(async db =>
        {
            (await db.EventPlayers.SingleAsync(x => x.FactionPlanId == _planId && x.Email == "larry@example.com")).Callsign = "LARRY2";
            db.PlanActivities.Add(new PlanActivity { FactionPlanId = _planId, AccountId = _owner.Id, Action = "roster.imported", Via = "web", At = _f.Clock.GetUtcNow() });
            await db.SaveChangesAsync();
            return 0;
        });
        (await _owner.Client.PutAsJsonAsync($"api/plans/{_planId}/map/grid", new { mode = "Military", cellMeters = 200 })).EnsureSuccessStatusCode();
        (JsonElement before, _) = await ReadAsync();
        string[] kinds(JsonElement j) => [.. j.GetProperty("pending").EnumerateArray().Select(p => p.GetProperty("kind").GetString()!)];
        kinds(before).Should().Contain(["roster", "map"], "control: both changes are waiting before the update");

        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send/update", new { keys = new[] { "callsign:larry@example.com" }, choices = new { } })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while ((await (await _owner.Client.GetAsync($"api/plans/{_planId}/send")).JsonAsync()).GetProperty("state").GetString() is not ("done" or "stopped"))
        {
            DateTime.UtcNow.Should().BeBefore(until, "the update should end");
            await Task.Delay(100);
        }

        (JsonElement after, _) = await ReadAsync();
        kinds(after).Should().NotContain("roster", "the update sent the roster change, so Tracking has it");
        kinds(after).Should().Contain("map", "the grid change was not sent");
    }

    [Fact]
    public async Task Only_a_leader_may_read_it_and_a_player_and_a_stranger_get_nothing()
    {
        await SendAsync();
        (await _owner.Client.GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.OK, "control: the owner can");
        (await _side.Atlas.Client.GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.OK, "control: a co-leader can");
        (await _side.Dana.Client.GetAsync(Route)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        Person stranger = await _f.PersonAsync();
        (await stranger.Client.GetAsync(Route)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }
}
