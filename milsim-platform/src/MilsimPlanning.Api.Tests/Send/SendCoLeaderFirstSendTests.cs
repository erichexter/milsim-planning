using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Send;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// A co-leader makes the first send (BUILD-PLAN 6.4 test 8), and the plan owner must still lead the side in Tracking (#1383).
/// The send put "every co-leader" in the game as Faction leader, and read that list as <c>Role == CoLeader</c>. The owner
/// has <c>Role == Owner</c>, so a co-leader's send left the owner out: Tracking said "You are not on this event", and the
/// owner could not send an update. Every leader but the sender goes in now, the owner too.
/// </summary>
public class SendCoLeaderFirstSendTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true);   // a role above Soldier needs a confirmed email (Q18), the owner's too
        _side = await SendFixture.ReadyAsync(_f, _owner, _planId);
        // The co-leader sends: Tracking makes the token's owner the game's owner.
        _game.OwnerEmail = _side.Atlas.Email.ToLowerInvariant();
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    private string Api(string tail) => $"api/plans/{_planId}/send/{tail}";
    private string OwnerEmail => _owner.Email.ToLowerInvariant();

    private async Task<string> WaitAsync(Person who, Func<Task<HttpResponseMessage>> start)
    {
        HttpResponseMessage first = await start();
        first.StatusCode.Should().Be(HttpStatusCode.Accepted, await first.Content.ReadAsStringAsync());
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            HttpResponseMessage res = await who.Client.GetAsync($"api/plans/{_planId}/send");
            if (res.StatusCode == HttpStatusCode.OK)
            {
                string state = (await res.JsonAsync()).GetProperty("state").GetString()!;
                if (state is "done" or "stopped") return state;
            }
            DateTime.UtcNow.Should().BeBefore(until, "the job should end");
            await Task.Delay(100);
        }
    }

    private Task<string> CoLeaderSendsAsync() => WaitAsync(_side.Atlas, () => _side.Atlas.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { }));

    private async Task<string[]> KeysAsync(Person who)
    {
        HttpResponseMessage res = await who.Client.GetAsync(Api("changes"));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return [.. (await res.JsonAsync()).GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("key").GetString()!)];
    }

    [Fact]
    public async Task A_co_leaders_first_send_puts_the_owner_in_the_game_as_a_Faction_leader()
    {
        (await CoLeaderSendsAsync()).Should().Be("done");
        Guid eventId = _game.GameIds().Single();

        _game.MemberOf(eventId, _side.Atlas.Email.ToLowerInvariant())!.Value.Role.Should().Be("FactionLeader", "control: the sender owns the game");
        var owner = _game.MemberOf(eventId, OwnerEmail);
        owner.Should().NotBeNull("the plan owner leads the side and must be in the game (#1383)");
        owner!.Value.Role.Should().Be("FactionLeader");
        _game.Roster(eventId).Count(r => r.Email == OwnerEmail).Should().Be(1, "the owner is one row, not also a player row");

        // The baseline knows the owner went in, so G06 does not offer them again, to either leader.
        (await KeysAsync(_side.Atlas)).Should().NotContain(k => k.StartsWith("coleader"));
        (await KeysAsync(_owner)).Should().NotContain(k => k.StartsWith("coleader"));
    }

    [Fact]
    public async Task An_owner_with_an_unconfirmed_email_is_not_raised_by_a_co_leaders_send()
    {
        await _f.DbAsync(async db =>
        {
            var a = await db.Accounts.SingleAsync(x => x.Id == _owner.Id);
            a.EmailConfirmedAt = null; a.EmailConfirmedFor = null;
            return await db.SaveChangesAsync();
        });
        (await CoLeaderSendsAsync()).Should().Be("done");
        _game.MemberOf(_game.GameIds().Single(), OwnerEmail).Should().BeNull("Q18: only a confirmed email gains a role, the same rule as a co-leader");
    }

    [Fact]
    public async Task The_owners_own_first_send_does_not_list_the_owner_as_a_co_leader()
    {
        _game.OwnerEmail = OwnerEmail;   // control: the owner sends, as most tests do
        (await WaitAsync(_owner, () => _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { }))).Should().Be("done");
        Guid eventId = _game.GameIds().Single();
        _game.Roster(eventId).Where(r => r.Role == "FactionLeader").Select(r => r.Email).Should()
            .BeEquivalentTo([OwnerEmail, _side.Atlas.Email.ToLowerInvariant()]);
        SendJob job = await _f.DbAsync(db => db.SendJobs.AsNoTracking().SingleAsync(j => j.FactionPlanId == _planId));
        SentState.FromJson(job.SentSnapshotJson)!.CoLeaders!.Select(c => c.Email).Should().Equal(_side.Atlas.Email.ToLowerInvariant());
    }

    [Fact]
    public async Task A_game_sent_before_the_fix_offers_the_missing_owner_on_G06_and_the_update_adds_them()
    {
        (await CoLeaderSendsAsync()).Should().Be("done");
        Guid eventId = _game.GameIds().Single();
        // Make it the game a co-leader's send made before #1383: the owner is not in Tracking, nor in the baseline.
        _game.RemovePlayer(eventId, OwnerEmail);
        await _f.DbAsync(async db =>
        {
            SendJob job = await db.SendJobs.SingleAsync(j => j.FactionPlanId == _planId);
            SentState then = SentState.FromJson(job.SentSnapshotJson)!;
            job.SentSnapshotJson = (then with { CoLeaders = [.. then.CoLeaders!.Where(c => c.Email != OwnerEmail)] }).ToJson();
            return await db.SaveChangesAsync();
        });
        _game.MemberOf(eventId, OwnerEmail).Should().BeNull("control: the owner is out of the game");

        (await KeysAsync(_side.Atlas)).Should().Contain($"coleaderAdd:{OwnerEmail}", "the sender can repair it from G06");

        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        (await WaitAsync(_side.Atlas, () => _side.Atlas.Client.PostAsJsonAsync(Api("update"), new { keys = new[] { $"coleaderAdd:{OwnerEmail}" }, choices = new { } })))
            .Should().Be("done");
        _game.MemberOf(eventId, OwnerEmail)!.Value.Role.Should().Be("FactionLeader");
        (await KeysAsync(_side.Atlas)).Should().NotContain(k => k.StartsWith("coleader"));
    }

    [Fact]
    public async Task Review_says_Tracking_refused_and_not_that_it_did_not_answer_when_the_reader_is_not_in_the_game()
    {
        (await CoLeaderSendsAsync()).Should().Be("done");
        (await _owner.Client.PostAsync(Api("token"), null)).StatusCode.Should().Be(HttpStatusCode.Created);
        _game.Inject("GET roster", 0, Fault.Error403, times: 99);
        JsonElement review = await (await _owner.Client.GetAsync(Api("changes/review"))).JsonAsync();
        string note = review.GetProperty("reason").GetString()!;
        note.Should().NotContain("did not answer", "Tracking did answer: it said 403");
        note.Should().Contain("not a Faction leader");

        _game.ClearFaults();
        _game.Inject("GET roster", 0, Fault.Error500, times: 99);
        (await (await _owner.Client.GetAsync(Api("changes/review"))).JsonAsync()).GetProperty("reason").GetString().Should()
            .Contain("did not answer", "control: a 5xx is still 'did not answer'");
    }
}
