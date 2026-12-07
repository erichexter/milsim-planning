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

    public const string CreateTool = "create_faction_plan";

    /// <summary>
    /// C01 and C02 in one call (#1017). The same <see cref="PlanCreation"/> the wizard's create calls,
    /// so the same checks, the same owner row and the same activity entry.
    ///
    /// <para><b>A PLAN ALONE NEEDS NO CONFIRM; CO-LEADERS DO.</b> Making a draft plan emails nobody and
    /// gives nobody else access. An invitation does both once it is accepted, so a call with
    /// <c>coLeaderEmails</c> previews first and makes nothing until it comes back with the confirm
    /// token (#1016). The preview says how many invitations will go out, so nobody confirms a plan
    /// and silently invites ten people (the caution on #1017).</para>
    ///
    /// <para><b>THE CHECKS RUN BEFORE THE PREVIEW.</b> A preview of a plan the create would refuse
    /// wastes the person's yes, so the wizard's checks run first and refuse with the wizard's own
    /// reasons.</para>
    /// </summary>
    [McpServerTool(Name = CreateTool, Title = "Create a faction plan", ReadOnly = false, Destructive = false, Idempotent = false)]
    [Description("Creates a faction plan (one side at one event) that this account owns, from the event facts and the " +
                 "side settings. Only eventName and sideName are required. With coLeaderEmails the first call makes " +
                 "NOTHING: it returns a preview and a confirmToken. Show the preview to the person; if they agree, call " +
                 "again with exactly the same arguments plus confirmToken, within 10 minutes. Without coLeaderEmails the " +
                 "plan is made at once. Needs a token with write access.")]
    public Task<CallToolResult> CreateFactionPlan(
        [Description("The event's name, for example \"OP: KESTREL RIDGE\". At most 200 characters.")] string eventName,
        [Description("Your side's full name, for example \"Task Force Raven\". At most 120 characters.")] string sideName,
        [Description("First day of the event, YYYY-MM-DD.")] DateOnly? startsOn = null,
        [Description("Last day of the event, YYYY-MM-DD. Not before startsOn.")] DateOnly? endsOn = null,
        [Description("IANA time zone of the field, for example \"America/Chicago\".")] string? timeZone = null,
        [Description("The field or venue name.")] string? fieldName = null,
        [Description("The event's web page, https://…")] string? eventSiteUrl = null,
        [Description("A short description of the event.")] string? description = null,
        [Description("Short name used in headings, for example \"Raven\". At most 32 characters.")] string? shortName = null,
        [Description("Side color as #RRGGBB, for example \"#2EC4B6\".")] string? sideColor = null,
        [Description("What the opposing side is called. Defaults to \"OPFOR\".")] string? opforName = null,
        [Description("Most players your side takes, 1 to 5000.")] int? cap = null,
        [Description("Game start time on startsOn, HH:mm.")] TimeOnly? startsAtTime = null,
        [Description("Game end time on endsOn, HH:mm.")] TimeOnly? endsAtTime = null,
        [Description("When the gate opens on startsOn, HH:mm.")] TimeOnly? gateOpensAtTime = null,
        [Description("OPFOR color as #RRGGBB, for example \"#E0A040\".")] string? opforColor = null,
        [Description("About how many players OPFOR has. For the briefing only.")] int? opforSize = null,
        [Description("The OPFOR leader's email, kept as a note. Nothing is sent to it.")] string? opforLeaderEmail = null,
        [Description("Addresses to invite as co-leaders, at most 10. Needs the confirm step.")] string[]? coLeaderEmails = null,
        [Description("The confirmToken from the preview, to go ahead with co-leader invitations.")] string? confirmToken = null,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            RequireWrite();
            IReadOnlyList<string> invites = PlanCreation.InviteList(coLeaderEmails);
            var facts = new PlanFacts(eventName, startsOn, endsOn, timeZone, fieldName, eventSiteUrl, description,
                sideName, shortName, sideColor, opforName, cap, startsAtTime, endsAtTime, gateOpensAtTime,
                opforColor, opforSize, opforLeaderEmail, invites);
            FactionPlanService.Validate(facts);

            if (invites.Count > 0)
            {
                var confirm = Service<McpConfirm>();
                if (string.IsNullOrWhiteSpace(confirmToken))
                {
                    ConfirmTicket ticket = await confirm.IssueAsync(CreateTool, null, facts, ct);
                    int asked = (coLeaderEmails ?? []).Select(e => (e ?? "").Trim().ToLowerInvariant()).Where(e => e.Length > 0).Distinct().Count();
                    return new
                    {
                        status = "needsConfirm",
                        confirmToken = ticket.ConfirmToken,
                        expiresAt = ticket.ExpiresAt,
                        preview = new
                        {
                            plan = facts with { CoLeaderEmails = null },
                            coLeaderInvitations = invites,
                            invitationCount = invites.Count,
                            leftOutOverTheLimit = asked - invites.Count,
                        },
                        message = $"Nothing is made yet. Confirming creates this plan and sends {invites.Count} co-leader " +
                                  $"invitation{(invites.Count == 1 ? "" : "s")}. An accepted invitation gives that person the " +
                                  "same rights as the leader, except delete and transfer. Show this to the person, then call " +
                                  "create_faction_plan again with the same arguments and this confirmToken.",
                    };
                }
                await confirm.RedeemAsync(confirmToken, CreateTool, null, facts, ct);
            }

            PlanCreated made = await Service<PlanCreation>().CreateAsync(facts, ct);
            Http.Items[McpAudit.PlanItem] = made.Plan.Id;
            return new { status = "created", plan = made.Plan, coLeadersInvited = made.CoLeadersInvited };
        });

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
        "faction leader and can see only what they can see. Start with whoami, then list_my_plans. A tool that " +
        "emails people or changes who has access answers first with a preview and a confirmToken and changes " +
        "nothing: show the preview to the person, and call again with the confirmToken only if they agree.";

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
