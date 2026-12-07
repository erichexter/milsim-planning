using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Mcp;

/// <summary>
/// The audit hook (#984): one row per MCP tool call, tagged with how the caller arrived.
///
/// IT IS A FILTER, NOT A LINE IN EACH TOOL. A hook every tool has to remember to call is a hook that
/// the fourth tool forgets, and the forgetting is silent — nothing fails, a row simply never appears.
/// M1 adds the write tools, so the number of places that would have to remember is about to grow.
/// This runs in the call-tool pipeline, so a tool cannot opt out of being recorded and a new one is
/// covered the day it is added.
///
/// A REFUSED CALL IS RECORDED TOO, and it is the row that matters most: it is the evidence that an
/// assistant tried something the person it acts for is not allowed to do. The tool's exception is
/// re-thrown afterwards so the client still gets its error — auditing must not swallow the failure.
///
/// The row is saved on its OWN DbContext scope. A tool that throws leaves the request's context with
/// tracked changes that will never be saved, and in the refusal case those changes are exactly what
/// must not be written; borrowing that context would either lose the audit row or commit a partial
/// change along with it.
/// </summary>
public static class McpAudit
{
    /// <summary>
    /// Wraps every tools/call. Records who, which tool, through what, and whether it succeeded.
    /// The filter is middleware-shaped: it takes the next handler and returns the handler to use.
    /// </summary>
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Wrap(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (context, ct) =>
        {
            IServiceProvider? services = context.Services;
            string tool = context.Params?.Name ?? "(unnamed)";
            bool ok = false;
            try
            {
                CallToolResult result = await next(context, ct);
                // A tool can report failure in-band rather than by throwing, and that is still not
                // a success: IsError is what the client is told, so it is what gets recorded.
                ok = result.IsError != true;
                return result;
            }
            finally
            {
                if (services is not null) await WriteAsync(services, tool, ok, PlanOf(context.Params, services));
            }
        };

    /// <summary>Where a tool that MAKES a plan says which one it made, for its audit row.</summary>
    public const string PlanItem = "mcp.planId";

    /// <summary>
    /// The plan a call was about (#1016), so the row shows in that plan's activity for its staff.
    ///
    /// <para>FROM THE ARGUMENTS, not from each tool: every plan-scoped tool takes <c>planId</c>, so the
    /// filter can read it without any tool remembering to report it. That includes a REFUSED call
    /// on somebody else's plan, which is the row that plan's staff most need to see. A tool that
    /// makes a plan has no <c>planId</c> yet and names the new one through <see cref="PlanItem"/>.</para>
    /// </summary>
    private static Guid? PlanOf(CallToolRequestParams? call, IServiceProvider services)
    {
        if (services.GetService<IHttpContextAccessor>()?.HttpContext?.Items[PlanItem] is Guid made) return made;
        if (call?.Arguments is { } args && args.TryGetValue("planId", out var value)
            && value.ValueKind == System.Text.Json.JsonValueKind.String
            && Guid.TryParse(value.GetString(), out Guid id))
            return id;
        return null;
    }

    private static async Task WriteAsync(IServiceProvider services, string tool, bool ok, Guid? planId)
    {
        try
        {
            ICurrentUser me = services.GetRequiredService<ICurrentUser>();
            TimeProvider clock = services.GetRequiredService<TimeProvider>();

            // A scope of its own: see the note above about the request's DbContext.
            using IServiceScope scope = services.GetRequiredService<IServiceScopeFactory>().CreateScope();
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            db.McpToolCalls.Add(new McpToolCall
            {
                AccountId = me.AccountId,
                FactionPlanId = planId,
                Tool = tool.Length > 100 ? tool[..100] : tool,
                Via = me.Via,
                Ok = ok,
                At = clock.GetUtcNow(),
            });
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            /* FAIL OPEN, BUT SAY SO (Wolf, review of #1113).
             *
             * Auditing must not turn a working call into a failed one: the call has already happened
             * by the time we get here, and a tool that stops working because the audit table is
             * unavailable is worse than a missing row.
             *
             * But swallowing it silently means the audit can be broken for weeks and the first sign
             * is somebody asking why there are no rows. A log line is the difference between a gap
             * that is noticed and one that is discovered. */
            try
            {
                services.GetService<ILoggerFactory>()?.CreateLogger(typeof(McpAudit).FullName!)
                    .LogError(ex, "MCP audit row for tool {Tool} could not be written; the call itself was unaffected", tool);
            }
            catch
            {
                // Logging the failure to log is where this stops.
            }
        }
    }
}
