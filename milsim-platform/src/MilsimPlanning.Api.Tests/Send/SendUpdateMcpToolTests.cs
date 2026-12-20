using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Plans;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// <c>send_to_tracking</c> in update mode (#1067), against a real first send and <see cref="FakeTrackingGame"/>.
/// NO TEST HERE CAN REACH A REAL TRACKING.
///
/// <para>THE QUESTIONS. Is the preview the same list the Send changes screen shows (G06)? Does the preview write
/// nothing? Can anything reach Tracking without a token that fits the same keys? Is a field move held when the
/// assistant gives no choice? Is a read token, a plain player, a side never sent and a missing sender access
/// refused in words, with no token? Does the audit say "via AI assistant"?</para>
/// </summary>
public class SendUpdateMcpToolTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private const string Tool = "send_to_tracking";

    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId;
    private ReadySide _side = null!;
    private Guid _eventId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true" });
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        (_owner, _planId) = await _f.NewPlanAsync();
        _game.OwnerEmail = _owner.Email.ToLowerInvariant();
        _side = await SendFixture.ReadyAsync(_f, _owner, _planId);
        // The first send is made as the screen makes it, which also makes the sender's Tracking access.
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        await WaitAsync();
        _eventId = _game.GameIds().Single();
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    private HttpClient Bot(string scope = "write", Person? who = null) =>
        _f.ClientWith(_f.Tracking.ApiToken((who ?? _owner).Id, (who ?? _owner).Email, name: "Claude", scope: scope));

    private Task<(JsonElement Answer, bool IsError)> CallAsync(HttpClient bot, object args) => McpCreatePlanTests.CallAsync(bot, Tool, args);

    private async Task WaitAsync()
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
            DateTime.UtcNow.Should().BeBefore(until, "the job should end");
            await Task.Delay(100);
        }
    }

    private Task<int> JobsAsync() => _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId));

    private Task PlanningAsync(string email, Action<EventPlayer> change) =>
        _f.DbAsync(async db => { change(await db.EventPlayers.SingleAsync(x => x.FactionPlanId == _planId && x.Email == email)); await db.SaveChangesAsync(); return 0; });

    /// <summary>The screen's own list: the keys G06 shows as sendable.</summary>
    private async Task<string[]> ScreenKeysAsync()
    {
        JsonElement list = await (await _owner.Client.GetAsync($"api/plans/{_planId}/send/changes")).JsonAsync();
        return [.. list.GetProperty("changes").EnumerateArray().Where(c => c.GetProperty("sendable").GetBoolean()).Select(c => c.GetProperty("key").GetString()!)];
    }

    private async Task<string> PreviewTokenAsync(HttpClient bot, object args)
    {
        (JsonElement a, bool err) = await CallAsync(bot, args);
        err.Should().BeFalse(a.ToString());
        a.GetProperty("status").GetString().Should().Be("needsConfirm");
        return a.GetProperty("confirmToken").GetString()!;
    }

    [Fact]
    public async Task The_preview_is_the_G06_list_and_changes_nothing()
    {
        string dana = _side.Dana.Email.ToLowerInvariant();
        string before = (await _owner.Client.GetStringAsync($"api/plans/{_planId}/send/changes"));
        await PlanningAsync(dana, p => p.UnitRole = UnitRole.PlatoonLeader);
        string[] screen = await ScreenKeysAsync();
        screen.Should().Contain($"role:{dana}", "the control: the screen lists the change");

        int jobs = await JobsAsync();
        (JsonElement a, bool err) = await CallAsync(Bot(), new { planId = _planId, mode = "update" });
        err.Should().BeFalse(a.ToString());
        a.GetProperty("status").GetString().Should().Be("needsConfirm");
        a.GetProperty("sent").GetBoolean().Should().BeFalse();
        a.GetProperty("sending").EnumerateArray().Select(c => c.GetProperty("key").GetString()).Should().BeEquivalentTo(screen, "the preview is the screen's list");
        a.GetProperty("trackingChecked").GetBoolean().Should().BeTrue();
        (await JobsAsync()).Should().Be(jobs, "a preview starts no job");
        _game.MemberOf(_eventId, dana)!.Value.Role.Should().Be("SquadLeader", "and writes nothing to Tracking");
        before.Should().NotBe(await _owner.Client.GetStringAsync($"api/plans/{_planId}/send/changes"));   // control: the list did change, so the preview is not an empty-list pass
    }

    [Fact]
    public async Task Nothing_reaches_Tracking_without_a_token_that_fits_and_a_good_one_sends_once()
    {
        string dana = _side.Dana.Email.ToLowerInvariant();
        await PlanningAsync(dana, p => p.UnitRole = UnitRole.PlatoonLeader);
        HttpClient bot = Bot();
        string good = await PreviewTokenAsync(bot, new { planId = _planId, mode = "update", changes = new[] { $"role:{dana}" } });
        int jobs = await JobsAsync();

        foreach (string bad in new[] { "cfm_notatoken", "x" })
        {
            (JsonElement refused, bool err) = await CallAsync(bot, new { planId = _planId, mode = "update", changes = new[] { $"role:{dana}" }, confirmToken = bad });
            err.Should().BeTrue();
            refused.GetProperty("reason").GetString().Should().Be("confirmInvalid");
        }
        // A token for other keys is refused: the person said yes to this list, not another.
        (JsonElement other, bool mismatch) = await CallAsync(bot, new { planId = _planId, mode = "update", changes = new[] { $"role:{dana}", "role:nobody@example.com" }, confirmToken = good });
        mismatch.Should().BeTrue(other.ToString());
        (await JobsAsync()).Should().Be(jobs);
        _game.MemberOf(_eventId, dana)!.Value.Role.Should().Be("SquadLeader");

        // CONTROL: the same token with the same keys sends.
        (JsonElement sent, bool failed) = await CallAsync(bot, new { planId = _planId, mode = "update", changes = new[] { $"role:{dana}" }, confirmToken = good });
        failed.Should().BeFalse(sent.ToString());
        sent.GetProperty("status").GetString().Should().Be("started");
        await WaitAsync();
        _game.MemberOf(_eventId, dana)!.Value.Role.Should().Be("PlatoonLeader");

        (JsonElement again, bool reused) = await CallAsync(bot, new { planId = _planId, mode = "update", changes = new[] { $"role:{dana}" }, confirmToken = good });
        reused.Should().BeTrue();
        again.GetProperty("reason").GetString().Should().Be("confirmUsed");
    }

    [Fact]
    public async Task A_move_made_in_the_field_is_held_back_unless_the_assistant_chooses_planning()
    {
        string kai = "kai@example.com";
        await PlanningAsync(kai, p => { p.SquadId = null; p.PlatoonId = _side.SecondPlatoon; });
        _game.MoveMember(_eventId, kai, "1st Platoon/1-1 Viper");   // a marshal moved Kai in the field
        HttpClient bot = Bot();

        (JsonElement pre, _) = await CallAsync(bot, new { planId = _planId, mode = "update" });
        pre.GetProperty("fieldMoves").EnumerateArray().Select(c => c.GetProperty("key").GetString()).Should().Contain($"move:{kai}");
        pre.GetProperty("heldBack").EnumerateArray().Select(k => k.GetString()).Should().Contain($"move:{kai}", "no choice was given");

        // No choice: the move is held and Kai stays where the marshal put them.
        string token = pre.GetProperty("confirmToken").GetString()!;
        (_, bool e1) = await CallAsync(bot, new { planId = _planId, mode = "update", confirmToken = token });
        e1.Should().BeFalse();
        await WaitAsync();
        _game.MemberOf(_eventId, kai)!.Value.Unit.Should().Be("1st Platoon/1-1 Viper", "a field move is never overwritten by default");
    }

    [Fact]
    public async Task A_read_token_a_player_and_a_side_never_sent_are_refused_with_no_token()
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId, "Pat Doe", "PAT");
        foreach (HttpClient who in new[] { Bot("read"), Bot(who: player) })
        {
            (JsonElement refused, bool err) = await CallAsync(who, new { planId = _planId, mode = "update" });
            err.Should().BeTrue();
            refused.ToString().Should().NotContain("confirmToken");
        }
        (_, bool ok) = await CallAsync(Bot(), new { planId = _planId, mode = "update" });   // control: the owner's write token is not refused
        ok.Should().BeFalse();

        (Person lone, Guid fresh) = await _f.NewPlanAsync();
        (JsonElement never, bool neverErr) = await CallAsync(Bot(who: lone), new { planId = fresh, mode = "update" });
        neverErr.Should().BeFalse(never.ToString());
        never.GetProperty("status").GetString().Should().Be("notSentYet");
        never.TryGetProperty("confirmToken", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Without_the_senders_Tracking_access_it_says_where_to_make_it_and_gives_no_token()
    {
        await PlanningAsync(_side.Dana.Email.ToLowerInvariant(), p => p.UnitRole = UnitRole.PlatoonLeader);
        await _f.DbAsync(async db => { db.SenderTokens.RemoveRange(db.SenderTokens); await db.SaveChangesAsync(); return 0; });
        (JsonElement a, bool err) = await CallAsync(Bot(), new { planId = _planId, mode = "update" });
        err.Should().BeTrue();
        a.GetProperty("reason").GetString().Should().Be("senderAccessNeeded");
        a.ToString().Should().NotContain("confirmToken");
    }

    [Fact]
    public async Task The_screens_own_route_still_refuses_a_token_and_the_activity_says_via_AI_assistant()
    {
        string dana = _side.Dana.Email.ToLowerInvariant();
        await PlanningAsync(dana, p => p.UnitRole = UnitRole.PlatoonLeader);
        HttpClient bot = Bot();
        (await bot.PostAsJsonAsync($"api/plans/{_planId}/send/update", new { keys = new[] { $"role:{dana}" } })).StatusCode
            .Should().Be(HttpStatusCode.Forbidden, "the REST route stays for a signed-in person; an assistant comes through the confirm step");

        string token = await PreviewTokenAsync(bot, new { planId = _planId, mode = "update" });
        (_, bool err) = await CallAsync(bot, new { planId = _planId, mode = "update", confirmToken = token });
        err.Should().BeFalse();
        await WaitAsync();
        JsonElement[] items = (await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/activity"))!.EnumerateArray().ToArray();
        items.Should().Contain(e => e.GetProperty("action").GetString() == "send.updateStarted" && e.GetProperty("via").GetString() == "AI assistant (Claude)");
    }
}
