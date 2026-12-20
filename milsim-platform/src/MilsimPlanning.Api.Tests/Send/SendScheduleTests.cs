using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Send;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// Scheduled sends (#1054, boards G02 and G02b), on a fake clock. Each test calls the scheduler's tick itself
/// (the background timer is set to a day, so it cannot tick in the middle of a test).
///
/// <para>THE DATES. The plan starts Sat Dec 12, 09:00 Central (CST, UTC-6). The evening before is Fri Dec 11,
/// 18:00 CST = Sat Dec 12, 00:00 UTC. The fake clock starts at Dec 5, 18:00 UTC.</para>
///
/// <para>THE QUESTIONS. Does moving the event date move the send? Does a takeover rebind it, and does it
/// refuse to run until the new owner confirms? Does a failed tile test hold it, tell the sender once, and
/// release it by itself? Does it never send early, and never send twice? Is the reminder sent once, to
/// confirmed players only, and only when asked for?</para>
/// </summary>
public class SendScheduleTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset EveningOfDec11 = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);

    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId;
    private ReadySide _side = null!;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true", ["Send:SchedulerSeconds"] = "86400" });
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        /* THE TICK LOOKS AT EVERY SCHEDULED SEND IN THE DATABASE, which is what production needs. These tests
         * share one database, so an earlier test's scheduled send would be sent into THIS test's fake Tracking
         * the moment the clock passes its time. Start from none. */
        await _f.DbAsync(async db => await db.SendJobs.Where(j => j.State == SendJobState.Scheduled).ExecuteDeleteAsync());
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true);
        _game.OwnerEmail = _owner.Email.ToLowerInvariant();
        _side = await SendFixture.ReadyAsync(_f, _owner, _planId);
    }

    public async Task DisposeAsync()
    {
        await _f.DbAsync(async db => await db.SendJobs.Where(j => j.State == SendJobState.Scheduled).ExecuteDeleteAsync());
        await SendFixture.DisposeSettledAsync(_f);
    }

    private string Route(string path = "") => $"api/plans/{_planId}/send{path}";

    private async Task<JsonElement> ScheduleAsync(object? body = null, HttpClient? who = null)
    {
        HttpResponseMessage res = await (who ?? _owner.Client).PostAsJsonAsync(Route(), body ?? new { when = "evening" });
        res.StatusCode.Should().Be(HttpStatusCode.Accepted, await res.Content.ReadAsStringAsync());
        return await res.JsonAsync();
    }

    private async Task TickAsync()
    {
        using IServiceScope scope = _f.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SendScheduler>().TickAsync(CancellationToken.None);
    }

    private async Task<JsonElement> StatusAsync(HttpClient? who = null) => await (await (who ?? _owner.Client).GetAsync(Route())).Content.ReadFromJsonAsync<JsonElement>();

    private async Task<JsonElement> WaitAsync(params string[] states)
    {
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            JsonElement job = await StatusAsync();
            if (states.Contains(job.GetProperty("state").GetString())) return job;
            if (DateTime.UtcNow > until) throw new TimeoutException($"the send stayed {job.GetProperty("state").GetString()}: {job}");
            await Task.Delay(100);
        }
    }

    private int GamesMade => _f.TrackingApi.Requests.Count(r => r.Method == "POST" && r.PathAndQuery == "/events");

    private void ClockTo(DateTimeOffset t) => _f.Clock.Advance(t - _f.Clock.GetUtcNow());

    private Task SetPlanAsync(Action<FactionPlan> change) => _f.DbAsync(async db =>
    {
        FactionPlan p = await db.FactionPlans.SingleAsync(x => x.Id == _planId);
        change(p);
        await db.SaveChangesAsync();
        return 0;
    });

    private static JsonElement Schedule(JsonElement job) => job.GetProperty("schedule");

    // ── Scheduling ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Scheduling_for_the_evening_before_makes_no_game_and_says_when()
    {
        JsonElement job = await ScheduleAsync();

        job.GetProperty("state").GetString().Should().Be("scheduled");
        Schedule(job).GetProperty("dueAt").GetDateTimeOffset().Should().Be(EveningOfDec11);
        Schedule(job).GetProperty("dueLabel").GetString().Should().Be("Fri Dec 11, 18:00");
        Schedule(job).GetProperty("followsDate").GetBoolean().Should().BeTrue();
        GamesMade.Should().Be(0, "scheduling sends nothing");

        // One live send per plan: a scheduled send holds the lock.
        HttpResponseMessage second = await _owner.Client.PostAsJsonAsync(Route(), new { });
        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_scheduled_send_waits_for_its_time_then_sends_once()
    {
        await ScheduleAsync();

        ClockTo(EveningOfDec11.AddMinutes(-1));
        await TickAsync();
        (await StatusAsync()).GetProperty("state").GetString().Should().Be("scheduled", "one minute early");
        GamesMade.Should().Be(0);

        ClockTo(EveningOfDec11);
        await TickAsync();
        JsonElement done = await WaitAsync("done", "stopped");
        done.GetProperty("state").GetString().Should().Be("done", done.ToString());
        GamesMade.Should().Be(1);

        await TickAsync();   // a second tick must not send again
        GamesMade.Should().Be(1);
    }

    [Fact]
    public async Task Moving_the_event_date_moves_the_scheduled_send()
    {
        await ScheduleAsync();
        await SetPlanAsync(p => p.StartsOn = new DateOnly(2026, 12, 14));   // two days later

        JsonElement moved = await StatusAsync();
        Schedule(moved).GetProperty("dueAt").GetDateTimeOffset().Should().Be(EveningOfDec11.AddDays(2));
        Schedule(moved).GetProperty("dueLabel").GetString().Should().Be("Sun Dec 13, 18:00");

        ClockTo(EveningOfDec11);   // the OLD time: nothing may go
        await TickAsync();
        (await StatusAsync()).GetProperty("state").GetString().Should().Be("scheduled");
        GamesMade.Should().Be(0);
        (await StatusAsync()).GetProperty("log").EnumerateArray().Select(l => l.GetProperty("text").GetString())
            .Should().Contain(t => t!.StartsWith("time moved to Sun Dec 13, 18:00"));

        ClockTo(EveningOfDec11.AddDays(2));   // the NEW time
        await TickAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        GamesMade.Should().Be(1);
    }

    [Fact]
    public async Task A_time_the_sender_picked_does_not_move_with_the_date()
    {
        string picked = EveningOfDec11.AddHours(-3).ToString("o");   // Fri 15:00 CST
        JsonElement job = await ScheduleAsync(new { when = picked });
        Schedule(job).GetProperty("followsDate").GetBoolean().Should().BeFalse();

        await SetPlanAsync(p => p.StartsOn = new DateOnly(2026, 12, 14));
        Schedule(await StatusAsync()).GetProperty("dueAt").GetDateTimeOffset().Should().Be(EveningOfDec11.AddHours(-3));
    }

    [Fact]
    public async Task A_time_with_no_offset_is_on_the_plans_clock()
    {
        // 15:00 on Fri Dec 11 in Central time (UTC-6) is 21:00 UTC.
        JsonElement job = await ScheduleAsync(new { when = "2026-12-11T15:00" });
        Schedule(job).GetProperty("dueAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 12, 11, 21, 0, 0, TimeSpan.Zero));
        Schedule(job).GetProperty("dueLabel").GetString().Should().Be("Fri Dec 11, 15:00");
    }

    [Fact]
    public async Task The_check_names_the_evening_for_the_dialog_and_says_when_it_has_passed()
    {
        JsonElement ok = (await (await _owner.Client.GetAsync(Route("/check"))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("heading");
        ok.GetProperty("eveningLabel").GetString().Should().Be("Fri Dec 11, 18:00");
        ok.GetProperty("eveningPassed").GetBoolean().Should().BeFalse();

        ClockTo(EveningOfDec11.AddMinutes(1));
        JsonElement late = (await (await _owner.Client.GetAsync(Route("/check"))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("heading");
        late.GetProperty("eveningPassed").GetBoolean().Should().BeTrue();
    }

    [Theory]
    [InlineData("2026-12-01T10:00:00Z", "whenPast")]
    [InlineData("2026-12-13T10:00:00Z", "whenAfterStart")]
    [InlineData("tomorrow", "badWhen")]
    public async Task A_bad_time_is_refused_and_nothing_is_scheduled(string when, string code)
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(Route(), new { when });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.JsonAsync()).GetProperty("reason").GetString().Should().Be(code);
        (await _owner.Client.GetAsync(Route())).StatusCode.Should().Be(HttpStatusCode.NoContent, "nothing was scheduled");
    }

    [Fact]
    public async Task The_evening_before_is_refused_when_it_has_passed()
    {
        ClockTo(EveningOfDec11.AddHours(1));
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(Route(), new { when = "evening" });
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.JsonAsync()).GetProperty("reason").GetString().Should().Be("eveningPassed");
    }

    [Fact]
    public async Task Nothing_runs_when_sending_is_switched_off()
    {
        await ScheduleAsync();
        ClockTo(EveningOfDec11.AddHours(1));
        using IServiceScope scope = _f.Services.CreateScope();
        IServiceProvider sp = scope.ServiceProvider;
        var off = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Send:Enabled"] = "false" }).Build();
        await new SendScheduler(sp.GetRequiredService<MilsimPlanning.Api.Data.AppDbContext>(), sp.GetRequiredService<SendCheckService>(), sp.GetRequiredService<SenderTokenService>(),
            sp.GetRequiredService<SendJobQueue>(), sp.GetRequiredService<MilsimPlanning.Api.Notifications.INotificationQueue>(), _f.Clock, off,
            sp.GetRequiredService<ILogger<SendScheduler>>()).TickAsync(CancellationToken.None);
        (await StatusAsync()).GetProperty("state").GetString().Should().Be("scheduled");
        GamesMade.Should().Be(0);
        await TickAsync();   // the control: the same tick with sending on does send
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
    }

    // ── Hold (G02b) ────────────────────────────────────────────────────────────────────────────

    private Task SetTileTestAsync(bool passed) => _f.DbAsync(async db =>
    {
        FactionPlan p = await db.FactionPlans.SingleAsync(x => x.Id == _planId);
        p.TileTestPassed = passed;
        p.TileTestError = passed ? null : "The drone-survey tile server did not answer at zoom 18.";
        await db.SaveChangesAsync();
        return 0;
    });

    [Fact]
    public async Task A_failed_tile_test_puts_the_send_on_hold_tells_the_sender_once_and_blocks_the_send()
    {
        await ScheduleAsync();
        await SetTileTestAsync(false);

        await TickAsync();
        JsonElement job = await StatusAsync();
        job.GetProperty("state").GetString().Should().Be("scheduled");
        Schedule(job).GetProperty("holdRow").GetString().Should().Be("tileTest");
        Schedule(job).GetProperty("holdReason").GetString().Should().Contain("Base layer tile test").And.Contain("zoom 18");
        await _f.Email.WaitForAsync(m => m.To == _owner.Email && m.Subject.Contains("on hold"));

        await TickAsync(); await TickAsync();
        _f.Email.Sent.Count(m => m.Subject.Contains("on hold")).Should().Be(1, "the sender is told once, not every minute");

        // At the time, the hold wins: nothing goes. "Send now" is refused too.
        ClockTo(EveningOfDec11.AddHours(1));
        await TickAsync();
        (await StatusAsync()).GetProperty("state").GetString().Should().Be("scheduled");
        GamesMade.Should().Be(0);
        HttpResponseMessage now = await _owner.Client.PostAsync(Route("/schedule/send-now"), null);
        now.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await now.JsonAsync()).GetProperty("reason").GetString().Should().Be("onHold");
    }

    [Fact]
    public async Task The_hold_clears_by_itself_and_a_late_send_goes_at_once()
    {
        await ScheduleAsync();
        await SetTileTestAsync(false);
        await TickAsync();
        ClockTo(EveningOfDec11.AddHours(1));
        await TickAsync();
        GamesMade.Should().Be(0);

        await SetTileTestAsync(true);   // fixed after the send time
        await TickAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        GamesMade.Should().Be(1);
    }

    [Fact]
    public async Task A_hold_that_clears_before_the_time_leaves_the_send_waiting()
    {
        await ScheduleAsync();
        await SetTileTestAsync(false);
        await TickAsync();
        Schedule(await StatusAsync()).GetProperty("holdReason").ValueKind.Should().Be(JsonValueKind.String);

        await SetTileTestAsync(true);
        await TickAsync();
        JsonElement job = await StatusAsync();
        job.GetProperty("state").GetString().Should().Be("scheduled");
        Schedule(job).GetProperty("holdReason").ValueKind.Should().Be(JsonValueKind.Null);
        GamesMade.Should().Be(0, "it was early");
    }

    // ── Takeover (Q21) ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_takeover_moves_the_scheduled_send_to_the_new_owner_who_must_confirm_it()
    {
        await ScheduleAsync();
        Person coLeader = _side.Atlas;   // confirmed in the fixture

        (await coLeader.Client.PostAsync($"api/plans/{_planId}/staff/takeover", null)).EnsureSuccessStatusCode();
        _f.Clock.Advance(TimeSpan.FromHours(73));
        (await coLeader.Client.GetAsync($"api/plans/{_planId}/staff/takeover")).EnsureSuccessStatusCode();   // the 72 hours are up

        SendJob job = await _f.DbAsync(db => db.SendJobs.AsNoTracking().SingleAsync(j => j.FactionPlanId == _planId));
        job.SenderAccountId.Should().Be(coLeader.Id, "the scheduled send moves to the new owner");
        job.State.Should().Be(SendJobState.Scheduled);
        job.HoldRow.Should().Be("sender");

        // The new owner has no Tracking access yet: at the time, nothing goes, and it does not stop halfway.
        ClockTo(EveningOfDec11);
        await TickAsync();
        (await StatusAsync(coLeader.Client)).GetProperty("state").GetString().Should().Be("scheduled");
        GamesMade.Should().Be(0);

        // The old owner cannot confirm it for the new one, and a stranger to the send cannot take it.
        (await _owner.Client.PostAsync(Route("/schedule/send-now"), null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        _game.OwnerEmail = coLeader.Email.ToLowerInvariant();   // Tracking makes the token's owner the game's owner
        (await coLeader.Client.PostAsync(Route("/schedule/confirm-sender"), null)).EnsureSuccessStatusCode();
        await TickAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        GamesMade.Should().Be(1);
        _game.Roster(_game.GameIds().Single()).Should().Contain(r => r.Email == coLeader.Email.ToLowerInvariant() && r.Role == "FactionLeader");
    }

    [Fact]
    public async Task A_hand_over_by_the_owner_also_moves_the_scheduled_send()
    {
        await ScheduleAsync();
        (await _owner.Client.PostAsync($"api/plans/{_planId}/staff/{_side.Atlas.Id}/ownership", null)).EnsureSuccessStatusCode();
        (await _f.DbAsync(db => db.SendJobs.AsNoTracking().SingleAsync(j => j.FactionPlanId == _planId))).SenderAccountId.Should().Be(_side.Atlas.Id);
    }

    [Fact]
    public async Task A_co_leader_who_is_not_the_sender_cannot_take_the_send_over()
    {
        await ScheduleAsync();
        HttpResponseMessage res = await _side.Atlas.Client.PostAsync(Route("/schedule/confirm-sender"), null);
        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _f.DbAsync(db => db.SendJobs.AsNoTracking().SingleAsync(j => j.FactionPlanId == _planId))).SenderAccountId.Should().Be(_owner.Id);
    }

    // ── Change time, cancel, who can ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Change_time_and_cancel_work_for_a_co_leader_and_cancel_frees_the_side()
    {
        await ScheduleAsync();
        string picked = EveningOfDec11.AddHours(-2).ToString("o");
        HttpResponseMessage put = await _side.Atlas.Client.PutAsJsonAsync(Route("/schedule"), new { when = picked });
        put.StatusCode.Should().Be(HttpStatusCode.OK, await put.Content.ReadAsStringAsync());
        Schedule(await put.JsonAsync()).GetProperty("dueAt").GetDateTimeOffset().Should().Be(EveningOfDec11.AddHours(-2));

        (await _side.Atlas.Client.DeleteAsync(Route("/schedule"))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _owner.Client.GetAsync(Route())).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await ScheduleAsync();   // the lock is free again
    }

    [Fact]
    public async Task A_plain_player_cannot_read_or_change_a_scheduled_send_and_the_owner_can()
    {
        await ScheduleAsync();
        HttpClient player = _side.Dana.Client;

        (await player.GetAsync(Route())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await player.PutAsJsonAsync(Route("/schedule"), new { when = "evening" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await player.DeleteAsync(Route("/schedule"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await player.PostAsync(Route("/schedule/send-now"), null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId))).Should().Be(1, "the player's DELETE removed nothing");

        (await _owner.Client.GetAsync(Route())).StatusCode.Should().Be(HttpStatusCode.OK);   // the control
    }

    [Fact]
    public async Task Send_now_starts_a_scheduled_send_for_the_sender_at_once()
    {
        await ScheduleAsync();
        (await _owner.Client.PostAsync(Route("/schedule/send-now"), null)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        GamesMade.Should().Be(1);
    }

    // ── The reminder at 20:00 the night before ─────────────────────────────────────────────────

    private static readonly DateTimeOffset ReminderTime = new(2026, 12, 12, 2, 0, 0, TimeSpan.Zero);   // Fri Dec 11, 20:00 CST

    [Fact]
    public async Task The_reminder_goes_once_at_20_00_to_confirmed_players_when_it_was_asked_for()
    {
        await ScheduleAsync(new { when = "evening", remindPlayers = true });
        ClockTo(EveningOfDec11);
        await TickAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");

        ClockTo(ReminderTime.AddMinutes(-1));
        await TickAsync();
        _f.Email.Sent.Should().NotContain(m => m.Subject.Contains("download the map"), "it is 19:59");

        ClockTo(ReminderTime);
        await TickAsync(); await TickAsync();
        await _f.Email.WaitForAsync(m => m.To == _side.Dana.Email && m.Subject.Contains("download the map"));
        List<string> to = _f.Email.Sent.Where(m => m.Subject.Contains("download the map")).Select(m => m.To).ToList();
        to.Should().ContainSingle("Dana is the only confirmed player; the reminder goes once").Which.Should().Be(_side.Dana.Email);
    }

    [Fact]
    public async Task No_reminder_goes_for_a_side_that_was_withdrawn_in_between()
    {
        await ScheduleAsync(new { when = "evening", remindPlayers = true });
        ClockTo(EveningOfDec11);
        await TickAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");

        // The leader withdraws the side. (Review M1d M2, #1289.)
        string side = await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.ShortName ?? p.SideName).SingleAsync());
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/withdraw", new { confirmName = side })).StatusCode.Should().Be(HttpStatusCode.OK);

        ClockTo(ReminderTime);
        await TickAsync(); await TickAsync();
        await Task.Delay(500);
        _f.Email.Sent.Should().NotContain(m => m.Subject.Contains("download the map"), "the game ended; a map reminder after that is wrong");
        (await _f.DbAsync(db => db.SendLog.CountAsync(l => l.Text.Contains("map reminder sent") && db.SendJobs.Any(j => j.Id == l.SendJobId && j.FactionPlanId == _planId)))).Should().Be(0);
    }

    [Fact]
    public async Task No_reminder_goes_when_the_box_was_not_ticked()
    {
        await ScheduleAsync();   // control: the same flow without remindPlayers
        ClockTo(EveningOfDec11);
        await TickAsync();
        await WaitAsync("done", "stopped");
        ClockTo(ReminderTime);
        await TickAsync();
        await Task.Delay(300);
        _f.Email.Sent.Should().NotContain(m => m.Subject.Contains("download the map"));
    }

    // ── The clock itself ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_evening_before_keeps_its_wall_time_across_a_clock_change()
    {
        // Mon Mar 9 2026 starts after the US spring change (Mar 8). The evening before is Sun Mar 8 18:00 CDT, UTC-5.
        var p = new FactionPlan { StartsOn = new DateOnly(2026, 3, 9), StartsAtTime = new TimeOnly(9, 0), TimeZone = "America/Chicago" };
        SendSchedule.EveningBefore(p).Should().Be(new DateTimeOffset(2026, 3, 8, 23, 0, 0, TimeSpan.Zero));
        // And in winter, 18:00 CST is 00:00 UTC the next day.
        p.StartsOn = new DateOnly(2026, 12, 12);
        SendSchedule.EveningBefore(p).Should().Be(EveningOfDec11);
        SendSchedule.EveningBefore(new FactionPlan { StartsOn = new DateOnly(2026, 12, 12) }).Should().BeNull("no zone yet");
    }
}
