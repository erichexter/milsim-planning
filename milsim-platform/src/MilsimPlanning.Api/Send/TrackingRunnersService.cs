using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Send;

/// <summary>
/// The setting and the people a leader marked. <c>Marked</c> are the trackers who are not already leaders.
/// <c>Coverage</c> is the squads and who a leader can mark in each, for "mark a tracker" on G01 before the send
/// (M1c review M8). It lists only people with a confirmed email, because we send nobody else the app mail.
/// </summary>
public sealed record TrackingRunnersView(string Setting, IReadOnlyList<TrackerMark> Marked, TrackingCoverageView? Coverage = null);

public sealed record TrackerMark(Guid PlayerId, string Name, string? Callsign, string? Squad);

/// <summary>
/// "Who runs BLUFOR Tracking on this side?" (#1207). Co-leaders and the owner read and change it; a player
/// cannot, and gets 404 like any other plan page. Changing it changes nothing already sent: the next email
/// and the next G03 read follow it.
/// </summary>
public sealed class TrackingRunnersService(AppDbContext db, IPlanAccess access, IActivityLog activity)
{
    public async Task<TrackingRunnersView> GetAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        return await ViewAsync(planId, ct);
    }

    public async Task<TrackingRunnersView> SetAsync(Guid planId, string? setting, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        if (!TrackingRunnersPolicy.TryParse(setting, out TrackingRunners value))
            throw new ApiProblemException(400, "badRunners", "Choose one of: everyPlayer, onePerSquad, leadersOnly.");
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == planId, ct);
        if (plan.TrackingRunners != value)
        {
            plan.TrackingRunners = value;
            activity.Record(planId, "send.trackingRunners", value switch
            {
                TrackingRunners.EveryPlayer => "every player", TrackingRunners.LeadersOnly => "leaders only", _ => "at least one per squad",
            });
            await db.SaveChangesAsync(ct);
        }
        return await ViewAsync(planId, ct);
    }

    /// <summary>Marks or clears one person as a tracker. A person who is not on this plan is a 404 for the caller's own plan only.</summary>
    public async Task<TrackingRunnersView> MarkAsync(Guid planId, Guid playerId, bool isTracker, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        EventPlayer player = await db.EventPlayers.FirstOrDefaultAsync(p => p.Id == playerId && p.FactionPlanId == planId, ct)
            ?? throw new ApiProblemException(404, "noSuchPlayer", "That player is not on this side.");
        if (player.IsTracker != isTracker)
        {
            player.IsTracker = isTracker;
            activity.Record(planId, "send.trackerMarked", $"{(isTracker ? "marked" : "cleared")} {player.Callsign ?? player.Name} as a tracker");
            await db.SaveChangesAsync(ct);
        }
        return await ViewAsync(planId, ct);
    }

    private async Task<TrackingRunnersView> ViewAsync(Guid planId, CancellationToken ct)
    {
        TrackingRunners setting = await db.FactionPlans.AsNoTracking().Where(p => p.Id == planId).Select(p => p.TrackingRunners).FirstAsync(ct);
        var marked = await db.EventPlayers.AsNoTracking().Where(p => p.FactionPlanId == planId && p.IsTracker)
            .OrderBy(p => p.Callsign).ThenBy(p => p.Name)
            .Select(p => new TrackerMark(p.Id, p.Name, p.Callsign, p.SquadId == null ? null : db.Squads.Where(s => s.Id == p.SquadId).Select(s => s.Name).FirstOrDefault()))
            .ToListAsync(ct);

        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        List<EventPlayer> onSide = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.Status == RosterStatus.OnTheSide && p.Email != null && p.AccountId != null).ToListAsync(ct);
        List<Guid> ids = [.. onSide.Select(p => p.AccountId!.Value).Distinct()];
        HashSet<Guid> confirmed = (await db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id)).ToListAsync(ct))
            .Where(a => a.IsEmailConfirmed).Select(a => a.Id).ToHashSet();
        TrackingCoverageView? coverage = plan.TrackingRunners == TrackingRunners.EveryPlayer ? null
            : await TrackingRunnersPolicy.CoverageForPlanAsync(db, plan, onSide.Where(p => confirmed.Contains(p.AccountId!.Value)), null, ct);
        return new TrackingRunnersView(TrackingRunnersPolicy.Word(setting), marked, coverage);
    }
}
