using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Plans;
using MilsimPlanning.Api.Recruiting;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Plans;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// Withdraw a side and delete an empty plan (#1068, board S04), against <see cref="FakeTrackingGame"/>.
///
/// <para>THE QUESTIONS. Does a typed name stand between a click and a game that cannot come back? Does a
/// refusal or failure from Tracking leave the plan as it was? Do the owner AND a co-leader get through, and a
/// player and a stranger not? Is every sender token queued for revoke, and the join link closed? Does delete
/// refuse a plan with a player or a send in it, for everybody but the owner?</para>
/// </summary>
public class WithdrawTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId;
    private Guid _gameId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true" });
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        (_owner, _planId) = await _f.NewPlanAsync();
        _game.OwnerEmail = _owner.Email.ToLowerInvariant();
        await SendFixture.ReadyAsync(_f, _owner, _planId);
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        await WaitDoneAsync();
        _gameId = _game.GameIds().Single();
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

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

    private string Url => $"api/plans/{_planId}/withdraw";
    private Task<HttpResponseMessage> Withdraw(Person who, object? body = null) => who.Client.PostAsJsonAsync(Url, body ?? new { confirmName = "Raven" });
    private Task<PlanStatus> StatusAsync() => _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.Status).SingleAsync());
    private (int Games, int Units, int Members, int Pois, int Zones, int Orders) Counts => _game.Counts(_gameId);

    // ── Withdraw ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_view_says_what_is_there_and_the_owner_can_delete_nothing_because_the_side_was_sent()
    {
        HttpResponseMessage res = await _owner.Client.GetAsync(Url);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement v = await res.JsonAsync();
        v.GetProperty("state").GetString().Should().Be("inTracking");
        v.GetProperty("canWithdraw").GetBoolean().Should().BeTrue();
        v.GetProperty("canDelete").GetBoolean().Should().BeFalse();
        v.GetProperty("deleteBlockedReason").GetString().Should().Contain("Withdraw it first");
        v.GetProperty("players").GetInt32().Should().BeGreaterThan(0);
        v.GetProperty("message").GetString().Should().Contain("Raven is withdrawn");
    }

    [Fact]
    public async Task The_owner_withdraws_and_the_game_ends_the_order_is_posted_the_link_closes_and_tokens_are_queued()
    {
        _game.StateOf(_gameId).Should().NotBe("Ended", "a control: the game is live before");
        int ordersBefore = Counts.Orders;
        (await _f.DbAsync(db => db.SenderTokens.CountAsync(t => t.FactionPlanId == _planId && t.RevokedAt == null))).Should().BeGreaterThan(0, "the send made one");

        HttpResponseMessage res = await Withdraw(_owner);
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        JsonElement r = await res.JsonAsync();
        r.GetProperty("gameEnded").GetBoolean().Should().BeTrue();
        r.GetProperty("orderPosted").GetBoolean().Should().BeTrue();

        _game.StateOf(_gameId).Should().Be("Ended");
        Counts.Orders.Should().Be(ordersBefore + 1, "the order 'Raven is withdrawn' is in the game");
        (await StatusAsync()).Should().Be(PlanStatus.Ended);
        FactionPlan plan = await _f.DbAsync(db => db.FactionPlans.AsNoTracking().SingleAsync(p => p.Id == _planId));
        plan.JoinLinkClosedAt.Should().NotBeNull();
        RecruitingService.IsLinkOpen(plan, DateTimeOffset.UtcNow).Should().BeFalse();

        // Token revocation is queued, for every token of the plan, with the reason that says why.
        List<SenderToken> tokens = await _f.DbAsync(db => db.SenderTokens.AsNoTracking().Where(t => t.FactionPlanId == _planId).ToListAsync());
        tokens.Should().NotBeEmpty();
        tokens.Should().OnlyContain(t => t.RevokeRequestedAt != null && t.RevokeReason == "gameEnded");
        (await _f.DbAsync(db => db.PlanActivities.CountAsync(a => a.FactionPlanId == _planId && a.Action == "plan.withdrawn"))).Should().Be(1);

        // And the screen says it is done: a second withdraw is refused in words.
        HttpResponseMessage again = await Withdraw(_owner);
        again.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await again.ReasonAsync()).Should().Be("alreadyWithdrawn");
    }

    [Fact]
    public async Task Without_the_typed_name_nothing_changes()
    {
        foreach (object body in new object[] { new { }, new { confirmName = "" }, new { confirmName = "Falcon" }, new { confirmName = "Raven Ridge" } })
        {
            HttpResponseMessage res = await Withdraw(_owner, body);
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await res.ReasonAsync()).Should().Be("confirmName");
        }
        _game.StateOf(_gameId).Should().NotBe("Ended");
        (await StatusAsync()).Should().Be(PlanStatus.InTracking);
        (await _f.DbAsync(db => db.SenderTokens.CountAsync(t => t.FactionPlanId == _planId && t.RevokeRequestedAt != null))).Should().Be(0);

        // CONTROL: the right name, in other case and with spaces round it, is accepted.
        (await Withdraw(_owner, new { confirmName = "  raven " })).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_co_leader_can_withdraw()
    {
        Person coLeader = await _f.NewCoLeaderAsync(_planId);
        (await Withdraw(coLeader)).StatusCode.Should().Be(HttpStatusCode.OK);
        _game.StateOf(_gameId).Should().Be("Ended");
        (await StatusAsync()).Should().Be(PlanStatus.Ended);
    }

    [Fact]
    public async Task A_player_and_a_stranger_cannot_see_or_withdraw()
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId, "Sam Player", "VIPER");
        Person stranger = await _f.PersonAsync();
        foreach (Person who in new[] { player, stranger })
        {
            (await who.Client.GetAsync(Url)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
            (await Withdraw(who)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        }
        _game.StateOf(_gameId).Should().NotBe("Ended");
        (await StatusAsync()).Should().Be(PlanStatus.InTracking);
        // CONTROL: the owner gets the view.
        (await _owner.Client.GetAsync(Url)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_side_that_was_never_sent_has_no_game_to_end()
    {
        (Person owner2, Guid draft) = await _f.NewPlanAsync();
        HttpResponseMessage res = await owner2.Client.PostAsJsonAsync($"api/plans/{draft}/withdraw", new { confirmName = "Raven" });
        // The side name of a fresh plan is not "Raven"; the name check comes first, so ask with the real one.
        string side = await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == draft).Select(p => p.ShortName ?? p.SideName).SingleAsync());
        res = await owner2.Client.PostAsJsonAsync($"api/plans/{draft}/withdraw", new { confirmName = side });
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.ReasonAsync()).Should().Be("notInTracking");
    }

    [Fact]
    public async Task When_Tracking_does_not_answer_the_plan_is_left_as_it_was_and_a_second_try_finishes()
    {
        _game.Inject("POST end", 0, Fault.DropBefore);
        HttpResponseMessage failed = await Withdraw(_owner);
        failed.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await StatusAsync()).Should().Be(PlanStatus.InTracking);
        (await _f.DbAsync(db => db.SenderTokens.CountAsync(t => t.FactionPlanId == _planId && t.RevokeRequestedAt != null))).Should().Be(0);
        (await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.JoinLinkClosedAt).SingleAsync())).Should().BeNull();

        (await Withdraw(_owner)).StatusCode.Should().Be(HttpStatusCode.OK);
        _game.StateOf(_gameId).Should().Be("Ended");
        (await StatusAsync()).Should().Be(PlanStatus.Ended);
        Counts.Orders.Should().BeLessThan(10);
    }

    [Fact]
    public async Task A_game_that_already_ended_in_Tracking_is_not_ended_twice_and_the_side_is_still_marked()
    {
        _game.SetState(_gameId, "Ended");
        int ends = _f.TrackingApi.Requests.Count(r => r.PathAndQuery.EndsWith("/end"));
        (await Withdraw(_owner)).StatusCode.Should().Be(HttpStatusCode.OK);
        _f.TrackingApi.Requests.Count(r => r.PathAndQuery.EndsWith("/end")).Should().Be(ends, "there was nothing to end");
        (await StatusAsync()).Should().Be(PlanStatus.Ended);
    }

    [Fact]
    public async Task The_email_goes_only_when_asked_and_with_the_leaders_own_text()
    {
        int baseline = _f.Email.Sent.Count;
        (await Withdraw(_owner, new { confirmName = "Raven", emailPlayers = false })).StatusCode.Should().Be(HttpStatusCode.OK);
        await Task.Delay(1500);
        _f.Email.Sent.Skip(baseline).Where(m => m.Subject.Contains("is withdrawn from")).Should().BeEmpty("nobody asked for mail");
    }

    [Fact]
    public async Task The_email_reaches_the_side_with_the_text_the_leader_wrote()
    {
        JsonElement r = await (await Withdraw(_owner, new { confirmName = "Raven", emailPlayers = true, message = "Raven stands down. Refunds come from the event." })).JsonAsync();
        r.GetProperty("emailed").GetInt32().Should().BeGreaterThan(0);
        DateTime until = DateTime.UtcNow.AddSeconds(20);
        while (!_f.Email.Sent.Any(m => m.Subject.Contains("is withdrawn from")) && DateTime.UtcNow < until) await Task.Delay(200);
        var mails = _f.Email.Sent.Where(m => m.Subject.Contains("is withdrawn from")).ToList();
        mails.Should().NotBeEmpty();
        mails.Should().OnlyContain(m => m.Text.Contains("Raven stands down. Refunds come from the event."));
    }

    [Fact]
    public async Task The_sender_token_is_revoked_at_the_senders_next_sign_in_after_the_game_ends()
    {
        (await Withdraw(_owner)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _owner.Client.GetAsync("api/account")).EnsureSuccessStatusCode();
        SenderToken done = await _f.DbAsync(db => db.SenderTokens.AsNoTracking().SingleAsync(t => t.FactionPlanId == _planId && t.AccountId == _owner.Id));
        done.RevokedAt.Should().NotBeNull();
        done.RevokeReason.Should().Be("gameEnded");
    }

    // ── Review M1d (#1289) ───────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_withdrawn_side_can_neither_list_nor_send_changes()
    {
        string changes = $"api/plans/{_planId}/send/changes";
        // CONTROL: before the withdraw the same three routes answer.
        (await _owner.Client.GetAsync(changes)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _owner.Client.GetAsync($"{changes}/review")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await (await _owner.Client.GetAsync($"api/plans/{_planId}/send/tracking")).JsonAsync()).GetProperty("planEnded").GetBoolean().Should().BeFalse();

        (await Withdraw(_owner)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await _owner.Client.GetAsync($"api/plans/{_planId}/send/tracking")).JsonAsync()).GetProperty("planEnded").GetBoolean().Should().BeTrue("G03 hides Send changes for an ended side");
        int jobs = await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId));

        HttpResponseMessage list = await _owner.Client.GetAsync(changes);
        list.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await list.ReasonAsync()).Should().Be("planEnded");
        HttpResponseMessage review = await _owner.Client.GetAsync($"{changes}/review");
        review.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await review.ReasonAsync()).Should().Be("planEnded");
        HttpResponseMessage update = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send/update", new { keys = new[] { "role:x@example.com" } });
        update.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await update.ReasonAsync()).Should().Be("planEnded");
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId))).Should().Be(jobs, "no job was queued against the ended game");
    }

    [Fact]
    public async Task When_the_game_cannot_be_ended_no_order_is_posted_in_it()
    {
        int ordersBefore = Counts.Orders;
        _game.Inject("POST end", 0, Fault.DropBefore);
        (await Withdraw(_owner)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        _game.StateOf(_gameId).Should().NotBe("Ended");
        Counts.Orders.Should().Be(ordersBefore, "'Raven is withdrawn' must not be in a game that goes on");

        // CONTROL: the second try ends the game and posts the order, once.
        (await Withdraw(_owner)).StatusCode.Should().Be(HttpStatusCode.OK);
        _game.StateOf(_gameId).Should().Be("Ended");
        Counts.Orders.Should().Be(ordersBefore + 1);
    }

    [Fact]
    public async Task Withdraw_clears_the_map_reminder_flag_of_the_side()
    {
        await _f.DbAsync(async db => { await db.SendJobs.Where(j => j.FactionPlanId == _planId).ExecuteUpdateAsync(s => s.SetProperty(j => j.RemindPlayers, true)); return 0; });
        (await Withdraw(_owner)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId && j.RemindPlayers))).Should().Be(0);
    }

    // ── Delete ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_owner_deletes_an_empty_plan_and_a_co_leader_cannot()
    {
        (Person owner2, Guid empty) = await _f.NewPlanAsync();
        Person coLeader = await _f.NewCoLeaderAsync(empty);
        HttpResponseMessage refused = await coLeader.Client.DeleteAsync($"api/plans/{empty}?confirmName=Task%20Force%20Raven");
        refused.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await _f.DbAsync(db => db.FactionPlans.AnyAsync(p => p.Id == empty))).Should().BeTrue("the co-leader was refused");

        JsonElement view = await (await owner2.Client.GetAsync($"api/plans/{empty}/withdraw")).JsonAsync();
        view.GetProperty("canDelete").GetBoolean().Should().BeTrue();
        (await coLeader.Client.GetAsync($"api/plans/{empty}/withdraw")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await coLeader.Client.GetAsync($"api/plans/{empty}/withdraw")).JsonAsync()).GetProperty("canDelete").GetBoolean().Should().BeFalse("only the owner may");

        (await owner2.Client.DeleteAsync($"api/plans/{empty}?confirmName=Task%20Force%20Raven")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _f.DbAsync(db => db.FactionPlans.AnyAsync(p => p.Id == empty))).Should().BeFalse();
    }

    [Fact]
    public async Task A_plan_that_is_in_Tracking_cannot_be_deleted_until_it_is_withdrawn()
    {
        // In Tracking: refused, and nothing is lost. The owner is told to withdraw first.
        HttpResponseMessage sent = await _owner.Client.DeleteAsync($"api/plans/{_planId}?confirmName=Raven");
        sent.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await sent.ReasonAsync()).Should().Be("cannotDelete");
        (await sent.Content.ReadAsStringAsync()).Should().Contain("Withdraw");
        (await _f.DbAsync(db => db.FactionPlans.AnyAsync(p => p.Id == _planId))).Should().BeTrue();
        (await _f.DbAsync(db => db.EventPlayers.CountAsync(p => p.FactionPlanId == _planId))).Should().BeGreaterThan(0);
        _game.StateOf(_gameId).Should().NotBe("Ended", "a refused delete must not end the game");

        // After the withdraw (the control): the same call goes through, roster and all, and the game stays in Tracking.
        (await Withdraw(_owner)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _owner.Client.DeleteAsync($"api/plans/{_planId}?confirmName=Raven")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _f.DbAsync(db => db.FactionPlans.AnyAsync(p => p.Id == _planId))).Should().BeFalse();
        (await _f.DbAsync(db => db.EventPlayers.CountAsync(p => p.FactionPlanId == _planId))).Should().Be(0);
        _game.StateOf(_gameId).Should().Be("Ended", "Planning does not delete the game in Tracking");
    }


    [Fact]
    public async Task Delete_needs_the_side_name_typed()
    {
        (Person owner2, Guid draft) = await _f.NewPlanAsync();
        HttpResponseMessage none = await owner2.Client.DeleteAsync($"api/plans/{draft}");
        none.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await none.ReasonAsync()).Should().Be("confirmName");
        (await owner2.Client.DeleteAsync($"api/plans/{draft}?confirmName=Falcon")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _f.DbAsync(db => db.FactionPlans.AnyAsync(p => p.Id == draft))).Should().BeTrue("a wrong name changes nothing");
        // Control: the right name, in any case, deletes.
        (await owner2.Client.DeleteAsync($"api/plans/{draft}?confirmName=task%20force%20RAVEN")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }
}
