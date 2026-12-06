using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>
/// Planning's own personal access tokens for AI assistants (#1015): create, use, revoke, scope.
///
/// Every test goes through HTTP, because a unit test of the handler passes even when nothing routes
/// to it. Every refusal has a positive control beside it: a session gets 200 where the token gets
/// 403, so "refused for everyone" cannot pass as "refused for tokens".
/// </summary>
public class AccessTokenTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private static async Task<(Guid Id, string Token)> CreateAsync(HttpClient web, string name = "Claude on my laptop", string scope = "write")
    {
        HttpResponseMessage res = await web.PostAsJsonAsync("api/account/tokens", new { name, scope });
        res.StatusCode.Should().Be(HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        JsonElement body = await res.JsonAsync();
        return (body.GetProperty("details").GetProperty("id").GetGuid(), body.GetProperty("token").GetString()!);
    }

    private static async Task<JsonElement> ToolAsync(HttpClient c, string tool)
    {
        (HttpStatusCode status, JsonElement body, _) = await McpTests.RpcAsync(c, "tools/call", new { name = tool, arguments = new { } });
        status.Should().Be(HttpStatusCode.OK);
        body.TryGetProperty("error", out _).Should().BeFalse(body.ToString());
        return JsonDocument.Parse(body.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!).RootElement.Clone();
    }

    [Fact]
    public async Task The_token_is_shown_once_and_only_its_hash_is_stored()
    {
        Person me = await _f.PersonAsync();
        (Guid id, string token) = await CreateAsync(me.Client);

        token.Should().StartWith("bpt_");
        token.Length.Should().BeGreaterThan(40, "32 random bytes, base64url, after the prefix");

        // The list never carries it again: only the four-character hint.
        string list = await me.Client.GetStringAsync("api/account/tokens");
        list.Should().NotContain(token[4..]);
        JsonElement row = JsonDocument.Parse(list).RootElement.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == id);
        row.GetProperty("hint").GetString().Should().Be(token[..8]);
        row.GetProperty("name").GetString().Should().Be("Claude on my laptop");

        PersonalAccessToken stored = await _f.DbAsync(db => db.PersonalAccessTokens.AsNoTracking().SingleAsync(t => t.Id == id));
        stored.TokenHash.Should().Be(TokenCredential.Hash(token));
        // No column holds the token, or the secret part of it.
        string secretPart = token[4..];
        string[] columns = [stored.Name, stored.Scope, stored.TokenHash, stored.Hint];
        columns.Where(c => c.Contains(secretPart)).Should().BeEmpty();
    }

    [Fact]
    public async Task The_token_acts_as_its_account_at_mcp_and_sees_what_the_screen_sees()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        (_, string token) = await CreateAsync(owner.Client, "Claude Desktop", "read");
        HttpClient bot = _f.ClientWith(token);

        JsonElement me = await ToolAsync(bot, "whoami");
        me.GetProperty("accountId").GetGuid().Should().Be(owner.Id);
        me.GetProperty("via").GetString().Should().Be("apiToken");
        me.GetProperty("token").GetProperty("name").GetString().Should().Be("Claude Desktop");
        me.GetProperty("token").GetProperty("scope").GetString().Should().Be("read");

        /* BUILD-PLAN 3.3: the tool and the screen give the same answer for the same account. The
         * screen's answer is My plans through the session; the tool's is list_my_plans through the
         * token. Compared whole, so a field one of them drops is a failure too. */
        JsonElement screen = await owner.Client.GetFromJsonAsync<JsonElement>("api/plans");
        JsonElement tool = await ToolAsync(bot, "list_my_plans");
        tool.GetProperty("lead").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).Should().Contain(planId);
        tool.ToString().Should().Be(screen.ToString());
    }

    [Fact]
    public async Task Revoke_takes_effect_on_the_very_next_call()
    {
        Person me = await _f.PersonAsync();
        (Guid id, string token) = await CreateAsync(me.Client);
        HttpClient bot = _f.ClientWith(token);

        (await McpTests.RpcAsync(bot, "tools/list")).Status.Should().Be(HttpStatusCode.OK);

        // The list says when it was last used, so a person can tell a live token from a dead one.
        JsonElement listed = (await me.Client.GetFromJsonAsync<JsonElement>("api/account/tokens"))
            .EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == id);
        listed.GetProperty("lastUsedAt").ValueKind.Should().Be(JsonValueKind.String);

        (await me.Client.DeleteAsync($"api/account/tokens/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // No clock advance and no cache wait: the next request is refused.
        (await McpTests.RpcAsync(bot, "tools/list")).Status.Should().Be(HttpStatusCode.Unauthorized);
        (await me.Client.GetFromJsonAsync<JsonElement>("api/account/tokens"))
            .EnumerateArray().Should().NotContain(r => r.GetProperty("id").GetGuid() == id);
    }

    [Fact]
    public async Task An_expired_token_is_refused()
    {
        Person me = await _f.PersonAsync();
        (_, string token) = await CreateAsync(me.Client);
        HttpClient bot = _f.ClientWith(token);
        (await McpTests.RpcAsync(bot, "tools/list")).Status.Should().Be(HttpStatusCode.OK);

        _f.Clock.Advance(PersonalAccessToken.Lifetime + TimeSpan.FromMinutes(1));
        (await McpTests.RpcAsync(bot, "tools/list")).Status.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_made_up_token_with_the_prefix_is_refused_without_asking_Tracking()
    {
        int before = _f.Tracking.Calls;
        HttpClient bot = _f.ClientWith("bpt_" + TokenCredential.New());
        (await McpTests.RpcAsync(bot, "tools/list")).Status.Should().Be(HttpStatusCode.Unauthorized);
        _f.Tracking.Calls.Should().Be(before, "Tracking did not issue it and has nothing to say about it");
    }

    /// <summary>
    /// The criterion: the token cannot reach session-only routes. It goes further and reaches no REST
    /// route at all (least privilege). Each refusal is paired with the session getting through, so
    /// the test cannot pass on a route that refuses everybody.
    /// </summary>
    [Fact]
    public async Task The_token_cannot_reach_the_REST_API_or_the_session_only_routes()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        (Guid id, string token) = await CreateAsync(owner.Client);
        HttpClient bot = _f.ClientWith(token);

        // Positive controls: the session reaches every one of these.
        (await owner.Client.GetAsync("api/account/tokens")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await owner.Client.GetAsync("api/plans")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await owner.Client.GetAsync($"api/plans/{planId}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Token management: interactive only.
        HttpResponseMessage list = await bot.GetAsync("api/account/tokens");
        list.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await list.ReasonAsync()).Should().Be("interactiveOnly");

        HttpResponseMessage make = await bot.PostAsJsonAsync("api/account/tokens", new { name = "spare", scope = "write" });
        make.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await make.ReasonAsync()).Should().Be("interactiveOnly");

        HttpResponseMessage revoke = await bot.DeleteAsync($"api/account/tokens/{id}");
        revoke.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await revoke.ReasonAsync()).Should().Be("interactiveOnly");

        // Account deletion (#1012 builds the route; the gate refuses tokens on it from today).
        HttpResponseMessage delete = await bot.DeleteAsync("api/account");
        delete.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await delete.ReasonAsync()).Should().Be("interactiveOnly");

        // Email confirmation.
        HttpResponseMessage confirm = await bot.PostAsync("api/account/email-confirmation", null);
        confirm.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await confirm.ReasonAsync()).Should().Be("interactiveOnly");

        // Every other REST route: the token is for the MCP server only.
        foreach (string path in new[] { "api/plans", $"api/plans/{planId}", "api/account", $"api/plans/{planId}/staff" })
        {
            HttpResponseMessage res = await bot.GetAsync(path);
            res.StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
            (await res.ReasonAsync()).Should().Be("mcpOnly", path);
        }

        // And the refused revoke really did nothing.
        (await McpTests.RpcAsync(bot, "tools/list")).Status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_Tracking_API_token_cannot_manage_Planning_tokens_either()
    {
        Person me = await _f.PersonAsync();
        HttpClient bft = _f.ClientWith(_f.Tracking.ApiToken(me.Id, me.Email));

        HttpResponseMessage list = await bft.GetAsync("api/account/tokens");
        list.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await list.ReasonAsync()).Should().Be("interactiveOnly");

        HttpResponseMessage make = await bft.PostAsJsonAsync("api/account/tokens", new { name = "spare", scope = "write" });
        make.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await make.ReasonAsync()).Should().Be("interactiveOnly");
        (await _f.DbAsync(db => db.PersonalAccessTokens.CountAsync(t => t.AccountId == me.Id))).Should().Be(0);
    }

    [Fact]
    public async Task Scope_is_a_required_choice_and_is_carried_by_the_token()
    {
        Person me = await _f.PersonAsync();

        HttpResponseMessage none = await me.Client.PostAsJsonAsync("api/account/tokens", new { name = "no scope" });
        none.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await none.ReasonAsync()).Should().Be("badScope");

        HttpResponseMessage admin = await me.Client.PostAsJsonAsync("api/account/tokens", new { name = "admin", scope = "admin" });
        (await admin.ReasonAsync()).Should().Be("badScope");

        HttpResponseMessage blank = await me.Client.PostAsJsonAsync("api/account/tokens", new { name = " ", scope = "read" });
        (await blank.ReasonAsync()).Should().Be("nameBlank");

        (_, string read) = await CreateAsync(me.Client, "reader", "read");
        (_, string write) = await CreateAsync(me.Client, "writer", "write");
        (await ToolAsync(_f.ClientWith(read), "whoami")).GetProperty("token").GetProperty("scope").GetString().Should().Be("read");
        (await ToolAsync(_f.ClientWith(write), "whoami")).GetProperty("token").GetProperty("scope").GetString().Should().Be("write");
    }

    [Fact]
    public async Task Somebody_else_cannot_see_or_revoke_my_token()
    {
        Person me = await _f.PersonAsync();
        Person other = await _f.PersonAsync();
        (Guid id, string token) = await CreateAsync(me.Client);

        (await other.Client.GetFromJsonAsync<JsonElement>("api/account/tokens")).GetArrayLength().Should().Be(0);
        HttpResponseMessage res = await other.Client.DeleteAsync($"api/account/tokens/{id}");
        res.StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await McpTests.RpcAsync(_f.ClientWith(token), "tools/list")).Status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_tool_call_with_the_token_is_audited_as_the_AI_assistant_and_names_it()
    {
        Person me = await _f.PersonAsync();
        (_, string token) = await CreateAsync(me.Client, "ChatGPT at work");
        await ToolAsync(_f.ClientWith(token), "list_my_plans");

        McpToolCall row = await _f.DbAsync(db => db.McpToolCalls.AsNoTracking().SingleAsync(r => r.AccountId == me.Id));
        row.Via.Should().Be("AI assistant (ChatGPT at work)");
        row.Ok.Should().BeTrue();
    }

    [Fact]
    public async Task An_account_holds_at_most_the_cap_of_active_tokens()
    {
        Person me = await _f.PersonAsync();
        for (int i = 0; i < PersonalAccessToken.MaxActivePerAccount; i++) await CreateAsync(me.Client, $"t{i}");
        HttpResponseMessage over = await me.Client.PostAsJsonAsync("api/account/tokens", new { name = "one more", scope = "read" });
        over.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await over.ReasonAsync()).Should().Be("tooManyTokens");
    }
}
