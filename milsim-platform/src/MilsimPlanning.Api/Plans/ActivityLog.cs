using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Plans;

/// <summary>
/// Writes the plan's activity log. Services call <see cref="Record"/> next to the change and save both in
/// one <c>SaveChangesAsync</c>, so a change and its log row land together. The caller's channel comes from
/// <see cref="ICurrentUser.Via"/>: <c>web</c>, or <c>AI assistant (token name)</c> for MCP and API tokens.
/// </summary>
public interface IActivityLog
{
    void Record(Guid planId, string action, string? detail = null);
}

public sealed class ActivityLog(AppDbContext db, ICurrentUser me, TimeProvider clock) : IActivityLog
{
    public void Record(Guid planId, string action, string? detail = null) =>
        db.PlanActivities.Add(new PlanActivity
        {
            FactionPlanId = planId,
            AccountId = me.AccountId,
            Action = action,
            Detail = detail is { Length: > 1000 } ? detail[..1000] : detail,
            Via = me.Via,
            At = clock.GetUtcNow(),
        });
}
