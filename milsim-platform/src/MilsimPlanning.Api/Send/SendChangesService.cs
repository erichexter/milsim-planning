using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Send;

/// <summary>Who holds the send lock, for G06's "Gwen is sending". <c>State</c> is the job's state word.</summary>
public sealed record SendLockView(string By, bool Mine, string State);

/// <summary>
/// G06's list (#1064). <c>HasBaseline</c> is false for a side that was never sent, or sent before Planning kept
/// a record of what it sent; the list is then empty and the page says "Send the side first".
/// <c>Count</c> is the number a leader can send: the greyed rows are in <c>Changes</c> and not in it.
/// <c>Lock</c> is set while a send of any kind is live, because one leader sends at a time.
/// </summary>
public sealed record SendChangesView(bool HasBaseline, DateTimeOffset? Since, string Side, int Count, IReadOnlyList<SendChange> Changes, SendLockView? Lock);

/// <summary>
/// What changed since the last send (#1064, board G06): the side as Planning would send it now, against the
/// side as it was when the last send finished. Staff only. It reads Planning's own data and never calls
/// Tracking, so it cannot fail because Tracking is down; the conflict check against Tracking's roster belongs
/// to the update send (#1065).
///
/// <para><b>THE LOCK IS THE SEND LOCK.</b> An update runs as a send job, and the job table allows one job for each
/// plan that is not Done. So a first send and an update cannot run together, and this view reads the same row
/// to say who holds it.</para>
/// </summary>
public sealed class SendChangesService(AppDbContext db, IPlanAccess access, ICurrentUser me, SendJobService sends, TrackingMeta meta)
{
    /// <summary>The list as a leader may use it now: the plain diff, then the rows Tracking's /meta turns on or off (#1066).</summary>
    public async Task<List<SendChange>> ListAsync(SentState then, SentState now, string side, CancellationToken ct) =>
        SendDiff.Gate(SendDiff.Compute(then, now, side), await meta.SupportsAsync(TrackingFeatures.UnitsRename, ct), await meta.SupportsAsync(TrackingFeatures.Briefing, ct), side,
            await meta.SupportsAsync(TrackingFeatures.MembersRole, ct));

    public async Task<SendChangesView> ChangesAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        string side = plan.ShortName ?? plan.SideName;
        SendUpdateService.RequireNotEnded(plan);

        SendJob? live = await db.SendJobs.AsNoTracking().FirstOrDefaultAsync(j => j.FactionPlanId == planId && j.State != SendJobState.Done, ct);
        SendLockView? gate = live is null ? null
            : new SendLockView(await sends.SenderNameAsync(planId, live.SenderAccountId, ct), live.SenderAccountId == me.AccountId, live.State.ToString().ToLowerInvariant());

        SendJob? last = await db.SendJobs.AsNoTracking().Where(j => j.FactionPlanId == planId && j.State == SendJobState.Done && j.SentSnapshotJson != null)
            .OrderByDescending(j => j.FinishedAt).FirstOrDefaultAsync(ct);
        SentState? then = SentState.FromJson(last?.SentSnapshotJson);
        if (last is null || then is null) return new SendChangesView(false, null, side, 0, [], gate);

        SentState now = await SentState.BuildAsync(db, plan, then.SenderEmail, ct);
        List<SendChange> changes = await ListAsync(then, now, side, ct);
        return new SendChangesView(true, last.FinishedAt, side, SendDiff.Count(changes), changes, gate);
    }

    /// <summary>
    /// Kept for the first send, one part at a time (#1295). <paramref name="before"/> is the plan as it stood
    /// when the part STARTED, so an edit made while the part ran, or after it, is not in the baseline and G06
    /// lists it. A part writes only its own fields; the fields of the parts that have not run yet stay as
    /// they were and are replaced when those parts run. The first call has no earlier record and starts from
    /// <paramref name="before"/>, which is also how a send that began before this code ran gets a baseline.
    /// A part with no fields here (first order, emails) leaves the record alone.
    /// </summary>
    public static SentState Settle(SentState? kept, SentState before, string part)
    {
        SentState k = kept ?? before;
        return part switch
        {
            // The co-leaders go with the game: a co-leader added after this part is not in Tracking yet.
            "game" => k with { StartsOn = before.StartsOn, StartsAt = before.StartsAt, Zone = before.Zone, Leaders = before.Leaders },
            "units" => k with { Units = before.Units, Players = before.Players },
            "map" => k with { Ao = before.Ao, Grid = before.Grid, Basemap = before.Basemap },
            "points" => k with { Points = before.Points, Zones = before.Zones },
            "briefing" => k with { Sections = before.Sections },
            _ => k,
        };
    }
}
