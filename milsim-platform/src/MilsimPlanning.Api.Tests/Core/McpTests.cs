using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>
/// The Planning MCP server at /plan/mcp: same BLUFOR account auth, same services and the same per-plan
/// checks as the web UI. A token never sees a plan its account has no part in.
/// </summary>
public class McpTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    internal static async Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Raw)> RpcAsync(
        HttpClient c, string method, object? @params = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "mcp")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method, @params }), Encoding.UTF8, "application/json"),
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        req.Headers.Add("MCP-Protocol-Version", "2025-06-18");
        HttpResponseMessage res = await c.SendAsync(req);
        string text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode || text.Length == 0) return (res.StatusCode, default, res);
        if (res.Content.Headers.ContentType?.MediaType == "text/event-stream")
            text = string.Join("", text.Split('\n').Where(l => l.StartsWith("data:")).Select(l => l[5..].Trim()));
        return (res.StatusCode, JsonDocument.Parse(text).RootElement.Clone(), res);
    }

    private static async Task<JsonElement> CallAsync(HttpClient c, string tool)
    {
        (HttpStatusCode status, JsonElement body, _) = await RpcAsync(c, "tools/call", new { name = tool, arguments = new { } });
        status.Should().Be(HttpStatusCode.OK);
        body.TryGetProperty("error", out _).Should().BeFalse(body.ToString());
        string text = body.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static IEnumerable<Guid> Ids(JsonElement mine, string group) =>
        mine.GetProperty(group).EnumerateArray().Select(p => p.GetProperty("id").GetGuid());

    private async Task<Guid> CreatePlanAsync(HttpClient c)
    {
        HttpResponseMessage res = await c.PostAsJsonAsync("api/plans", new { eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven" });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task No_token_is_401_and_points_to_the_protected_resource_metadata()
    {
        (HttpStatusCode status, _, HttpResponseMessage raw) = await RpcAsync(_f.ClientWith(null), "tools/list");
        status.Should().Be(HttpStatusCode.Unauthorized);
        raw.Headers.WwwAuthenticate.ToString().Should().Contain("/plan/.well-known/oauth-protected-resource");

        JsonElement meta = await _f.ClientWith(null).GetFromJsonAsync<JsonElement>(".well-known/oauth-protected-resource");
        meta.GetProperty("resource").GetString().Should().EndWith("/plan/mcp");
        meta.GetProperty("authorization_servers")[0].GetString().Should().EndWith("/airsoft-api");
    }

    [Fact]
    public async Task A_revoked_token_is_refused()
    {
        Guid id = Guid.NewGuid();
        string token = _f.Tracking.ApiToken(id, "revoked@example.com");
        _f.Tracking.Revoke(token);
        (await RpcAsync(_f.ClientWith(token), "tools/list")).Status.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_server_lists_its_tools_and_marks_which_only_read()
    {
        string token = _f.Tracking.ApiToken(Guid.NewGuid(), "tools@example.com");
        (HttpStatusCode status, JsonElement body, _) = await RpcAsync(_f.ClientWith(token), "tools/list");
        status.Should().Be(HttpStatusCode.OK);
        JsonElement tools = body.GetProperty("result").GetProperty("tools");
        Dictionary<string, bool> readOnly = tools.EnumerateArray().ToDictionary(
            t => t.GetProperty("name").GetString()!,
            t => t.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        readOnly.Should().BeEquivalentTo(new Dictionary<string, bool>
        {
            ["whoami"] = true,
            ["list_my_plans"] = true,
            ["create_faction_plan"] = false,
            ["import_roster"] = false,
            ["set_radio_plan"] = false,
            ["draft_announcement"] = false,
            ["set_map"] = false,
            ["validate_map"] = false,
            ["get_send_readiness"] = true,
            ["send_to_tracking"] = false,
            ["withdraw"] = false,
            ["tracking_runners"] = false,
            ["get_units"] = true,
            ["move_player"] = false,
            ["set_units"] = false,
            ["get_briefing"] = true,
            ["write_briefing_section"] = false,
        });
    }

    [Fact]
    public async Task Whoami_names_the_account_and_the_token()
    {
        (Guid id, string email, _, _) = await _f.NewUserAsync();
        string token = _f.Tracking.ApiToken(id, email, name: "ChatGPT", scope: "read");
        JsonElement me = await CallAsync(_f.ClientWith(token), "whoami");
        me.GetProperty("accountId").GetGuid().Should().Be(id);
        me.GetProperty("email").GetString().Should().Be(email);
        me.GetProperty("via").GetString().Should().Be("apiToken");
        me.GetProperty("token").GetProperty("name").GetString().Should().Be("ChatGPT");
        me.GetProperty("token").GetProperty("scope").GetString().Should().Be("read");
    }

    [Fact]
    public async Task A_token_without_staff_rights_on_a_plan_cannot_see_it()
    {
        (Guid baron, string baronEmail, HttpClient baronWeb, _) = await _f.NewUserAsync();
        Guid planId = await CreatePlanAsync(baronWeb);

        JsonElement baronsView = await CallAsync(_f.ClientWith(_f.Tracking.ApiToken(baron, baronEmail)), "list_my_plans");
        Ids(baronsView, "lead").Should().Contain(planId);

        (Guid stranger, string strangerEmail, _, _) = await _f.NewUserAsync();
        JsonElement strangersView = await CallAsync(_f.ClientWith(_f.Tracking.ApiToken(stranger, strangerEmail)), "list_my_plans");
        Ids(strangersView, "lead").Concat(Ids(strangersView, "helpPlan")).Concat(Ids(strangersView, "playIn")).Should().NotContain(planId);
    }

    [Fact]
    public async Task A_rostered_but_unconfirmed_account_cannot_see_the_plan_through_MCP()
    {
        (_, _, HttpClient baronWeb, _) = await _f.NewUserAsync();
        Guid planId = await CreatePlanAsync(baronWeb);
        (Guid player, string email, _, _) = await _f.NewUserAsync();
        await _f.DbAsync(async db =>
        {
            db.EventPlayers.Add(new EventPlayer { FactionPlanId = planId, Email = email, Name = "Squatter", AccountId = player });
            await db.SaveChangesAsync();
            return 0;
        });

        JsonElement view = await CallAsync(_f.ClientWith(_f.Tracking.ApiToken(player, email)), "list_my_plans");
        Ids(view, "playIn").Should().NotContain(planId);
    }

    [Fact]
    public async Task A_co_leaders_token_sees_the_plan_under_help_plan()
    {
        (_, _, HttpClient baronWeb, _) = await _f.NewUserAsync();
        Guid planId = await CreatePlanAsync(baronWeb);
        (Guid atlas, string email, _, _) = await _f.NewUserAsync();
        await _f.DbAsync(async db =>
        {
            db.FactionStaff.Add(new FactionStaff { FactionPlanId = planId, AccountId = atlas, Role = StaffRole.CoLeader, AddedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            return 0;
        });
        JsonElement view = await CallAsync(_f.ClientWith(_f.Tracking.ApiToken(atlas, email)), "list_my_plans");
        Ids(view, "helpPlan").Should().Contain(planId);
    }

    [Fact]
    public async Task MCP_calls_are_rate_limited_per_account()
    {
        await using var f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["RateLimit:McpPerMinute"] = "3" });
        (Guid id, string email, _, _) = await f.NewUserAsync();
        HttpClient bot = f.ClientWith(f.Tracking.ApiToken(id, email));
        for (int i = 0; i < 3; i++) (await RpcAsync(bot, "tools/list")).Status.Should().Be(HttpStatusCode.OK);
        (await RpcAsync(bot, "tools/list")).Status.Should().Be(HttpStatusCode.TooManyRequests);
    }
}
