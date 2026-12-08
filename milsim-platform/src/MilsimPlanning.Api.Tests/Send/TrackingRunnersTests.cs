using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Email;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// Who runs BLUFOR Tracking on a side (#1207).
///
/// <para>THE QUESTIONS. Does the setting exist with the right default, and may only a leader change it? Does
/// each of the three values change who gets the app email and who gets the event email? Does G03 count squads
/// with a tracker (and name the leader of one without) unless every player runs Tracking? Does the send check
/// never block on players who will not run Tracking?</para>
///
/// <para>THE SIDE. <see cref="SendFixture"/>: Dana leads Viper (confirmed). Sam leads a platoon, with no squad.
/// Kai is a player in Cobra, which has no leader. Larry has no unit. So under "one per squad" Viper is covered by
/// its leader and Cobra is not, until Kai is marked.</para>
/// </summary>
public class TrackingRunnersTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private const string AppMail = "is in BLUFOR Tracking";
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
        // We mail confirmed players only (M1c review M7). The ready side leaves these three unconfirmed, as an import does.
        foreach (string e in new[] { "sam@example.com", "kai@example.com", "larry@example.com" }) await SendFixture.ConfirmRowAsync(_f, _planId, e);
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    private string Route(string path) => $"api/plans/{_planId}/send/{path}";

    private async Task SetAsync(string setting) =>
        (await _owner.Client.PutAsJsonAsync(Route("tracking-runners"), new { setting })).StatusCode.Should().Be(HttpStatusCode.OK);

    private Task<Guid> RowOf(string email) => _f.DbAsync(db => db.EventPlayers.Where(p => p.FactionPlanId == _planId && p.Email == email).Select(p => p.Id).SingleAsync());

    private async Task MarkAsync(string email)
    {
        Guid id = await RowOf(email);
        (await _owner.Client.PutAsJsonAsync(Route($"trackers/{id}"), new { isTracker = true })).StatusCode.Should().Be(HttpStatusCode.OK);
    }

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

    private IEnumerable<string> AppMailTo() => _f.Email.Sent.Where(m => m.Subject.Contains(AppMail)).Select(m => m.To.ToLowerInvariant());
    private IEnumerable<string> EventMailTo() => _f.Email.Sent.Where(m => m.Subject.Contains("you are on Raven")).Select(m => m.To.ToLowerInvariant());

    private async Task<JsonElement> StatusAsync()
    {
        HttpResponseMessage res = await _owner.Client.GetAsync(Route("tracking"));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return await res.JsonAsync();
    }

    // ── The setting ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_new_plan_defaults_to_one_per_squad_and_a_leader_can_change_it()
    {
        (Person owner, Guid fresh) = await _f.NewPlanAsync();
        (await owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{fresh}/send/tracking-runners")).GetProperty("setting").GetString().Should().Be("onePerSquad");

        await SetAsync("leadersOnly");
        (await _owner.Client.GetFromJsonAsync<JsonElement>(Route("tracking-runners"))).GetProperty("setting").GetString().Should().Be("leadersOnly");
        (await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.TrackingRunners).SingleAsync())).Should().Be(TrackingRunners.LeadersOnly);

        (await _owner.Client.PutAsJsonAsync(Route("tracking-runners"), new { setting = "nobody" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_player_cannot_read_or_change_the_setting_or_mark_a_tracker_and_the_owner_can()
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId, "Pat Player", "PAT", UnitRole.Player);
        Guid row = await RowOf("kai@example.com");
        int refused = 0;
        foreach (HttpResponseMessage res in new[]
        {
            await player.Client.GetAsync(Route("tracking-runners")),
            await player.Client.PutAsJsonAsync(Route("tracking-runners"), new { setting = "everyPlayer" }),
            await player.Client.PutAsJsonAsync(Route($"trackers/{row}"), new { isTracker = true }),
        })
        {
            res.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
            refused++;
        }
        refused.Should().Be(3, "all three routes were tried");
        (await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.TrackingRunners).SingleAsync())).Should().Be(TrackingRunners.EveryPlayer, "the refused change did nothing");
        (await _f.DbAsync(db => db.EventPlayers.Where(p => p.Id == row).Select(p => p.IsTracker).SingleAsync())).Should().BeFalse();

        // The control: the owner reaches the same three routes.
        (await _owner.Client.GetAsync(Route("tracking-runners"))).StatusCode.Should().Be(HttpStatusCode.OK);
        await SetAsync("everyPlayer");
        await MarkAsync("kai@example.com");
    }

    // ── The email ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Every_player_gets_the_app_email_and_nobody_the_event_email()
    {
        await SetAsync("everyPlayer");
        await SendAsync();
        AppMailTo().Should().BeEquivalentTo([_side.Dana.Email.ToLowerInvariant(), "sam@example.com", "kai@example.com", "larry@example.com"]);
        EventMailTo().Should().BeEmpty();
    }

    [Fact]
    public async Task One_per_squad_sends_the_app_email_to_leaders_and_marked_trackers_and_the_event_email_to_the_rest()
    {
        await SetAsync("onePerSquad");
        await MarkAsync("larry@example.com");
        await SendAsync();
        AppMailTo().Should().BeEquivalentTo([_side.Dana.Email.ToLowerInvariant(), "sam@example.com", "larry@example.com"]);
        EventMailTo().Should().BeEquivalentTo(["kai@example.com"]);

        OutgoingEmail eventMail = _f.Email.Sent.Single(m => m.To == "kai@example.com");
        eventMail.Text.Should().Contain("optional").And.NotContain("apps.example.invalid").And.NotContain("play.example.invalid");
        eventMail.Html.Should().NotContain("apps.example.invalid");
        eventMail.Text.Should().NotContainEquivalentOf("onePerSquad").And.NotContainEquivalentOf("leaders only").And.NotContainEquivalentOf("setting");
    }

    [Fact]
    public async Task Leaders_only_ignores_a_mark_and_sends_the_app_email_to_leaders_only()
    {
        await SetAsync("leadersOnly");
        await MarkAsync("kai@example.com");
        await SendAsync();
        AppMailTo().Should().BeEquivalentTo([_side.Dana.Email.ToLowerInvariant(), "sam@example.com"]);
        EventMailTo().Should().BeEquivalentTo(["kai@example.com", "larry@example.com"]);
    }

    [Fact]
    public async Task A_resend_follows_the_setting()
    {
        await SetAsync("leadersOnly");
        await SendAsync();
        Guid kai = await RowOf("kai@example.com");
        _f.Clock.Advance(TimeSpan.FromMinutes(5));
        (await _owner.Client.PostAsync(Route($"emails/{kai}/resend"), null)).StatusCode.Should().Be(HttpStatusCode.OK);
        EventMailTo().Count(t => t == "kai@example.com").Should().Be(2, "a resend to a person who does not run Tracking is the event email again");
        AppMailTo().Should().NotContain("kai@example.com");
    }

    // ── M1c review M8: mark a tracker before the send, and mail them after it ───────────────────

    [Fact]
    public async Task G01_can_list_the_squads_with_no_tracker_and_the_confirmed_people_to_mark_before_any_send()
    {
        await SetAsync("onePerSquad");
        // An address from a ticket export, in Cobra. They are not confirmed, so the send mails them nothing: marking them would do nothing.
        Guid ticket = await _f.AddRosterRowAsync(_planId, "ticket@example.com", "Tia Ticket", "TICKET");
        await _f.DbAsync(async db => { (await db.EventPlayers.SingleAsync(p => p.Id == ticket)).SquadId = _side.CobraSquad; await db.SaveChangesAsync(); return 0; });

        JsonElement view = await _owner.Client.GetFromJsonAsync<JsonElement>(Route("tracking-runners"));
        JsonElement cobra = view.GetProperty("coverage").GetProperty("squads").EnumerateArray().Single(s => s.GetProperty("squad").GetString() == "1-2 Cobra");
        cobra.GetProperty("covered").GetBoolean().Should().BeFalse();
        string[] names = [.. cobra.GetProperty("members").EnumerateArray().Select(m => m.GetProperty("name").GetString()!)];
        names.Should().Contain("KITE", "control: a confirmed player is offered");
        names.Should().NotContain("TICKET", "an unconfirmed person gets no app mail, so they are not offered");

        // The mark made here is the one the send reads: Kai gets the app mail in the first send.
        await MarkAsync("kai@example.com");
        (await _owner.Client.GetFromJsonAsync<JsonElement>(Route("tracking-runners"))).GetProperty("coverage").GetProperty("covered").GetInt32().Should().Be(2);
        await SendAsync();
        AppMailTo().Should().Contain("kai@example.com");

        await SetAsync("everyPlayer");
        (await _owner.Client.GetFromJsonAsync<JsonElement>(Route("tracking-runners"))).GetProperty("coverage").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_player_cannot_read_the_squad_list_that_G01_uses_and_a_leader_can()
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId, "Pat Player", "PAT", UnitRole.Player);
        (await player.Client.GetAsync(Route("tracking-runners"))).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await _owner.Client.GetAsync(Route("tracking-runners"))).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_tracker_marked_after_the_send_gets_the_app_mail_on_a_resend_and_not_before()
    {
        await SetAsync("onePerSquad");
        await SendAsync();
        EventMailTo().Should().Contain("kai@example.com", "Kai ran no tracker at the send, so they got the event mail");
        AppMailTo().Should().NotContain("kai@example.com");

        await MarkAsync("kai@example.com");
        AppMailTo().Should().NotContain("kai@example.com", "marking changes a flag and mails nobody: the UI offers the mail");

        _f.Clock.Advance(TimeSpan.FromMinutes(2));
        (await _owner.Client.PostAsync(Route($"emails/{await RowOf("kai@example.com")}/resend"), null)).StatusCode.Should().Be(HttpStatusCode.OK);
        AppMailTo().Should().Contain("kai@example.com");
        _f.Email.Sent.Single(m => m.To == "kai@example.com" && m.Subject.Contains(AppMail)).Text.Should().Contain("apps.example.invalid");
    }

    // ── G03 ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task G03_counts_squads_with_a_tracker_and_names_the_leader_of_one_without_when_the_setting_is_per_squad()
    {
        await SetAsync("onePerSquad");
        await SendAsync();
        JsonElement j = await StatusAsync();
        JsonElement c = j.GetProperty("coverage");
        c.GetProperty("basis").GetString().Should().Be("tracking");
        c.GetProperty("total").GetInt32().Should().Be(2);
        c.GetProperty("covered").GetInt32().Should().Be(1);
        JsonElement viper = c.GetProperty("squads").EnumerateArray().Single(s => s.GetProperty("squad").GetString() == "1-1 Viper");
        JsonElement cobra = c.GetProperty("squads").EnumerateArray().Single(s => s.GetProperty("squad").GetString() == "1-2 Cobra");
        viper.GetProperty("covered").GetBoolean().Should().BeTrue();
        cobra.GetProperty("covered").GetBoolean().Should().BeFalse("Kai is a plain player and nobody marked them");
        // The per-player counts are the people who got the app email: Dana and Sam.
        j.GetProperty("emailed").GetInt32().Should().Be(2);

        // The control: marking Kai covers Cobra.
        await MarkAsync("kai@example.com");
        JsonElement after = (await StatusAsync()).GetProperty("coverage");
        after.GetProperty("covered").GetInt32().Should().Be(2);
        after.GetProperty("squads").EnumerateArray().Should().OnlyContain(s => s.GetProperty("covered").GetBoolean());
    }

    [Fact]
    public async Task G03_names_the_squad_leader_of_an_uncovered_squad()
    {
        await SetAsync("onePerSquad");
        await SendAsync();
        // Dana is Viper's leader. Take her out of the game in Tracking: Viper then has none, and her name is the one to ask.
        Guid game = _game.GameIds().Single();
        _game.RemovePlayer(game, _side.Dana.Email.ToLowerInvariant());
        JsonElement viper = (await StatusAsync()).GetProperty("coverage").GetProperty("squads").EnumerateArray().Single(s => s.GetProperty("squad").GetString() == "1-1 Viper");
        viper.GetProperty("covered").GetBoolean().Should().BeFalse("her email is not in Tracking's roster any more");
        viper.GetProperty("leader").GetString().Should().Be("VIPER");
    }

    [Fact]
    public async Task G03_leaders_only_ignores_marks_and_every_player_keeps_the_per_player_counts_with_no_coverage()
    {
        await SetAsync("leadersOnly");
        await MarkAsync("kai@example.com");
        await SendAsync();
        JsonElement leaders = await StatusAsync();
        leaders.GetProperty("coverage").GetProperty("covered").GetInt32().Should().Be(1, "a mark does not count when only leaders run it");
        leaders.GetProperty("runners").GetString().Should().Be("leadersOnly");

        await SetAsync("everyPlayer");
        JsonElement every = await StatusAsync();
        every.GetProperty("coverage").ValueKind.Should().Be(JsonValueKind.Null);
        every.GetProperty("emailed").GetInt32().Should().Be(4);
        every.GetProperty("players").GetArrayLength().Should().Be(4);
    }

    // ── G05 game day ────────────────────────────────────────────────────────────────────────────

    private static readonly DateTimeOffset GameDay = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    private async Task<JsonElement> GameDayAsync()
    {
        HttpResponseMessage res = await _owner.Client.GetAsync(Route("game-day"));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return await res.JsonAsync();
    }

    [Fact]
    public async Task G05_shows_squads_with_a_tracker_and_no_per_player_rows_when_the_setting_is_per_squad()
    {
        await SetAsync("onePerSquad");
        await SendAsync();
        _f.Clock.SetUtcNow(GameDay);
        JsonElement j = await GameDayAsync();
        j.GetProperty("runners").GetString().Should().Be("onePerSquad");
        j.GetProperty("rows").GetArrayLength().Should().Be(0, "per-player rows are for the every-player setting");
        j.GetProperty("checkedIn").ValueKind.Should().Be(JsonValueKind.Null);
        JsonElement c = j.GetProperty("coverage");
        c.GetProperty("covered").GetInt32().Should().Be(1);
        c.GetProperty("total").GetInt32().Should().Be(2);
        JsonElement cobra = c.GetProperty("squads").EnumerateArray().Single(s => s.GetProperty("squad").GetString() == "1-2 Cobra");
        cobra.GetProperty("covered").GetBoolean().Should().BeFalse();
        cobra.GetProperty("leaderPlayerId").ValueKind.Should().Be(JsonValueKind.Null, "Cobra has no squad leader, so there is nobody to resend to");
        cobra.GetProperty("members").EnumerateArray().Should().NotBeEmpty("the page offers the squad's people to mark");

        // The control: marking Kai covers Cobra, so the page answers from the setting and not from a fixed list.
        await MarkAsync("kai@example.com");
        (await GameDayAsync()).GetProperty("coverage").GetProperty("covered").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task G05_counts_a_squad_as_covered_only_when_its_tracker_is_in_Trackings_roster()
    {
        await SetAsync("leadersOnly");
        await SendAsync();
        _f.Clock.SetUtcNow(GameDay);
        (await GameDayAsync()).GetProperty("coverage").GetProperty("squads").EnumerateArray()
            .Single(s => s.GetProperty("squad").GetString() == "1-1 Viper").GetProperty("covered").GetBoolean().Should().BeTrue();
        _game.RemovePlayer(_game.GameIds().Single(), _side.Dana.Email.ToLowerInvariant());
        JsonElement viper = (await GameDayAsync()).GetProperty("coverage").GetProperty("squads").EnumerateArray().Single(s => s.GetProperty("squad").GetString() == "1-1 Viper");
        viper.GetProperty("covered").GetBoolean().Should().BeFalse("Tracking no longer lists her");
        // A resend goes to the squad's leader: the row carries the leader's player id, and it is the one the resend route accepts.
        viper.GetProperty("leaderPlayerId").GetGuid().Should().Be(await RowOf(_side.Dana.Email));
        (await _owner.Client.PostAsync(Route($"emails/{viper.GetProperty("leaderPlayerId").GetGuid()}/resend"), null)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task G05_before_game_day_sends_no_coverage_even_when_the_setting_is_per_squad()
    {
        await SetAsync("onePerSquad");
        await SendAsync();
        JsonElement j = await GameDayAsync();
        j.GetProperty("gameDay").GetBoolean().Should().BeFalse();
        j.GetProperty("coverage").ValueKind.Should().Be(JsonValueKind.Null);
        _f.Clock.SetUtcNow(GameDay);
        (await GameDayAsync()).GetProperty("coverage").ValueKind.Should().Be(JsonValueKind.Object, "control: game day shows it");
    }

    // ── The check ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_send_check_lists_squads_with_no_tracker_and_never_blocks_the_send_on_them()
    {
        await SetAsync("onePerSquad");
        JsonElement check = await _owner.Client.GetFromJsonAsync<JsonElement>(Route("check"));
        check.GetProperty("canSend").GetBoolean().Should().BeTrue("a squad with no tracker is a thing to look at, not a block");
        JsonElement row = check.GetProperty("recommended").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "trackers");
        row.GetProperty("state").GetString().Should().Be("warn");
        row.GetProperty("items").EnumerateArray().Select(i => i.GetString()).Should().ContainSingle(i => i!.StartsWith("1-2 Cobra"));
        check.GetProperty("preview").EnumerateArray().Single(p => p.GetProperty("key").GetString() == "runners")
            .GetProperty("detail").GetString().Should().Contain("At least one per squad");

        await MarkAsync("kai@example.com");
        (await _owner.Client.GetFromJsonAsync<JsonElement>(Route("check"))).GetProperty("recommended").EnumerateArray()
            .Should().NotContain(r => r.GetProperty("key").GetString() == "trackers", "marking Kai covers the last squad");

        await SetAsync("everyPlayer");
        (await _owner.Client.GetFromJsonAsync<JsonElement>(Route("check"))).GetProperty("recommended").EnumerateArray()
            .Should().NotContain(r => r.GetProperty("key").GetString() == "trackers");
    }
}
