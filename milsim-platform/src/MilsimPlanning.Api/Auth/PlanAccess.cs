using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Authorization;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Auth;

/// <summary>What one account may do on one faction plan (S03), lowest to highest.</summary>
public enum PlanRole
{
    None = 0,
    Player = 10,
    SquadLeader = 20,
    PlatoonLeader = 30,
    CoLeader = 40,
    Owner = 50,
}

/// <summary>
/// The one per-plan authorization policy (BUILD-PLAN 1.2: replaces ScopeGuard and the five copies of
/// AssertCommanderAccess). Every controller, service and MCP tool asks this, so the web UI and an AI
/// assistant get exactly the same answer.
///
/// Where the role comes from:
///   * <see cref="FactionStaff"/>: Owner or CoLeader of this plan.
///   * The roster: a row bound to the account gives Player, or the unit role on the row
///     (SquadLeader, PlatoonLeader). A roster row counts ONLY when the account has confirmed its email
///     with Planning (Q18), so registering someone else's pasted address in Tracking claims nothing.
///
/// No access at all is answered as "not found" (404), so plan ids cannot be probed.
/// </summary>
public interface IPlanAccess
{
    Task<PlanRole> RoleAsync(Guid planId, CancellationToken ct = default);

    /// <summary>
    /// Throws <see cref="PlanNotFoundException"/> when the caller has no role on the plan (or it does not
    /// exist), and <see cref="ForbiddenException"/> when their role is below <paramref name="minimum"/>.
    /// Returns the role otherwise.
    /// </summary>
    Task<PlanRole> RequireAsync(Guid planId, PlanRole minimum, CancellationToken ct = default);
}

public sealed class PlanAccess(AppDbContext db, ICurrentUser me) : IPlanAccess
{
    private readonly Dictionary<Guid, PlanRole> _cache = new();

    public static bool IsStaff(PlanRole role) => role >= PlanRole.CoLeader;

    public async Task<PlanRole> RoleAsync(Guid planId, CancellationToken ct = default)
    {
        if (_cache.TryGetValue(planId, out PlanRole cached)) return cached;
        Guid accountId = me.AccountId;

        StaffRole? staff = await db.FactionStaff
            .Where(s => s.FactionPlanId == planId && s.AccountId == accountId)
            .Select(s => (StaffRole?)s.Role)
            .FirstOrDefaultAsync(ct);

        PlanRole role;
        if (staff == StaffRole.Owner) role = PlanRole.Owner;
        else if (staff == StaffRole.CoLeader) role = PlanRole.CoLeader;
        else
        {
            Account? account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId, ct);
            UnitRole? unit = null;
            if (account is not null && account.IsEmailConfirmed)
            {
                /* ONLY A ROW THAT HOLDS A PLACE GRANTS ACCESS (#1003).
                 *
                 * A link join makes a roster row straight away, so without the status filter
                 * somebody waiting for approval could already read the briefing, the roster and
                 * the units, and the approval would decide nothing. The same is true of the
                 * waitlist, and of a place somebody turned down.
                 *
                 * Offered is deliberately NOT here. A held place is not a place yet: they have
                 * been asked, and they see the offer, not the plan. */
                unit = await db.EventPlayers
                    .Where(p => p.FactionPlanId == planId && p.AccountId == accountId && p.Email == account.Email
                                && p.Status == RosterStatus.OnTheSide)
                    .Select(p => (UnitRole?)p.UnitRole)
                    .FirstOrDefaultAsync(ct);
            }
            role = unit switch
            {
                UnitRole.PlatoonLeader => PlanRole.PlatoonLeader,
                UnitRole.SquadLeader => PlanRole.SquadLeader,
                UnitRole.Player => PlanRole.Player,
                _ => PlanRole.None,
            };
        }

        _cache[planId] = role;
        return role;
    }

    public async Task<PlanRole> RequireAsync(Guid planId, PlanRole minimum, CancellationToken ct = default)
    {
        PlanRole role = await RoleAsync(planId, ct);
        if (role == PlanRole.None) throw new PlanNotFoundException(planId);
        if (role < minimum)
            throw new ForbiddenException(minimum >= PlanRole.CoLeader
                ? "Only the faction leader and co-leaders can do this."
                : "You do not have access to this part of the plan.");
        return role;
    }
}
