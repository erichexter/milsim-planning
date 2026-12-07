using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Mcp;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>
/// The preview-and-confirm step and the "via AI assistant" activity (#1016).
///
/// <para>The confirm rules are tested on the real service against the real database, acting as a
/// real account. The tools that use it (#1017 create_faction_plan, #1018 import_roster) test the
/// same rules again through /plan/mcp. The activity view and the audit are tested through HTTP.</para>
/// </summary>
public class McpConfirmTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private sealed record Args(Guid PlanId, string What);

    /// <summary>
    /// Runs <paramref name="work"/> with the service resolved for <paramref name="who"/>, as the auth
    /// handler would have made them: their account id, their email, through an AI assistant's token.
    /// </summary>
    private async Task AsAsync(Person who, Func<McpConfirm, Task> work)
    {
        using IServiceScope scope = _f.Services.CreateScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider,
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, who.Id.ToString()),
                new Claim(PlanningClaims.Email, who.Email),
                new Claim(PlanningClaims.Via, PlanningClaims.ViaApiToken),
                new Claim(PlanningClaims.TokenName, "Claude"),
                new Claim(PlanningClaims.TokenScope, "write"),
            ], "test")),
        };
        try { await work(scope.ServiceProvider.GetRequiredService<McpConfirm>()); }
        finally { accessor.HttpContext = null; }
    }

    private async Task<string> IssueAsync(Person who, Guid planId, string tool = "import_roster", string what = "commit")
    {
        string token = null!;
        await AsAsync(who, async c => token = (await c.IssueAsync(tool, planId, new Args(planId, what), default)).ConfirmToken);
        return token;
    }

    private async Task<string?> RedeemAsync(Person who, string token, Guid planId, string tool = "import_roster", string what = "commit")
    {
        string? reason = null;
        await AsAsync(who, async c =>
        {
            try { await c.RedeemAsync(token, tool, planId, new Args(planId, what), default); }
            catch (ApiProblemException ex) { reason = ex.Reason; }
        });
        return reason;   // null means it went through
    }

    [Fact]
    public async Task A_confirm_token_works_once_and_a_replay_is_refused()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        string token = await IssueAsync(owner, planId);

        (await RedeemAsync(owner, token, planId)).Should().BeNull("the first confirm is the one the person said yes to");
        (await RedeemAsync(owner, token, planId)).Should().Be("confirmUsed");
    }

    [Fact]
    public async Task Two_racing_confirms_with_one_token_cannot_both_win()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        string token = await IssueAsync(owner, planId);

        string?[] results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => RedeemAsync(owner, token, planId)));
        results.Count(r => r is null).Should().Be(1);
        results.Where(r => r is not null).Should().OnlyContain(r => r == "confirmUsed");
    }

    [Fact]
    public async Task A_confirm_token_expires_after_ten_minutes()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        string late = await IssueAsync(owner, planId, what: "late");
        string inTime = await IssueAsync(owner, planId, what: "in time");

        // The positive control: nine minutes in, it still works.
        _f.Clock.Advance(TimeSpan.FromMinutes(9));
        (await RedeemAsync(owner, inTime, planId, what: "in time")).Should().BeNull();

        _f.Clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        (await RedeemAsync(owner, late, planId, what: "late")).Should().Be("confirmExpired");
    }

    [Fact]
    public async Task A_confirm_token_is_refused_when_the_plan_changed_since_the_preview()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();

        // Control: nothing changed, so it goes through.
        string unchanged = await IssueAsync(owner, planId, what: "unchanged");
        (await RedeemAsync(owner, unchanged, planId, what: "unchanged")).Should().BeNull();

        // A co-leader edits the event facts after the preview.
        string facts = await IssueAsync(owner, planId, what: "facts");
        (await owner.Client.PutAsJsonAsync($"api/plans/{planId}", new { eventName = "OP: KESTREL RIDGE II", sideName = "Task Force Raven" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await RedeemAsync(owner, facts, planId, what: "facts")).Should().Be("planChanged");

        // Somebody lands on the roster after the preview (an import writes no facts).
        string roster = await IssueAsync(owner, planId, what: "roster");
        await _f.AddRosterRowAsync(planId, "late.joiner@example.com", "Late Joiner");
        (await RedeemAsync(owner, roster, planId, what: "roster")).Should().Be("planChanged");
    }

    [Fact]
    public async Task A_confirm_token_is_bound_to_its_account_tool_plan_and_arguments()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        (Person other, Guid otherPlan) = await _f.NewPlanAsync();
        string token = await IssueAsync(owner, planId);

        (await RedeemAsync(other, token, planId)).Should().Be("confirmInvalid", "another account's token is not theirs to spend");
        (await RedeemAsync(owner, token, planId, tool: "create_faction_plan")).Should().Be("confirmMismatch");
        (await RedeemAsync(owner, token, otherPlan)).Should().Be("confirmMismatch");
        (await RedeemAsync(owner, token, planId, what: "something else")).Should().Be("confirmMismatch");
        (await RedeemAsync(owner, "cfm_made-up", planId)).Should().Be("confirmInvalid");

        // None of the refusals spent it: the real request still goes through.
        (await RedeemAsync(owner, token, planId)).Should().BeNull();
    }

    [Fact]
    public async Task Only_the_hash_of_a_confirm_token_is_stored()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        string token = await IssueAsync(owner, planId);
        token.Should().StartWith("cfm_");

        McpConfirmation row = await _f.DbAsync(db => Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .SingleAsync(db.McpConfirmations, c => c.AccountId == owner.Id));
        row.TokenHash.Should().Be(MilsimPlanning.Api.Infrastructure.TokenCredential.Hash(token));
        row.TokenHash.Should().NotContain(token[4..]);
        (row.ExpiresAt - row.CreatedAt).Should().Be(McpConfirmation.Lifetime);
    }

    /// <summary>
    /// Read-only tools answer at once, with no confirm token in their schema. The list is read from the
    /// server, so a read-only tool added later is checked the day it is added; the count guards
    /// against a list that came back empty.
    /// </summary>
    [Fact]
    public async Task Read_only_tools_need_no_confirm()
    {
        Person me = await _f.PersonAsync();
        HttpClient bot = _f.ClientWith(_f.Tracking.ApiToken(me.Id, me.Email, scope: "read"));
        // A read tool about one plan (get_send_readiness) needs a plan id. It is called on a plan this person leads.
        Guid planId = (await (await me.Client.PostAsJsonAsync("api/plans", new { eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven" }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        (_, JsonElement list, _) = await McpTests.RpcAsync(bot, "tools/list");
        JsonElement[] readOnly = list.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Where(t => t.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean()).ToArray();
        readOnly.Length.Should().BeGreaterThanOrEqualTo(2);

        foreach (JsonElement tool in readOnly)
        {
            string name = tool.GetProperty("name").GetString()!;
            tool.GetProperty("inputSchema").ToString().Should().NotContain("confirmToken", name);
            bool needsPlan = tool.GetProperty("inputSchema").TryGetProperty("required", out JsonElement req)
                             && req.EnumerateArray().Any(r => r.GetString() == "planId");
            object arguments = needsPlan ? new { planId } : new { };
            (HttpStatusCode status, JsonElement body, _) = await McpTests.RpcAsync(bot, "tools/call", new { name, arguments });
            status.Should().Be(HttpStatusCode.OK);
            bool isError = body.GetProperty("result").TryGetProperty("isError", out JsonElement e) && e.ValueKind == JsonValueKind.True;
            isError.Should().BeFalse(name);
        }
    }

    /// <summary>
    /// Staff see the plan's activity, and an AI assistant's change says "via AI assistant" with the
    /// token's name. The change here goes through the REST API with a Tracking write token, which is
    /// the same channel the write tools use.
    /// </summary>
    [Fact]
    public async Task Staff_see_changes_and_assistant_calls_tagged_via_AI_assistant()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        HttpClient bot = _f.ClientWith(_f.Tracking.ApiToken(owner.Id, owner.Email, name: "Claude on my laptop"));

        (await bot.PutAsJsonAsync($"api/plans/{planId}", new { eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven", cap = 200 }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        // A tool call about the plan: the audit reads planId from the arguments.
        (await McpTests.RpcAsync(bot, "tools/call", new { name = "no_such_tool", arguments = new { planId } }))
            .Status.Should().Be(HttpStatusCode.OK);

        JsonElement[] items = (await owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{planId}/activity"))!.EnumerateArray().ToArray();
        items.Should().Contain(e => e.GetProperty("kind").GetString() == "change"
                                    && e.GetProperty("action").GetString() == "plan.updated"
                                    && e.GetProperty("via").GetString() == "AI assistant (Claude on my laptop)");
        items.Should().Contain(e => e.GetProperty("kind").GetString() == "assistantCall"
                                    && e.GetProperty("action").GetString() == "no_such_tool"
                                    && e.GetProperty("via").GetString() == "AI assistant (Claude on my laptop)"
                                    && !e.GetProperty("ok").GetBoolean());
        // The web's own change is there too, and says so.
        items.Should().Contain(e => e.GetProperty("action").GetString() == "plan.created" && e.GetProperty("via").GetString() == "web");
    }

    [Fact]
    public async Task Only_staff_see_the_activity()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        Person coLeader = await _f.NewCoLeaderAsync(planId);
        (Person player, _) = await _f.NewPlayerAsync(planId);
        Person stranger = await _f.PersonAsync();

        (await owner.Client.GetAsync($"api/plans/{planId}/activity")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await coLeader.Client.GetAsync($"api/plans/{planId}/activity")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await player.Client.GetAsync($"api/plans/{planId}/activity")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await stranger.Client.GetAsync($"api/plans/{planId}/activity")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_tool_call_about_a_plan_records_the_plan_on_its_audit_row()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        (await McpTests.RpcAsync(owner.Client, "tools/call", new { name = "list_my_plans", arguments = new { } })).Status.Should().Be(HttpStatusCode.OK);
        (await McpTests.RpcAsync(owner.Client, "tools/call", new { name = "no_such_tool", arguments = new { planId } })).Status.Should().Be(HttpStatusCode.OK);

        List<McpToolCall> rows = await _f.DbAsync(db => Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .ToListAsync(db.McpToolCalls.Where(r => r.AccountId == owner.Id).OrderBy(r => r.At)));
        rows.Should().HaveCount(2);
        rows.Single(r => r.Tool == "list_my_plans").FactionPlanId.Should().BeNull("it is not about one plan");
        rows.Single(r => r.Tool == "no_such_tool").FactionPlanId.Should().Be(planId);
    }
}
