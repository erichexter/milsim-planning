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
/// Co-leader changes after the send reach Tracking (#1292, review M7). A co-leader is a Faction leader in Tracking, who can
/// move players and end the game. The review proved two holes: removing one from the staff left them a Faction leader
/// (R10), and adding one after the send never reached Tracking (R14). A third followed from reading: a co-leader with no
/// member row got a 403 that marked the sender's token as lost.
/// </summary>
public class SendCoLeaderUpdateTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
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
        await WaitAsync(_owner, () => _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { }));
        _eventId = _game.GameIds().Single();
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    private string Api(string tail) => $"api/plans/{_planId}/send/{tail}";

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

    private async Task<string> UpdateAsync(object[] keys, Person? who = null)
    {
        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        Person by = who ?? _owner;
        return await WaitAsync(by, () => by.Client.PostAsJsonAsync(Api("update"), new { keys, choices = new { } }));
    }

    private async Task<string[]> KeysAsync()
    {
        HttpResponseMessage res = await _owner.Client.GetAsync(Api("changes"));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return [.. (await res.JsonAsync()).GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("key").GetString()!)];
    }

    private Task RemoveStaffAsync(Guid accountId) => _f.DbAsync(async db =>
    {
        db.FactionStaff.Remove(await db.FactionStaff.SingleAsync(s => s.FactionPlanId == _planId && s.AccountId == accountId));
        return await db.SaveChangesAsync();
    });

    private async Task<(Person Person, string Email)> NewConfirmedCoLeaderAsync()
    {
        Person p = await _f.NewCoLeaderAsync(_planId);
        await _f.ConfirmEmailAsync(p.Client, p.Email);
        return (p, p.Email.ToLowerInvariant());
    }

    [Fact]
    public async Task R10_a_removed_co_leader_is_revoked_in_Tracking()
    {
        string atlas = _side.Atlas.Email.ToLowerInvariant();
        _game.MemberOf(_eventId, atlas)!.Value.Role.Should().Be("FactionLeader", "control: the first send made Atlas a Faction leader");
        (await KeysAsync()).Should().NotContain(k => k.StartsWith("coleader"), "control: nothing changed yet");

        await RemoveStaffAsync(_side.Atlas.Id);
        (await KeysAsync()).Should().Contain($"coleaderRemove:{atlas}");

        (await UpdateAsync([$"coleaderRemove:{atlas}"])).Should().Be("done");
        _game.MemberOf(_eventId, atlas)!.Value.Revoked.Should().BeTrue("a removed co-leader who is not on the roster must not keep the Faction leader role");
        (await KeysAsync()).Should().NotContain(k => k.StartsWith("coleader"), "what was sent leaves the list");
    }

    [Fact]
    public async Task R14_a_co_leader_added_after_the_send_is_made_a_Faction_leader_and_an_unconfirmed_one_is_not()
    {
        (Person late, string email) = await NewConfirmedCoLeaderAsync();
        Person unconfirmed = await _f.NewCoLeaderAsync(_planId);
        _game.MemberOf(_eventId, email).Should().BeNull("control: Tracking does not have them yet");

        string[] keys = await KeysAsync();
        keys.Should().Contain($"coleaderAdd:{email}");
        keys.Should().NotContain(k => k.Contains(unconfirmed.Email.ToLowerInvariant()), "only a confirmed email gains a role (Q18)");

        (await UpdateAsync([$"coleaderAdd:{email}"])).Should().Be("done");
        _game.MemberOf(_eventId, email)!.Value.Role.Should().Be("FactionLeader");
        _game.MemberOf(_eventId, unconfirmed.Email.ToLowerInvariant()).Should().BeNull();
        _ = late;
    }

    [Fact]
    public async Task A_co_leader_who_is_not_in_the_game_is_refused_with_a_sentence_and_the_token_is_kept()
    {
        (Person late, string email) = await NewConfirmedCoLeaderAsync();
        _game.MineEmpty = true;   // Tracking has no member row for this person
        HttpResponseMessage res = await late.Client.PostAsJsonAsync(Api("update"), new { keys = new[] { $"coleaderAdd:{email}" }, choices = new { } });
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.Content.ReadAsStringAsync()).Should().Contain("notInGame").And.Contain("co-leader added");
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId && j.Kind == SendJobKinds.Update))).Should().Be(0, "no job was made");
        (await _f.DbAsync(db => db.SenderTokens.CountAsync(t => t.FactionPlanId == _planId && t.RevokeRequestedAt != null))).Should().Be(0);
    }

    [Fact]
    public async Task A_403_for_rank_stops_the_job_in_words_and_does_not_mark_the_token_lost()
    {
        string atlas = _side.Atlas.Email.ToLowerInvariant();
        await RemoveStaffAsync(_side.Atlas.Id);
        _game.Inject("POST members/{w}/revoke", 0, Fault.Error403);
        (await UpdateAsync([$"coleaderRemove:{atlas}"])).Should().Be("stopped");
        (await _f.DbAsync(db => db.SenderTokens.CountAsync(t => t.FactionPlanId == _planId && t.RevokeRequestedAt != null)))
            .Should().Be(0, "a 403 means the person may not do this. The token itself is good");
        (await _owner.Client.GetAsync($"api/plans/{_planId}/send")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await _owner.Client.GetAsync($"api/plans/{_planId}/send")).Content.ReadAsStringAsync()).Should().NotContain("no longer accepts");
    }
}
