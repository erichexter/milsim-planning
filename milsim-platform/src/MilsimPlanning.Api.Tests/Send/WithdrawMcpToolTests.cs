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
/// The <c>withdraw</c> MCP tool (#1068). Ending a game cannot be undone, so the questions are: does the
/// first call change nothing, is every wrong token refused with the game still live, and does the right one
/// end the game once? A read token, a player and a stranger must get nowhere.
/// </summary>
public class WithdrawMcpToolTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private const string Tool = "withdraw";
    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId, _gameId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true" });
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        (_owner, _planId) = await _f.NewPlanAsync();
        _game.OwnerEmail = _owner.Email.ToLowerInvariant();
        await SendFixture.ReadyAsync(_f, _owner, _planId);
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.Status).SingleAsync()) != PlanStatus.InTracking)
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("the send did not finish");
            await Task.Delay(100);
        }
        _gameId = _game.GameIds().Single();
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    private HttpClient Bot(string scope = "write", Person? who = null) =>
        _f.ClientWith(_f.Tracking.ApiToken((who ?? _owner).Id, (who ?? _owner).Email, name: "Claude", scope: scope));

    private Task<(JsonElement Answer, bool IsError)> Call(HttpClient bot, object args) => McpCreatePlanTests.CallAsync(bot, Tool, args);
    private bool Ended => _game.StateOf(_gameId) == "Ended";

    [Fact]
    public async Task The_first_call_only_previews_and_the_game_stays_live()
    {
        (JsonElement a, bool err) = await Call(Bot(), new { planId = _planId, emailPlayers = true });
        err.Should().BeFalse(a.ToString());
        a.GetProperty("status").GetString().Should().Be("needsConfirm");
        a.GetProperty("withdrawn").GetBoolean().Should().BeFalse();
        a.GetProperty("confirmToken").GetString().Should().StartWith("cfm_");
        a.GetProperty("willEmail").GetInt32().Should().BeGreaterThan(0);
        a.GetProperty("message").GetString().Should().Contain("cannot be undone");
        Ended.Should().BeFalse();
        (await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.Status).SingleAsync())).Should().Be(PlanStatus.InTracking);
    }

    [Fact]
    public async Task A_wrong_token_or_changed_arguments_end_nothing_and_the_right_one_ends_the_game_once()
    {
        HttpClient bot = Bot();
        string good = (await Call(bot, new { planId = _planId })).Answer.GetProperty("confirmToken").GetString()!;

        foreach (string bad in new[] { "cfm_notatoken", "x" })
        {
            (JsonElement refused, bool err) = await Call(bot, new { planId = _planId, confirmToken = bad });
            err.Should().BeTrue();
            refused.GetProperty("reason").GetString().Should().Be("confirmInvalid");
        }
        // The right token, but not the arguments it was made for.
        (JsonElement mismatch, bool mErr) = await Call(bot, new { planId = _planId, emailPlayers = true, confirmToken = good });
        mErr.Should().BeTrue();
        mismatch.GetProperty("reason").GetString().Should().Be("confirmMismatch");
        Ended.Should().BeFalse("no refused call may end the game");

        // CONTROL: the same token with the same arguments does it.
        (JsonElement done, bool failed) = await Call(bot, new { planId = _planId, confirmToken = good });
        failed.Should().BeFalse(done.ToString());
        done.GetProperty("status").GetString().Should().Be("withdrawn");
        Ended.Should().BeTrue();
        (await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.Status).SingleAsync())).Should().Be(PlanStatus.Ended);

        // The token is spent.
        (JsonElement again, bool reused) = await Call(bot, new { planId = _planId, confirmToken = good });
        reused.Should().BeTrue();
    }

    [Fact]
    public async Task A_read_token_a_player_and_a_stranger_get_nowhere()
    {
        (JsonElement readOnly, bool e1) = await Call(Bot("read"), new { planId = _planId });
        e1.Should().BeTrue();
        (Person player, _) = await _f.NewPlayerAsync(_planId, "Sam Player", "VIPER");
        Person stranger = await _f.PersonAsync();
        foreach (Person who in new[] { player, stranger })
        {
            (JsonElement refused, bool err) = await Call(Bot("write", who), new { planId = _planId });
            err.Should().BeTrue(refused.ToString());
            refused.ToString().Should().NotContain("confirmToken");
        }
        Ended.Should().BeFalse();
        // CONTROL: the owner's write token gets a preview.
        (await Call(Bot(), new { planId = _planId })).IsError.Should().BeFalse();
    }
}
