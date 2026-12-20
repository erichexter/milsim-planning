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
/// The role route (#1072, T11): does Planning use <c>PUT …/members/{wire}/role</c> when Tracking's /meta lists
/// <c>members.role</c>, and fall back to the roster import when it does not? Both must keep a move a marshal
/// made in the field and must change the role. Through HTTP, against a real first send and the fake game.
/// </summary>
public class SendRoleRouteTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId;
    private ReadySide _side = null!;
    private Guid _eventId;

    public Task InitializeAsync() => Task.CompletedTask;

    /// <summary>/meta is set BEFORE the first send, because Planning caches it for five minutes.</summary>
    private async Task StartAsync(params string[] features)
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true" });
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        _f.TrackingApi.On("GET meta", 200, $$"""{"apiVersion":"1.0.5","features":["joinCodes.kind","me"{{string.Concat(features.Select(f => $",\"{f}\""))}}]}""");
        (_owner, _planId) = await _f.NewPlanAsync();
        _game.OwnerEmail = _owner.Email.ToLowerInvariant();
        _side = await SendFixture.ReadyAsync(_f, _owner, _planId);
        await WaitAsync(() => _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { }));
        _eventId = _game.GameIds().Single();
    }

    public async Task DisposeAsync() { if (_f is not null) await SendFixture.DisposeSettledAsync(_f); }

    private string Api(string tail) => $"api/plans/{_planId}/send/{tail}";

    /// <summary>Starts a job and waits for it to end. Returns the job's final state word.</summary>
    private async Task<string> WaitAsync(Func<Task<HttpResponseMessage>> start)
    {
        HttpResponseMessage first = await start();
        first.StatusCode.Should().Be(HttpStatusCode.Accepted, await first.Content.ReadAsStringAsync());
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            HttpResponseMessage res = await _owner.Client.GetAsync($"api/plans/{_planId}/send");
            if (res.StatusCode == HttpStatusCode.OK)
            {
                string state = (await res.JsonAsync()).GetProperty("state").GetString()!;
                if (state is "done" or "stopped") return state;
            }
            DateTime.UtcNow.Should().BeBefore(until, "the job should end");
            await Task.Delay(100);
        }
    }

    /// <summary>The app's clock is fixed in tests, so each job is made a minute later: "the latest finished job" is the one that ran last.</summary>
    private async Task<string> UpdateAsync(object[] keys, object? choices = null, Person? who = null)
    {
        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        return await WaitAsync(() => (who ?? _owner).Client.PostAsJsonAsync(Api("update"), new { keys, choices = choices ?? new { } }));
    }

    private async Task<JsonElement> ChangesAsync()
    {
        HttpResponseMessage res = await _owner.Client.GetAsync(Api("changes"));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return await res.JsonAsync();
    }

    private async Task<string[]> KeysAsync() => [.. (await ChangesAsync()).GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("key").GetString()!)];

    private async Task PlanningAsync(string email, Action<EventPlayer> change) =>
        await _f.DbAsync(async db => { change(await db.EventPlayers.SingleAsync(x => x.FactionPlanId == _planId && x.Email == email)); await db.SaveChangesAsync(); return 0; });

    private int RolePuts() => _f.TrackingApi.Requests.Count(r => r.Method == "PUT" && r.PathAndQuery.EndsWith("/role"));

    /// <summary>Dana is promoted in Planning after a marshal moved her in the field. Returns her address.</summary>
    private async Task<string> PromoteAfterFieldMoveAsync()
    {
        string dana = _side.Dana.Email.ToLowerInvariant();
        _game.MoveMember(_eventId, dana, "2nd Platoon");
        await PlanningAsync(dana, p => p.UnitRole = UnitRole.PlatoonLeader);
        return dana;
    }

    [Fact]
    public async Task With_the_route_a_promotion_uses_it_sends_no_roster_row_and_keeps_the_field_move()
    {
        await StartAsync("members.role");
        string dana = await PromoteAfterFieldMoveAsync();
        int imports = _game.ImportCalls;

        JsonElement row = (await ChangesAsync()).GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("key").GetString() == $"role:{dana}");
        row.GetProperty("sendable").GetBoolean().Should().BeTrue();
        row.GetProperty("detail").GetString().Should().Contain("role route");

        (await UpdateAsync([$"role:{dana}"])).Should().Be("done");

        RolePuts().Should().Be(1);
        _game.ImportCalls.Should().Be(imports, "a role-only change must not go through the import, which overwrites unit and callsign");
        var now = _game.MemberOf(_eventId, dana)!.Value;
        (now.Role, now.Unit, now.Callsign).Should().Be(("PlatoonLeader", "2nd Platoon", "VIPER"));
        (await KeysAsync()).Should().NotContain($"role:{dana}");
    }

    [Fact]
    public async Task Without_the_route_a_promotion_falls_back_to_the_import_and_still_keeps_the_field_move()
    {
        await StartAsync();   // /meta lists no members.role
        string dana = await PromoteAfterFieldMoveAsync();
        int imports = _game.ImportCalls;

        JsonElement row = (await ChangesAsync()).GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("key").GetString() == $"role:{dana}");
        row.GetProperty("sendable").GetBoolean().Should().BeTrue("the fallback works, so the row is not greyed out");
        row.GetProperty("detail").GetString().Should().NotContain("role route");

        (await UpdateAsync([$"role:{dana}"])).Should().Be("done");

        RolePuts().Should().Be(0);
        _game.ImportCalls.Should().Be(imports + 1);
        var now = _game.MemberOf(_eventId, dana)!.Value;
        (now.Role, now.Unit).Should().Be(("PlatoonLeader", "2nd Platoon"));
    }

    [Fact]
    public async Task A_member_removed_in_Tracking_is_not_brought_back_by_the_route()
    {
        await StartAsync("members.role");
        string dana = _side.Dana.Email.ToLowerInvariant();
        _game.RevokeMember(_eventId, dana);
        await PlanningAsync(dana, p => p.UnitRole = UnitRole.PlatoonLeader);

        (await UpdateAsync([$"role:{dana}"])).Should().Be("done");

        RolePuts().Should().Be(0, "a revoked member is never written, by any route");
        _game.MemberOf(_eventId, dana)!.Value.Revoked.Should().BeTrue();
    }
}
