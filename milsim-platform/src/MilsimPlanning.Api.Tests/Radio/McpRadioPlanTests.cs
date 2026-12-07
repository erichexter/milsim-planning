using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Plans;

namespace MilsimPlanning.Api.Tests.Radio;

/// <summary>
/// The MCP tool <c>set_radio_plan</c> (#1033) through /plan/mcp with an assistant's token: legal
/// channels only, all or nothing, conflicts returned, and the same answer the Radio page gives.
/// </summary>
public class McpRadioPlanTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private HttpClient _bot = null!;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
        _bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "write"));
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private Task<(JsonElement Answer, bool IsError)> ToolAsync(object args, HttpClient? c = null) =>
        McpCreatePlanTests.CallAsync(c ?? _bot, "set_radio_plan", args);

    private Task<int> NetCountAsync() => _f.DbAsync(db => db.RadioNets.CountAsync(n => n.FactionPlanId == _planId));

    [Fact]
    public async Task The_tool_is_registered_with_an_input_schema_and_a_description()
    {
        (_, JsonElement list, _) = await McpTests.RpcAsync(_bot, "tools/list");
        JsonElement tool = list.GetProperty("result").GetProperty("tools").EnumerateArray().Single(t => t.GetProperty("name").GetString() == "set_radio_plan");
        tool.GetProperty("description").GetString().Should().Contain("REPLACES").And.Contain("FRS 3 and GMRS 3");
        JsonElement schema = tool.GetProperty("inputSchema");
        schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).Should().Contain(["planId", "region", "marshalChannel", "nets"]);
        schema.GetProperty("required").EnumerateArray().Select(r => r.GetString()).Should().BeEquivalentTo("planId");
    }

    [Fact]
    public async Task Sets_the_plan_returns_the_conflicts_and_matches_the_page()
    {
        (_, Guid squad) = await _f.AddUnitsAsync(_planId);
        (JsonElement answer, bool isError) = await ToolAsync(new
        {
            planId = _planId,
            region = "US",
            marshalChannel = "MURS1",
            nets = new object[]
            {
                new { name = "Command", primaryChannel = "GMRS20" },
                new { name = "Anvil", primaryChannel = "FRS3" },
                new { name = "Spear", primaryChannel = "GMRS3", alternateChannel = "FRS6" },
                new { name = "Viper", squadId = squad, primaryChannel = "FRS8" },
            },
        });
        isError.Should().BeFalse(answer.ToString());
        answer.GetProperty("conflicts").EnumerateArray().Single().GetProperty("nets").EnumerateArray()
            .Select(n => n.GetString()).Should().BeEquivalentTo("Anvil", "Spear");
        answer.GetProperty("marshal").GetProperty("id").GetString().Should().Be("MURS1");

        // The tool and the screen give the same answer for the same account (BUILD-PLAN 3.3).
        JsonElement page = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/radio");
        answer.GetProperty("nets").ToString().Should().Be(page.GetProperty("nets").ToString());
        answer.GetProperty("conflicts").ToString().Should().Be(page.GetProperty("conflicts").ToString());

        // Audited as the assistant, on this plan, and in the change log.
        (await _f.DbAsync(db => db.McpToolCalls.AnyAsync(c => c.Tool == "set_radio_plan" && c.FactionPlanId == _planId && c.Via == "AI assistant (Claude)" && c.Ok)))
            .Should().BeTrue();
        page.GetProperty("log").EnumerateArray().Select(l => l.GetProperty("text").GetString()).Should().Contain(t => t!.StartsWith("Set 4 nets"));
        (await _f.DbAsync(db => db.PlanActivities.AnyAsync(a => a.FactionPlanId == _planId && a.Action == "radio.planReplaced" && a.Via == "AI assistant (Claude)")))
            .Should().BeTrue();
    }

    /// <summary>An illegal channel anywhere in the list refuses the whole call and leaves the plan as it was.</summary>
    [Fact]
    public async Task Rejects_illegal_channels_and_changes_nothing()
    {
        (await ToolAsync(new { planId = _planId, nets = new[] { new { name = "Hammer", primaryChannel = "FRS1" } } })).IsError.Should().BeFalse();
        (await NetCountAsync()).Should().Be(1);

        foreach (object nets in new object[]
                 {
                     new[] { new { name = "Anvil", primaryChannel = "FRS3" }, new { name = "Bad", primaryChannel = "PMR1" } },
                     new[] { new { name = "Raw", primaryChannel = "462.5625" } },
                     new[] { new { name = "Ch16", primaryChannel = "CH16" } },
                 })
        {
            (JsonElement answer, bool isError) = await ToolAsync(new { planId = _planId, nets });
            isError.Should().BeTrue();
            answer.GetProperty("reason").GetString().Should().Be("channelNotInRegion");
        }

        (JsonElement marshal, _) = await ToolAsync(new { planId = _planId, marshalChannel = "PMR1" });
        marshal.GetProperty("reason").GetString().Should().Be("channelNotInRegion");

        // Still exactly the one net from before: nothing half-replaced.
        var saved = await _f.DbAsync(db => db.RadioNets.Where(n => n.FactionPlanId == _planId).ToListAsync());
        saved.Should().ContainSingle().Which.Name.Should().Be("Hammer");
    }

    [Fact]
    public async Task A_read_token_a_player_and_a_stranger_are_refused()
    {
        HttpClient reader = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, scope: "read"));
        (await ToolAsync(new { planId = _planId, nets = Array.Empty<object>() }, reader)).Answer.GetProperty("reason").GetString().Should().Be("readOnlyToken");

        (Person player, _) = await _f.NewPlayerAsync(_planId);
        HttpClient playerBot = _f.ClientWith(_f.Tracking.ApiToken(player.Id, player.Email, scope: "write"));
        (await ToolAsync(new { planId = _planId, nets = Array.Empty<object>() }, playerBot)).Answer.GetProperty("reason").GetString().Should().Be("forbidden");

        Person stranger = await _f.PersonAsync();
        HttpClient strangerBot = _f.ClientWith(_f.Tracking.ApiToken(stranger.Id, stranger.Email, scope: "write"));
        (await ToolAsync(new { planId = _planId, nets = Array.Empty<object>() }, strangerBot)).Answer.GetProperty("reason").GetString().Should().Be("notFound");

        // Control: the owner's write token works with the same call.
        (await ToolAsync(new { planId = _planId, nets = Array.Empty<object>() })).IsError.Should().BeFalse();
    }
}
