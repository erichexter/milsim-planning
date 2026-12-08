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
/// G06, "Send changes to Raven's game" (#1064), through HTTP against a real finished send.
///
/// <para>THE QUESTIONS. Is a side with no change an empty list (the control for every other test here)? Does
/// each kind of change show up once the plan moves? Does anything meant to stay home (a leaders-only point or
/// zone, a co-leaders-only briefing section) ever show, or sit in the saved snapshot? Who may ask? Does the
/// send lock the first send holds show on this list?</para>
/// </summary>
public class SendChangesTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private string Route => $"api/plans/{_planId}/send/changes";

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

    private async Task<JsonElement> ChangesAsync(Person? who = null)
    {
        HttpResponseMessage res = await (who ?? _owner).Client.GetAsync(Route);
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return await res.JsonAsync();
    }

    private static string[] Titles(JsonElement j) => [.. j.GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("title").GetString()!)];

    [Fact]
    public async Task A_side_that_was_never_sent_has_no_baseline_and_no_changes()
    {
        JsonElement j = await ChangesAsync();
        j.GetProperty("hasBaseline").GetBoolean().Should().BeFalse();
        j.GetProperty("changes").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Straight_after_a_send_there_is_nothing_to_send_and_that_is_a_real_answer()
    {
        await SendAsync();
        JsonElement j = await ChangesAsync();
        j.GetProperty("hasBaseline").GetBoolean().Should().BeTrue("a baseline that is missing would also read as zero changes");
        j.GetProperty("count").GetInt32().Should().Be(0);
        j.GetProperty("changes").GetArrayLength().Should().Be(0);
        j.GetProperty("lock").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Changes_made_after_the_send_show_one_row_each()
    {
        await SendAsync();
        string rally = $"{{\"icon\":\"Rally\",\"color\":{0x22c55e},\"latE7\":302510000,\"lonE7\":-977510000,\"radiusM\":0,\"objective\":false,\"name\":\"Water point\",\"audience\":{{\"scope\":\"Faction\"}}}}";
        (await _owner.Client.PostAsync($"api/plans/{_planId}/map/pois", new StringContent(rally, System.Text.Encoding.UTF8, "application/json"))).EnsureSuccessStatusCode();
        await _f.DbAsync(async db =>
        {
            FactionPlan p = await db.FactionPlans.SingleAsync(x => x.Id == _planId);
            p.StartsOn = new DateOnly(2026, 12, 19);
            EventPlayer kai = await db.EventPlayers.SingleAsync(x => x.FactionPlanId == _planId && x.Email == "kai@example.com");
            kai.SquadId = null; kai.PlatoonId = _side.SecondPlatoon;                       // a move
            (await db.EventPlayers.SingleAsync(x => x.FactionPlanId == _planId && x.Email == "sam@example.com")).Status = RosterStatus.Lapsed;   // a removal
            (await db.Squads.SingleAsync(x => x.Id == _side.ViperSquad)).Name = "1-1 Mamba";   // a rename
            await db.SaveChangesAsync();
            return 0;
        });

        JsonElement j = await ChangesAsync();
        Titles(j).Should().BeEquivalentTo(
            "KITE: 1-2 Cobra → 2nd Platoon (Raven)", "New point: Water point (everyone on Raven)",
            "Unit renamed: 1-1 Viper → 1-1 Mamba", "Start moved: Sat Dec 12 → Sat Dec 19, 09:00", "MAKO removed");
        j.GetProperty("count").GetInt32().Should().Be(4, "the rename is shown and not counted");
        j.GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("kind").GetString() == "unitRename").GetProperty("sendable").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Leaders_only_items_never_show_as_changes_and_never_sit_in_the_saved_snapshot()
    {
        await SendAsync();
        string snapshot = await _f.DbAsync(async db => (await db.SendJobs.SingleAsync(j => j.FactionPlanId == _planId)).SentSnapshotJson!);
        snapshot.Should().Contain("Raven spawn", "the control: what IS sent is in the snapshot, so this is not an empty string passing");
        snapshot.Should().NotContain("Leaders cache").And.NotContain("Leaders zone", "leaders-only never goes to Tracking");

        // A NEW leaders-only point and zone, and a co-leaders-only briefing section: none is an update.
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/map/pois",
            new { icon = "Rally", color = 0x22c55e, latE7 = 302_500_000, lonE7 = -977_500_000, radiusM = 0, objective = false, name = "Second leaders cache", audience = new { scope = "Leaders" } })).EnsureSuccessStatusCode();
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/map/zones",
            new { type = "Staging", polygon = JsonDocument.Parse(SendFixture.Square).RootElement, label = "Second leaders zone", audience = new { scope = "Leaders" } })).EnsureSuccessStatusCode();
        await _f.DbAsync(async db =>
        {
            db.InfoSections.AddRange(
                new InfoSection { Id = Guid.NewGuid(), FactionPlanId = _planId, Title = "Co-leaders plan", PublishedTitle = "Co-leaders plan", PublishedBodyMarkdown = "secret", PublishedAt = DateTimeOffset.UtcNow, Audience = BriefingAudience.CoLeaders, PublishedAudience = BriefingAudience.CoLeaders, InTracking = true, Order = 8 },
                new InfoSection { Id = Guid.NewGuid(), FactionPlanId = _planId, Title = "Schedule", PublishedTitle = "Schedule", PublishedBodyMarkdown = "Gate 07:00", PublishedAt = DateTimeOffset.UtcNow, InTracking = true, Order = 9 });
            await db.SaveChangesAsync();
            return 0;
        });

        JsonElement j = await ChangesAsync();
        Titles(j).Should().Equal("Event briefing › Schedule added");   // the control: a briefing change DOES show
        j.GetRawText().Should().NotContain("leaders cache").And.NotContain("leaders zone").And.NotContain("Co-leaders plan");
    }

    /// <summary>#1295 (review M13). The first send stops at the points part. While it waits, the plan moves. The retry then finishes.</summary>
    [Fact]
    public async Task An_edit_made_while_a_first_send_waits_stopped_is_listed_after_the_retry_and_not_saved_as_sent()
    {
        _game.Inject("POST pois", 0, Fault.DropBefore);   // game, units and map arrive; points stop
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        await WaitForAsync("stopped");

        string rally = $"{{\"icon\":\"Rally\",\"color\":{0x22c55e},\"latE7\":302510000,\"lonE7\":-977510000,\"radiusM\":0,\"objective\":false,\"name\":\"Water point\",\"audience\":{{\"scope\":\"Faction\"}}}}";
        (await _owner.Client.PostAsync($"api/plans/{_planId}/map/pois", new StringContent(rally, System.Text.Encoding.UTF8, "application/json"))).EnsureSuccessStatusCode();
        await _f.DbAsync(async db =>
        {
            (await db.FactionPlans.SingleAsync(x => x.Id == _planId)).StartsOn = new DateOnly(2026, 12, 19);    // the game part already ran
            (await db.Squads.SingleAsync(x => x.Id == _side.ViperSquad)).Name = "1-1 Mamba";                     // the units part already ran
            EventPlayer kai = await db.EventPlayers.SingleAsync(x => x.FactionPlanId == _planId && x.Email == "kai@example.com");
            kai.SquadId = null; kai.PlatoonId = _side.SecondPlatoon;                                             // so did the roster
            await db.SaveChangesAsync();
            return 0;
        });

        _game.ClearFaults();
        (await _owner.Client.PostAsync($"api/plans/{_planId}/send/retry", null)).EnsureSuccessStatusCode();
        await WaitForAsync("done");

        JsonElement j = await ChangesAsync();
        j.GetProperty("hasBaseline").GetBoolean().Should().BeTrue();
        Titles(j).Should().BeEquivalentTo(
            ["KITE: 1-2 Cobra → 2nd Platoon (Raven)", "Unit renamed: 1-1 Viper → 1-1 Mamba", "Start moved: Sat Dec 12 → Sat Dec 19, 09:00"],
            "parts that ran before the edit did not see it, so it is a change. The point was added before the points part ran, so it went out and is not");
        Titles(j).Should().NotContain(t => t.Contains("Water point"));
        _game.PointNames(_game.GameIds().Single()).Should().Contain("Water point", "the control: the retry did send the point");
    }

    private async Task WaitForAsync(string want)
    {
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < until)
        {
            HttpResponseMessage res = await _owner.Client.GetAsync($"api/plans/{_planId}/send");
            if (res.StatusCode == HttpStatusCode.OK && (await res.JsonAsync()).GetProperty("state").GetString() == want) return;
            await Task.Delay(100);
        }
        throw new InvalidOperationException("send never reached " + want);
    }

    [Fact]
    public async Task Only_staff_may_read_the_list_and_a_plain_player_gets_no_roster()
    {
        await SendAsync();
        (await _side.Dana.Client.GetAsync(Route)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        Person stranger = await _f.PersonAsync();
        (await stranger.Client.GetAsync(Route)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await _f.ClientWith(null).GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        // The control: a co-leader reads it.
        (await ChangesAsync(_side.Atlas)).GetProperty("hasBaseline").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task The_list_shows_who_holds_the_send_lock_and_the_same_lock_that_blocks_a_second_send()
    {
        await SendAsync();
        (await ChangesAsync(_side.Atlas)).GetProperty("lock").ValueKind.Should().Be(JsonValueKind.Null);

        // A live job of any kind holds the one-per-plan lock. This one is the owner's, stopped on a part.
        await _f.DbAsync(async db =>
        {
            db.SendJobs.Add(new SendJob { FactionPlanId = _planId, SenderAccountId = _owner.Id, State = SendJobState.Stopped, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            return 0;
        });
        JsonElement mine = (await ChangesAsync()).GetProperty("lock");
        mine.GetProperty("mine").GetBoolean().Should().BeTrue();
        JsonElement theirs = (await ChangesAsync(_side.Atlas)).GetProperty("lock");
        theirs.GetProperty("mine").GetBoolean().Should().BeFalse();
        theirs.GetProperty("by").GetString().Should().Be("BARON");
        theirs.GetProperty("state").GetString().Should().Be("stopped");

        // The same row stops a second send: 409, not a second job.
        HttpResponseMessage second = await _side.Atlas.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { });
        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }
}
