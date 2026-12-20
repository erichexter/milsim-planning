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
/// A first send that made the game and then stopped on a later part (review M1d M4, #1289). The game exists in
/// Tracking with units and players, but the plan is not <c>InTracking</c>. Before the fix, withdraw said "not in
/// Tracking, delete the plan" and delete said "withdraw it instead": both 409, and the game could not be ended.
/// </summary>
public class WithdrawStoppedSendTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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
        _game.Inject("POST units", 0, Fault.Error500, times: 99);   // the game is made, then the units part fails
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            HttpResponseMessage res = await _owner.Client.GetAsync($"api/plans/{_planId}/send");
            if (res.StatusCode == HttpStatusCode.OK && (await res.JsonAsync()).GetProperty("state").GetString() == "stopped") break;
            if (DateTime.UtcNow > until) throw new TimeoutException("the send did not stop");
            await Task.Delay(100);
        }
        _game.ClearFaults();
        _gameId = _game.GameIds().Single();
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    private string Url => $"api/plans/{_planId}/withdraw";
    private Task<PlanStatus> StatusAsync() => _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.Status).SingleAsync());

    [Fact]
    public async Task Withdraw_ends_a_game_that_a_stopped_send_made()
    {
        // The setup is what the finding describes: a game exists, the plan is not InTracking, the job is stopped.
        _game.StateOf(_gameId).Should().NotBe("Ended");
        (await StatusAsync()).Should().NotBe(PlanStatus.InTracking);
        JsonElement view = await (await _owner.Client.GetAsync(Url)).JsonAsync();
        view.GetProperty("canWithdraw").GetBoolean().Should().BeTrue("there is a game to end");
        view.GetProperty("state").GetString().Should().Be("inTracking");

        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(Url, new { confirmName = view.GetProperty("side").GetString() });
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        _game.StateOf(_gameId).Should().Be("Ended");
        (await StatusAsync()).Should().Be(PlanStatus.Ended);
    }

    [Fact]
    public async Task Delete_says_to_withdraw_when_a_send_made_a_game_and_still_refuses()
    {
        HttpResponseMessage res = await _owner.Client.DeleteAsync($"api/plans/{_planId}?confirmName=Raven");
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.Content.ReadAsStringAsync()).Should().Contain("Withdraw", "the message must name the way out");
        (await _f.DbAsync(db => db.FactionPlans.AnyAsync(p => p.Id == _planId))).Should().BeTrue();
        JsonElement view = await (await _owner.Client.GetAsync(Url)).JsonAsync();
        view.GetProperty("canDelete").GetBoolean().Should().BeFalse();
        view.GetProperty("deleteBlockedReason").GetString().Should().Contain("game").And.Contain("Withdraw");
    }

    [Fact]
    public async Task A_side_that_never_made_a_game_still_has_nothing_to_withdraw()
    {
        // CONTROL: no job at all, so no game. The old answer stays.
        (Person owner2, Guid draft) = await _f.NewPlanAsync();
        string side = await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == draft).Select(p => p.ShortName ?? p.SideName).SingleAsync());
        HttpResponseMessage res = await owner2.Client.PostAsJsonAsync($"api/plans/{draft}/withdraw", new { confirmName = side });
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.ReasonAsync()).Should().Be("notInTracking");
    }
}
