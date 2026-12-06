using System.ComponentModel;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Mcp;

/// <summary>
/// The BLUFOR Planning MCP server (Streamable HTTP, stateless, at <c>/plan/mcp</c>): what a faction
/// leader's AI assistant may do with their plans (Hex 2026-12-05: "there should be an mcp server so a
/// leader could use an ai agent to do the setup").
///
/// ## Same rules as the web UI, by construction
///
/// Authentication is the same BLUFOR account auth as the rest of the API (<see cref="TrackingAuthHandler"/>):
/// a Tracking personal API token (<c>bft_…</c>, from Tracking's Settings → API tokens or its OAuth
/// connector flow) or a session token. Every tool calls the same service the REST controllers call
/// (<see cref="FactionPlanService"/>), and those services ask <see cref="IPlanAccess"/>, so a tool can never
/// see or do more than the person could in the browser. Tool calls are rate limited per account
/// (<see cref="Infrastructure.RateLimits.Mcp"/>).
///
/// M0 ships the skeleton and two read-only tools. The M1 setup tools (BUILD-PLAN section 8) add the
/// write rules: a "read" token is refused on every write; anything that emails players, sends to
/// Tracking, withdraws, or changes who has access returns a preview and a confirm token first; and
/// interactive-only actions (confirming an email, granting staff rights) are never available here.
/// Every change lands in the plan's activity log as "via AI assistant (token name)".
/// </summary>
[McpServerToolType]
public sealed class PlanningMcpTools(IHttpContextAccessor accessor)
{
    private HttpContext Http => accessor.HttpContext
        ?? throw new InvalidOperationException("MCP tools run inside an HTTP request.");

    private T Service<T>() where T : notnull => Http.RequestServices.GetRequiredService<T>();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    [McpServerTool(Name = "whoami", Title = "Who am I", ReadOnly = true, Idempotent = true)]
    [Description("Says which BLUFOR account this assistant acts for: account id, email, name, whether the email " +
                 "is confirmed in BLUFOR Planning, and which API token is in use. Call it first to check you " +
                 "are connected as the right person.")]
    public async Task<CallToolResult> WhoAmI(CancellationToken ct)
    {
        var me = Service<ICurrentUser>();
        var db = Service<AppDbContext>();
        var account = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == me.AccountId, ct);
        return Ok(new
        {
            accountId = account.Id,
            email = account.Email,
            name = account.DisplayName,
            emailConfirmed = account.IsEmailConfirmed,
            via = me.IsApiToken ? "apiToken" : "session",
            token = me.IsApiToken ? new { name = me.TokenName, scope = me.TokenScope } : null,
        });
    }

    [McpServerTool(Name = "list_my_plans", Title = "List my faction plans", ReadOnly = true, Idempotent = true)]
    [Description("Lists the faction plans this account can open, in three groups: lead (you own the plan), " +
                 "helpPlan (you are a co-leader) and playIn (you are on the roster with a confirmed email). " +
                 "Each plan has an id, the event name and dates, the side name and your role. Use the id with " +
                 "the other tools.")]
    public async Task<CallToolResult> ListMyPlans(CancellationToken ct)
    {
        MyPlans mine = await Service<FactionPlanService>().ListMineAsync(ct);
        return Ok(mine);
    }

    private static CallToolResult Ok(object value) => new()
    {
        Content = [new TextContentBlock { Text = JsonSerializer.Serialize(value, Json) }],
    };

    /// <summary>
    /// A refusal as the tool's answer: <c>{ error, reason, status }</c>, the same reason the REST API
    /// gives for the same request. IsError is set, so the audit row records the call as refused.
    /// </summary>
    private static CallToolResult Refused(Infrastructure.Middleware.RefusalAnswer r) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = JsonSerializer.Serialize(new { error = r.Error, reason = r.Reason, status = r.Status }, Json) }],
    };

    /// <summary>
    /// Runs a tool body. The services throw their refusals (no access, bad input, a spent confirm
    /// token), and this turns each into the answer the REST API would give. Anything else is a fault
    /// and is left to throw.
    /// </summary>
    private static async Task<CallToolResult> Run(Func<Task<object>> body)
    {
        try
        {
            return Ok(await body());
        }
        catch (Exception ex) when (Infrastructure.Middleware.Refusal(ex) is { } r)
        {
            return Refused(r);
        }
    }

    /// <summary>
    /// Every write tool calls this first. A <c>read</c> token is refused (BUILD-PLAN 3.3). The REST
    /// API refuses it by HTTP method, but every MCP call is a POST, so the tool has to ask.
    /// </summary>
    private void RequireWrite()
    {
        var me = Service<ICurrentUser>();
        if (me.IsApiToken && me.TokenScope != "write")
            throw new ApiProblemException(403, "readOnlyToken", "This API token can only read. Use a token with write access.");
    }

    public const string Instructions =
        "BLUFOR Planning: plan one side (a faction) of an airsoft or milsim event. A faction plan holds the " +
        "event facts, the side, its roster, units, briefing, map and radio nets. You act as the signed-in " +
        "faction leader and can see only what they can see. Start with whoami, then list_my_plans.";

    public static void AddPlanningMcp(IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddMcpServer(o =>
            {
                o.ServerInfo = new Implementation { Name = "blufor-planning", Title = "BLUFOR Planning", Version = "0.1.0" };
                o.ServerInstructions = Instructions;
            })
            // Stateless: each POST is self-contained, so a restart or the tunnel cannot strand a session,
            // and each tool call runs inside its own HTTP request (its user, its DbContext).
            .WithHttpTransport(o => o.Stateless = true)
            .WithTools<PlanningMcpTools>()
            /* #984. One row per tool call, as a FILTER rather than a line inside each tool: a hook
             * every tool must remember to call is one the fourth tool forgets, silently. M1 adds the
             * write tools, so the number of places that would have to remember is about to grow. */
            .WithRequestFilters(f => f.AddCallToolFilter(McpAudit.Wrap));
    }
}
