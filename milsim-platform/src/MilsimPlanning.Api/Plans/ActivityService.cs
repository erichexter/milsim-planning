using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;

namespace MilsimPlanning.Api.Plans;

/// <summary>
/// One line of a plan's activity (#1016). <paramref name="Kind"/> is <c>change</c> for something that
/// changed the plan, or <c>assistantCall</c> for an AI assistant's tool call about it, which may have
/// changed nothing or been refused (<paramref name="Ok"/> false).
/// </summary>
public sealed record ActivityEntry(
    DateTimeOffset At,
    string Kind,
    string Action,
    string? Detail,
    /// <summary><c>web</c>, or <c>AI assistant (token name)</c>.</summary>
    string Via,
    string Actor,
    bool Ok);

/// <summary>
/// The plan's activity for its staff (#1016): every change, and every AI assistant call about the
/// plan, newest first. E01 draws this as "Recent activity" (#1009 builds that screen).
///
/// <para><b>BOTH LOGS, ONE LIST.</b> The activity log says what changed; the MCP call log says what an
/// assistant tried, including the refused calls that changed nothing (see McpToolCall for why they
/// are separate tables). A leader asking "what has the assistant done to my plan" needs both, so
/// they are merged here rather than in every screen that shows them.</para>
/// </summary>
public sealed class ActivityService(AppDbContext db, IPlanAccess access)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;

    public async Task<IReadOnlyList<ActivityEntry>> RecentAsync(Guid planId, int? limit, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        int take = Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);

        List<ActivityEntry> changes = await db.PlanActivities.AsNoTracking()
            .Where(a => a.FactionPlanId == planId)
            .OrderByDescending(a => a.At).Take(take)
            .Select(a => new ActivityEntry(
                a.At, "change", a.Action, a.Detail, a.Via,
                db.Accounts.Where(x => x.Id == a.AccountId).Select(x => x.DisplayName ?? x.Email).FirstOrDefault() ?? "a leader",
                true))
            .ToListAsync(ct);

        List<ActivityEntry> calls = await db.McpToolCalls.AsNoTracking()
            .Where(c => c.FactionPlanId == planId)
            .OrderByDescending(c => c.At).Take(take)
            .Select(c => new ActivityEntry(
                c.At, "assistantCall", c.Tool, null, c.Via,
                db.Accounts.Where(x => x.Id == c.AccountId).Select(x => x.DisplayName ?? x.Email).FirstOrDefault() ?? "an account",
                c.Ok))
            .ToListAsync(ct);

        return changes.Concat(calls).OrderByDescending(e => e.At).Take(take).ToList();
    }
}
