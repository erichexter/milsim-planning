using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Plans;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// The <c>send_to_tracking</c> MCP tool (#1058), against <see cref="FakeTrackingGame"/>: a Tracking with
/// state, under the real client. NO TEST HERE CAN REACH A REAL TRACKING.
///
/// <para>THE QUESTIONS. Can anything reach Tracking without a valid confirm token? Does the preview send,
/// store or email nothing? Is a token for another request, another call or an old plan refused? Is a
/// read token, a non-staff caller, a side that is not ready, a missing sender access and a schedule
/// refused in words? Does the confirmed call do the same send the screen does? Is the sender's Tracking
/// token ever in an answer?</para>
/// </summary>
public class SendMcpToolTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private const string Tool = "send_to_tracking";

    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true" });
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        (_owner, _planId) = await _f.NewPlanAsync();
        _game.OwnerEmail = _owner.Email.ToLowerInvariant();
        await SendFixture.ReadyAsync(_f, _owner, _planId);
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    private HttpClient Bot(string scope = "write", Person? who = null) =>
        _f.ClientWith(_f.Tracking.ApiToken((who ?? _owner).Id, (who ?? _owner).Email, name: "Claude", scope: scope));

    /// <summary>The sender makes their Tracking access once, in the web app. An assistant cannot.</summary>
    private async Task AllowOnceAsync() =>
        (await _owner.Client.PostAsync($"api/plans/{_planId}/send/token", null)).StatusCode.Should().Be(HttpStatusCode.Created);

    private Task<(JsonElement Answer, bool IsError)> CallAsync(HttpClient bot, object args) =>
        McpCreatePlanTests.CallAsync(bot, Tool, args);

    private Task<int> JobsAsync() => _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId));

    private IEnumerable<SeenRequest> GamePosts => _f.TrackingApi.Requests.Where(r => r.Method == "POST" && r.PathAndQuery == "/events");

    private async Task<string> PreviewTokenAsync(HttpClient bot, object? args = null)
    {
        (JsonElement a, bool err) = await CallAsync(bot, args ?? new { planId = _planId });
        err.Should().BeFalse(a.ToString());
        a.GetProperty("status").GetString().Should().Be("needsConfirm");
        return a.GetProperty("confirmToken").GetString()!;
    }

    private async Task WaitDoneAsync()
    {
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            HttpResponseMessage res = await _owner.Client.GetAsync($"api/plans/{_planId}/send");
            if (res.StatusCode == HttpStatusCode.OK)
            {
                string state = (await res.JsonAsync()).GetProperty("state").GetString()!;
                if (state is "done" or "stopped") { state.Should().Be("done"); return; }
            }
            if (DateTime.UtcNow > until) throw new TimeoutException("the send did not finish");
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task The_first_call_only_previews_and_sends_nothing()
    {
        await AllowOnceAsync();
        (JsonElement a, bool err) = await CallAsync(Bot(), new { planId = _planId });

        err.Should().BeFalse(a.ToString());
        a.GetProperty("status").GetString().Should().Be("needsConfirm");
        a.GetProperty("sent").GetBoolean().Should().BeFalse();
        a.GetProperty("confirmToken").GetString().Should().StartWith("cfm_");
        a.GetProperty("destination").GetProperty("kind").GetString().Should().Be("newGame");
        a.GetProperty("preview").GetArrayLength().Should().BeGreaterThan(0, "the person sees what Tracking gets");
        a.GetProperty("notSent").GetArrayLength().Should().BeGreaterThan(0, "and what stays in Planning");
        (await JobsAsync()).Should().Be(0);
        GamePosts.Should().BeEmpty("a preview must not make a game");
        _game.GameIds().Should().BeEmpty();
    }

    [Fact]
    public async Task No_send_without_a_valid_confirm_token_and_a_valid_one_sends_once()
    {
        await AllowOnceAsync();
        HttpClient bot = Bot();
        string good = await PreviewTokenAsync(bot);

        // Made-up, empty-but-present and another call's token: each refused, and Tracking is never touched.
        foreach (string bad in new[] { "cfm_notatoken", "x", "cfm_" })
        {
            (JsonElement refused, bool err) = await CallAsync(bot, new { planId = _planId, confirmToken = bad });
            err.Should().BeTrue();
            refused.GetProperty("reason").GetString().Should().Be("confirmInvalid");
        }
        (await JobsAsync()).Should().Be(0);
        GamePosts.Should().BeEmpty();

        // CONTROL: the same token, with the same arguments, does send.
        (JsonElement sent, bool failed) = await CallAsync(bot, new { planId = _planId, confirmToken = good });
        failed.Should().BeFalse(sent.ToString());
        sent.GetProperty("status").GetString().Should().Be("started");
        await WaitDoneAsync();
        GamePosts.Should().ContainSingle();
        _game.GameIds().Should().ContainSingle();

        // A token is spent by the send.
        (JsonElement again, bool reused) = await CallAsync(bot, new { planId = _planId, confirmToken = good });
        reused.Should().BeTrue();
        again.GetProperty("reason").GetString().Should().Be("confirmUsed");
        GamePosts.Should().ContainSingle();
    }

    [Fact]
    public async Task A_token_for_another_target_or_after_a_plan_change_is_refused()
    {
        await AllowOnceAsync();
        HttpClient bot = Bot();
        Guid owned = _game.AddOwnedGame("My earlier game", new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));

        string forNew = await PreviewTokenAsync(bot);
        (JsonElement mismatch, bool err) = await CallAsync(bot, new { planId = _planId, into = owned.ToString(), confirmToken = forNew });
        err.Should().BeTrue();
        mismatch.GetProperty("reason").GetString().Should().Be("confirmMismatch", "the person said yes to a new game, not to an existing one");

        string stale = await PreviewTokenAsync(bot);
        await _f.DbAsync(async db => { db.EventPlayers.RemoveRange(db.EventPlayers.Where(p => p.FactionPlanId == _planId && p.Email == "kai@example.com")); await db.SaveChangesAsync(); return 0; });
        (JsonElement changed, bool err2) = await CallAsync(bot, new { planId = _planId, confirmToken = stale });
        err2.Should().BeTrue();
        changed.GetProperty("reason").GetString().Should().Be("planChanged");
        (await JobsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task A_read_token_cannot_preview_or_send()
    {
        await AllowOnceAsync();
        (JsonElement a, bool err) = await CallAsync(Bot("read"), new { planId = _planId });
        err.Should().BeTrue();
        a.GetProperty("reason").GetString().Should().Be("readOnlyToken");
        (await JobsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task A_player_on_the_side_is_refused_and_the_owner_is_not()
    {
        await AllowOnceAsync();
        (Person player, _) = await _f.NewPlayerAsync(_planId, "Pat Doe", "PAT");
        (JsonElement refused, bool err) = await CallAsync(Bot(who: player), new { planId = _planId });
        err.Should().BeTrue();
        refused.ToString().Should().NotContain("confirmToken");
        (await JobsAsync()).Should().Be(0);

        (_, bool ownerErr) = await CallAsync(Bot(), new { planId = _planId });   // control: the same call by the owner works
        ownerErr.Should().BeFalse();
    }

    [Fact]
    public async Task Without_the_senders_Tracking_access_it_says_where_to_make_it_and_gives_no_token()
    {
        (JsonElement a, bool err) = await CallAsync(Bot(), new { planId = _planId });
        err.Should().BeTrue();
        a.GetProperty("reason").GetString().Should().Be("senderAccessNeeded");
        a.ToString().Should().NotContain("confirmToken");
        (await _f.DbAsync(db => db.McpConfirmations.CountAsync(c => c.FactionPlanId == _planId))).Should().Be(0);
    }

    [Fact]
    public async Task A_side_that_is_not_ready_gets_no_confirm_token()
    {
        await AllowOnceAsync();
        await _f.DbAsync(async db => { (await db.FactionPlans.SingleAsync(p => p.Id == _planId)).StartsOn = null; await db.SaveChangesAsync(); return 0; });
        (JsonElement a, bool err) = await CallAsync(Bot(), new { planId = _planId });
        err.Should().BeFalse(a.ToString());
        a.GetProperty("status").GetString().Should().Be("notReady");
        a.TryGetProperty("confirmToken", out _).Should().BeFalse();
        (await _f.DbAsync(db => db.McpConfirmations.CountAsync(c => c.FactionPlanId == _planId))).Should().Be(0);
    }

    /// <summary>The game starts in ten days on the TEST clock (#1392), so "later" has room and the test does not rot with the calendar.</summary>
    private Task StartInTenDaysAsync() => _f.DbAsync(async db =>
    {
        FactionPlan p = await db.FactionPlans.SingleAsync(x => x.Id == _planId);
        p.StartsOn = DateOnly.FromDateTime(_f.Clock.GetUtcNow().UtcDateTime.AddDays(10)); p.EndsOn = p.StartsOn.Value.AddDays(1);
        await db.SaveChangesAsync();
        return 0;
    });

    [Fact]
    public async Task A_scheduled_send_previews_its_time_and_after_confirm_waits_without_touching_Tracking()
    {
        await AllowOnceAsync();
        await StartInTenDaysAsync();
        HttpClient bot = Bot();
        string at = _f.Clock.GetUtcNow().UtcDateTime.AddDays(8).ToString("yyyy-MM-dd") + "T15:00";
        object args = new { planId = _planId, when = at, remindPlayers = true };

        (JsonElement a, bool err) = await CallAsync(bot, args);
        err.Should().BeFalse(a.ToString());
        a.GetProperty("goesAt").GetString().Should().NotBe("now").And.Contain("15:00");
        a.GetProperty("remindPlayers").GetBoolean().Should().BeTrue();
        a.GetProperty("message").GetString().Should().Contain("schedules the send");
        (await JobsAsync()).Should().Be(0, "a preview schedules nothing");
        string token = a.GetProperty("confirmToken").GetString()!;

        // The token is for THIS time: a different time is a different request.
        (JsonElement other, bool mismatch) = await CallAsync(bot, new { planId = _planId, when = _f.Clock.GetUtcNow().UtcDateTime.AddDays(7).ToString("yyyy-MM-dd") + "T15:00", remindPlayers = true, confirmToken = token });
        mismatch.Should().BeTrue();
        other.GetProperty("reason").GetString().Should().Be("confirmMismatch");

        (JsonElement sent, bool failed) = await CallAsync(bot, new { planId = _planId, when = at, remindPlayers = true, confirmToken = token });
        failed.Should().BeFalse(sent.ToString());
        sent.GetProperty("job").GetProperty("state").GetString().Should().Be("scheduled");
        (await JobsAsync()).Should().Be(1);
        GamePosts.Should().BeEmpty("a scheduled send writes to Tracking later, not now");
        (await _f.DbAsync(db => db.SendJobs.SingleAsync(j => j.FactionPlanId == _planId))).RemindPlayers.Should().BeTrue();
    }

    [Fact]
    public async Task The_evening_before_follows_the_date_and_a_bad_time_gets_no_token()
    {
        await AllowOnceAsync();
        await StartInTenDaysAsync();
        HttpClient bot = Bot();

        (JsonElement ok, bool err) = await CallAsync(bot, new { planId = _planId, when = "evening" });
        err.Should().BeFalse(ok.ToString());
        ok.GetProperty("goesAt").GetString().Should().Contain("18:00");

        // Each time the screen would refuse is refused here, and no confirm row is made for it.
        foreach ((string bad, string reason) in new[] {
            ("2020-01-01T10:00", "whenPast"),
            (_f.Clock.GetUtcNow().UtcDateTime.AddDays(30).ToString("yyyy-MM-dd") + "T10:00", "whenAfterStart"),
            ("sometime soon", "badWhen") })
        {
            (JsonElement refused, bool isErr) = await CallAsync(bot, new { planId = _planId, when = bad });
            isErr.Should().BeTrue(bad);
            refused.GetProperty("reason").GetString().Should().Be(reason);
        }
        (await _f.DbAsync(db => db.McpConfirmations.CountAsync(c => c.FactionPlanId == _planId))).Should().Be(1, "only the good preview made a token");
        (await JobsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Into_a_game_the_sender_owns_previews_the_merge_and_sends_there()
    {
        await AllowOnceAsync();
        HttpClient bot = Bot();
        Guid owned = _game.AddOwnedGame("My earlier game", new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));

        (JsonElement foreign, bool err) = await CallAsync(bot, new { planId = _planId, into = Guid.NewGuid().ToString() });
        err.Should().BeTrue();
        foreign.GetProperty("reason").GetString().Should().Be("notYourGame");

        object args = new { planId = _planId, into = owned.ToString() };
        (JsonElement a, _) = await CallAsync(bot, args);
        a.GetProperty("destination").GetProperty("kind").GetString().Should().Be("ownedGame");
        a.GetProperty("destination").GetProperty("merge").GetProperty("added").GetInt32().Should().BeGreaterThan(0);
        string token = a.GetProperty("confirmToken").GetString()!;

        (JsonElement sent, bool failed) = await CallAsync(bot, new { planId = _planId, into = owned.ToString(), confirmToken = token });
        failed.Should().BeFalse(sent.ToString());
        await WaitDoneAsync();
        _game.GameIds().Should().ContainSingle().Which.Should().Be(owned);
        GamePosts.Should().BeEmpty("it filled the game that was there");
    }

    [Fact]
    public async Task No_answer_carries_the_senders_Tracking_token_and_every_call_is_audited()
    {
        await AllowOnceAsync();
        HttpClient bot = Bot();
        string token = await PreviewTokenAsync(bot);
        (JsonElement sent, _) = await CallAsync(bot, new { planId = _planId, confirmToken = token });
        await WaitDoneAsync();

        foreach (string secret in _f.TrackingApi.Tokens!.All.Select(t => t.Secret).Where(x => x.Length > 8))
            sent.ToString().Should().NotContain(secret);

        List<McpToolCall> rows = await _f.DbAsync(db => db.McpToolCalls.AsNoTracking().Where(c => c.Tool == Tool && c.FactionPlanId == _planId).ToListAsync());
        rows.Should().HaveCount(2, "the preview and the send are both recorded");
        rows.Should().OnlyContain(r => r.Ok);
    }
}
