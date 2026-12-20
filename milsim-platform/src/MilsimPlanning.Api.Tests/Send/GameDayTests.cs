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
/// G05, "Game day" (#1069).
///
/// <para>THE QUESTIONS. Before game day, does any check-in number or row leave the server, even when Tracking
/// reports one? On game day, do the counts equal what Tracking holds, state by state? Does a failed read of
/// Tracking give no guessed number? Who may ask?</para>
/// </summary>
public class GameDayTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId;
    private ReadySide _side = null!;

    private static readonly DateTimeOffset GameDay = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true" });
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        (_owner, _planId) = await _f.NewPlanAsync();
        _game.OwnerEmail = _owner.Email.ToLowerInvariant();
        _side = await SendFixture.ReadyAsync(_f, _owner, _planId);
        // These tests are the per-player page. The default is one per squad, which shows squads instead (#1207).
        (await _owner.Client.PutAsJsonAsync($"api/plans/{_planId}/send/tracking-runners", new { setting = "everyPlayer" })).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    private string Route => $"api/plans/{_planId}/send/game-day";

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

    private async Task<(JsonElement Json, string Raw)> ReadAsync()
    {
        HttpResponseMessage res = await _owner.Client.GetAsync(Route);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        string raw = await res.Content.ReadAsStringAsync();
        return (JsonDocument.Parse(raw).RootElement, raw);
    }

    private Guid GameId => _game.GameIds().Single();
    private List<string> PlayerEmails() => [.. _game.Roster(GameId).Select(r => r.Email).Where(e => !e.Equals(_owner.Email, StringComparison.OrdinalIgnoreCase))];

    [Fact]
    public async Task A_side_that_was_never_sent_has_no_rows_and_no_counts()
    {
        (JsonElement j, _) = await ReadAsync();
        j.GetProperty("sent").GetBoolean().Should().BeFalse();
        j.GetProperty("rows").GetArrayLength().Should().Be(0);
        j.GetProperty("checkedIn").ValueKind.Should().Be(JsonValueKind.Null);
        j.GetProperty("trackingEventId").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task The_view_names_the_game_in_Tracking_before_and_on_game_day_so_Open_in_Tracking_opens_it()
    {
        // #1372: the link was the Games list. Before game day nothing is read from Tracking, and the id is still there.
        await SendAsync();
        (await ReadAsync()).Json.GetProperty("trackingEventId").GetGuid().Should().Be(GameId);
        _f.Clock.SetUtcNow(GameDay);
        (await ReadAsync()).Json.GetProperty("trackingEventId").GetGuid().Should().Be(GameId);
    }

    [Fact]
    public async Task Before_game_day_no_row_and_no_count_leave_the_server_even_when_Tracking_reports_check_ins()
    {
        await SendAsync();
        _game.MarkPlayers(GameId, signedUp: true, checkedIn: true, [.. PlayerEmails()]);

        (JsonElement j, string raw) = await ReadAsync();
        j.GetProperty("sent").GetBoolean().Should().BeTrue();
        j.GetProperty("gameDay").GetBoolean().Should().BeFalse("it is 5 December and the game is on 12 December");
        j.GetProperty("rows").GetArrayLength().Should().Be(0);
        foreach (string n in new[] { "checkedIn", "notCheckedIn", "walkUps", "total" })
            j.GetProperty(n).ValueKind.Should().Be(JsonValueKind.Null, n);
        raw.Should().NotContain("noAccount").And.NotContain("\"state\"");

        // The control: on game day the same Tracking data shows, so the silence above is the rule and not a broken read.
        _f.Clock.SetUtcNow(GameDay);
        (JsonElement day, _) = await ReadAsync();
        day.GetProperty("gameDay").GetBoolean().Should().BeTrue();
        day.GetProperty("checkedIn").GetInt32().Should().Be(PlayerEmails().Count);
    }

    [Fact]
    public async Task On_game_day_the_counts_and_row_states_are_the_ones_Tracking_holds()
    {
        await SendAsync();
        List<string> emails = PlayerEmails();
        emails.Count.Should().BeGreaterThan(3, "three states need at least three players");
        _game.MarkPlayers(GameId, signedUp: true, checkedIn: true, emails[0]);
        _game.MarkPlayers(GameId, signedUp: true, checkedIn: false, emails[1]);
        // The rest keep no account.
        _f.Clock.SetUtcNow(GameDay);

        (JsonElement j, _) = await ReadAsync();
        JsonElement[] rows = [.. j.GetProperty("rows").EnumerateArray()];
        rows.Length.Should().Be(j.GetProperty("total").GetInt32());
        rows.Count(r => r.GetProperty("state").GetString() == "checkedIn").Should().Be(1);
        rows.Count(r => r.GetProperty("state").GetString() == "notCheckedIn").Should().Be(1);
        rows.Count(r => r.GetProperty("state").GetString() == "noAccount").Should().Be(rows.Length - 2);
        j.GetProperty("checkedIn").GetInt32().Should().Be(1);
        j.GetProperty("notCheckedIn").GetInt32().Should().Be(rows.Length - 1);
        j.GetProperty("checkedIn").GetInt32().Should().Be(_game.Roster(GameId).Count(r => r.Email == emails[0]));
        // A row that matches a Planning player carries the id the resend needs.
        rows.Where(r => r.GetProperty("playerId").ValueKind == JsonValueKind.String).Should().NotBeEmpty();
    }

    [Fact]
    public async Task A_person_only_Tracking_knows_is_a_row_with_no_player_id_and_a_walk_up_count_comes_from_the_code()
    {
        await SendAsync();
        _game.AddMember(GameId, "walker@example.com", "WALKER", "Soldier");
        _game.UseWalkUpCode(GameId, 3);
        _f.Clock.SetUtcNow(GameDay);

        (JsonElement j, _) = await ReadAsync();
        JsonElement walker = j.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("callsign").GetString() == "WALKER");
        walker.GetProperty("playerId").ValueKind.Should().Be(JsonValueKind.Null);
        j.GetProperty("walkUps").GetInt32().Should().Be(3);
    }

    [Fact]
    public async Task After_an_update_the_walk_up_count_still_comes_from_the_send_that_made_the_code()
    {
        await SendAsync();
        _game.UseWalkUpCode(GameId, 5);
        _f.Clock.SetUtcNow(GameDay);
        (await ReadAsync()).Json.GetProperty("walkUps").GetInt32().Should().Be(5, "control: the count is right before any update");

        await UpdateCallsignAsync();
        _f.Clock.SetUtcNow(GameDay.AddMinutes(10));
        (await ReadAsync()).Json.GetProperty("walkUps").GetInt32().Should().Be(5, "an update job has no code, and must not be the job G05 reads");
    }

    /// <summary>One update of one player's callsign, run to the end. The clock moves first so the update finishes after the send (#1294).</summary>
    private async Task UpdateCallsignAsync()
    {
        await _f.DbAsync(async db => { (await db.EventPlayers.SingleAsync(x => x.FactionPlanId == _planId && x.Email == "larry@example.com")).Callsign = "LARRY2"; await db.SaveChangesAsync(); return 0; });
        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send/update", new { keys = new[] { "callsign:larry@example.com" }, choices = new { } })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            HttpResponseMessage res = await _owner.Client.GetAsync($"api/plans/{_planId}/send");
            if (res.StatusCode == HttpStatusCode.OK && (await res.JsonAsync()).GetProperty("state").GetString() is "done" or "stopped") return;
            DateTime.UtcNow.Should().BeBefore(until, "the update should end");
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task When_Tracking_cannot_be_read_on_game_day_no_number_is_guessed()
    {
        await SendAsync();
        _f.Clock.SetUtcNow(GameDay);
        _game.Inject("GET events/{id}", 0, Fault.Error500);

        (JsonElement j, _) = await ReadAsync();
        j.GetProperty("read").GetString().Should().Be("unavailable");
        j.GetProperty("readProblem").GetString().Should().NotBeNullOrEmpty();
        j.GetProperty("checkedIn").ValueKind.Should().Be(JsonValueKind.Null);
        j.GetProperty("rows").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Only_a_leader_may_read_it_and_a_player_and_a_stranger_get_nothing()
    {
        await SendAsync();
        _f.Clock.SetUtcNow(GameDay);
        (await _owner.Client.GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.OK, "control: the owner can");
        (await _side.Atlas.Client.GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.OK, "control: a co-leader can");
        (await _side.Dana.Client.GetAsync(Route)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        Person stranger = await _f.PersonAsync();
        (await stranger.Client.GetAsync(Route)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }

    // ---- T4, path B: who passed the gate (M3 review M4, #1091) ----

    private static readonly DateTimeOffset ScannedAt = new(2026, 12, 12, 12, 3, 0, TimeSpan.Zero);
    private const string ScannedText = "2026-12-12T12:03:00";

    /// <summary>Set before the first call that reads /meta: Planning caches the answer for five minutes.</summary>
    private void TrackingLists(bool gateScan) =>
        _f.TrackingApi.On("GET meta", 200, JsonSerializer.Serialize(new { apiVersion = "1.0.6", features = new[] { "me", "joinCodes.kind" }.Concat(gateScan ? ["members.gateScan"] : []) }));

    [Fact]
    public async Task With_the_feature_a_scanned_player_shows_as_through_the_gate_and_the_mark_is_apart_from_check_in()
    {
        TrackingLists(gateScan: true);
        await SendAsync();
        List<string> emails = PlayerEmails();
        _game.MarkGate(GameId, ScannedAt, emails[0]);   // No phone, no account: path B.
        _game.MarkPlayers(GameId, signedUp: true, checkedIn: true, emails[1]);   // Phone only: no gate mark.
        _f.Clock.SetUtcNow(GameDay);

        (JsonElement j, _) = await ReadAsync();
        j.GetProperty("gateScan").GetBoolean().Should().BeTrue();
        j.GetProperty("throughGate").GetInt32().Should().Be(1);
        JsonElement[] rows = [.. j.GetProperty("rows").EnumerateArray()];
        JsonElement scanned = rows.Single(r => r.GetProperty("gateScannedAt").ValueKind == JsonValueKind.String);
        scanned.GetProperty("gateScannedAt").GetDateTimeOffset().Should().Be(ScannedAt);
        scanned.GetProperty("state").GetString().Should().Be("noAccount", "a gate mark is not a check-in");
        JsonElement phone = rows.Single(r => r.GetProperty("state").GetString() == "checkedIn");
        phone.GetProperty("gateScannedAt").ValueKind.Should().Be(JsonValueKind.Null, "a phone check-in is not a gate mark");
        j.GetProperty("checkedIn").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Before_game_day_with_the_feature_no_gate_data_leaves_the_server()
    {
        TrackingLists(gateScan: true);
        await SendAsync();
        _game.MarkGate(GameId, ScannedAt, [.. PlayerEmails()]);

        (JsonElement j, string raw) = await ReadAsync();
        j.GetProperty("gameDay").GetBoolean().Should().BeFalse();
        j.GetProperty("throughGate").ValueKind.Should().Be(JsonValueKind.Null);
        raw.Should().NotContain(ScannedText);
        // Control: on game day the same marks show.
        _f.Clock.SetUtcNow(GameDay);
        (await ReadAsync()).Raw.Should().Contain(ScannedText);
    }

    [Theory]
    [InlineData(false)]   // Tracking sends the field, but /meta does not list the feature: Planning shows nothing.
    [InlineData(true)]    // An old Tracking: the field is not there at all.
    public async Task Without_the_feature_the_view_is_unchanged_and_shows_no_gate_data(bool oldTracking)
    {
        TrackingLists(gateScan: false);
        _game.OldTracking = oldTracking;
        await SendAsync();
        List<string> emails = PlayerEmails();
        _game.MarkGate(GameId, ScannedAt, emails[0]);
        _game.MarkPlayers(GameId, signedUp: true, checkedIn: true, emails[1]);
        _f.Clock.SetUtcNow(GameDay);

        (JsonElement j, string raw) = await ReadAsync();
        j.GetProperty("gateScan").GetBoolean().Should().BeFalse();
        j.GetProperty("throughGate").ValueKind.Should().Be(JsonValueKind.Null);
        j.GetProperty("rows").EnumerateArray().Should().OnlyContain(r => r.GetProperty("gateScannedAt").ValueKind == JsonValueKind.Null);
        raw.Should().NotContain(ScannedText);
        // The rest is as before.
        j.GetProperty("checkedIn").GetInt32().Should().Be(1);
        j.GetProperty("rows").GetArrayLength().Should().Be(j.GetProperty("total").GetInt32()).And.Be(emails.Count + 1, "the players and the game owner");
    }

    [Fact]
    public async Task A_plain_player_never_sees_gate_data_for_others()
    {
        TrackingLists(gateScan: true);
        await SendAsync();
        _game.MarkGate(GameId, ScannedAt, [.. PlayerEmails()]);
        _f.Clock.SetUtcNow(GameDay);

        string owner = await (await _owner.Client.GetAsync(Route)).Content.ReadAsStringAsync();
        owner.Should().Contain(ScannedText, "control: a leader sees the marks, so the silence below is the rule");
        foreach (Person p in new[] { _side.Dana, await _f.PersonAsync() })
        {
            HttpResponseMessage res = await p.Client.GetAsync(Route);
            res.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
            (await res.Content.ReadAsStringAsync()).Should().NotContain(ScannedText).And.NotContain("gateScannedAt");
        }
    }
}
