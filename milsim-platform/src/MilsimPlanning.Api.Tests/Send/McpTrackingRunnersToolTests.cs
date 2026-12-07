using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Plans;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// The <c>tracking_runners</c> MCP tool (#1219). Reading needs a read token. Setting is two calls: the first
/// changes nothing, a wrong token or changed argument changes nothing, and only a leader with a write token
/// gets through. Each refusal is counted against a control that succeeds, so "refused for everyone" cannot pass.
/// </summary>
public class McpTrackingRunnersToolTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private const string Tool = "tracking_runners";
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private HttpClient Bot(string scope = "write", Person? who = null) =>
        _f.ClientWith(_f.Tracking.ApiToken((who ?? _owner).Id, (who ?? _owner).Email, name: "Claude", scope: scope));

    private Task<(JsonElement Answer, bool IsError)> Call(HttpClient bot, object args) => McpCreatePlanTests.CallAsync(bot, Tool, args);
    private Task<TrackingRunners> Stored() => _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.TrackingRunners).SingleAsync());

    [Fact]
    public async Task A_read_token_reads_the_setting_and_changes_nothing()
    {
        (JsonElement a, bool err) = await Call(Bot("read"), new { planId = _planId });
        err.Should().BeFalse(a.ToString());
        a.GetProperty("setting").GetString().Should().Be("onePerSquad");
        a.GetProperty("marked").GetArrayLength().Should().Be(0);
        (await Stored()).Should().Be(TrackingRunners.OnePerSquad);
    }

    [Fact]
    public async Task The_first_call_previews_and_only_the_right_token_with_the_same_setting_sets_it()
    {
        HttpClient bot = Bot();
        (JsonElement preview, bool e0) = await Call(bot, new { planId = _planId, setting = "leadersOnly" });
        e0.Should().BeFalse(preview.ToString());
        preview.GetProperty("status").GetString().Should().Be("needsConfirm");
        preview.GetProperty("changed").GetBoolean().Should().BeFalse();
        string good = preview.GetProperty("confirmToken").GetString()!;
        (await Stored()).Should().Be(TrackingRunners.OnePerSquad, "a preview must not change the setting");

        (JsonElement bad, bool e1) = await Call(bot, new { planId = _planId, setting = "leadersOnly", confirmToken = "cfm_notatoken" });
        e1.Should().BeTrue();
        bad.GetProperty("reason").GetString().Should().Be("confirmInvalid");
        (JsonElement other, bool e2) = await Call(bot, new { planId = _planId, setting = "everyPlayer", confirmToken = good });
        e2.Should().BeTrue();
        other.GetProperty("reason").GetString().Should().Be("confirmMismatch");
        (await Stored()).Should().Be(TrackingRunners.OnePerSquad, "no refused call may change the setting");

        // CONTROL: the same token with the same setting does it, once.
        (JsonElement done, bool failed) = await Call(bot, new { planId = _planId, setting = "leadersOnly", confirmToken = good });
        failed.Should().BeFalse(done.ToString());
        done.GetProperty("status").GetString().Should().Be("set");
        (await Stored()).Should().Be(TrackingRunners.LeadersOnly);
        (await Call(bot, new { planId = _planId, setting = "leadersOnly", confirmToken = good })).IsError.Should().BeTrue("a spent token is refused");
    }

    [Fact]
    public async Task A_bad_value_a_read_token_a_player_and_a_stranger_change_nothing()
    {
        (JsonElement badValue, bool e0) = await Call(Bot(), new { planId = _planId, setting = "everyoneAndTheirDog" });
        e0.Should().BeTrue();
        badValue.GetProperty("reason").GetString().Should().Be("badRunners");

        (JsonElement ro, bool e1) = await Call(Bot("read"), new { planId = _planId, setting = "everyPlayer" });
        e1.Should().BeTrue(ro.ToString());
        ro.ToString().Should().NotContain("cfm_");

        (Person player, _) = await _f.NewPlayerAsync(_planId, "Sam Player", "VIPER");
        Person stranger = await _f.PersonAsync();
        foreach (Person who in new[] { player, stranger })
        {
            foreach (object args in new object[] { new { planId = _planId }, new { planId = _planId, setting = "everyPlayer" } })
            {
                (JsonElement refused, bool err) = await Call(Bot("write", who), args);
                err.Should().BeTrue(refused.ToString());
                refused.ToString().Should().NotContain("cfm_").And.NotContain("onePerSquad");
            }
        }
        (await Stored()).Should().Be(TrackingRunners.OnePerSquad);

        // CONTROL: the owner's write token gets a preview.
        (await Call(Bot(), new { planId = _planId, setting = "everyPlayer" })).IsError.Should().BeFalse();
    }
}
