using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Send;

/// <summary>
/// One row of G05. <c>State</c> is <c>noAccount</c>, <c>notCheckedIn</c> or <c>checkedIn</c>. <c>PlayerId</c> is the
/// Planning player the row matches (by email), or null for a person who only exists in Tracking (a walk-up).
/// A row with no <c>PlayerId</c> has no "Resend our email".
/// </summary>
public sealed record GameDayRow(Guid? PlayerId, string Name, string? Detail, string Callsign, string? Unit, string State, DateTimeOffset? GateScannedAt = null);

/// <summary>
/// G05, "Game day" (#1069). <c>GameDay</c> is false before the plan's game day: then there are no rows and no
/// counts, only the line "Gate opens ...". <c>Read</c> is <c>unavailable</c> when Tracking could not be read.
/// </summary>
public sealed record GameDayView(
    bool Sent, bool GameDay, string SideName, DateOnly? Day, TimeOnly? GateOpensAt, string? TimeZone, string? GameName,
    string? GameState, string Read, string? ReadProblem,
    int? CheckedIn, int? NotCheckedIn, int? WalkUps, int? Total, IReadOnlyList<GameDayRow> Rows,
    string Runners = TrackingRunnersPolicy.PerSquad, TrackingCoverageView? Coverage = null,
    bool GateScan = false, int? ThroughGate = null, Guid? TrackingEventId = null);

/// <summary>
/// What a leader sees on game day: who checked in to BLUFOR Tracking and who did not (#1069, board G05).
///
/// <para><b>FROM GAME DAY ONLY.</b> Tracking binds an account at check-in, so before game day "signed in" is
/// near zero and reads as "nobody came" (review 2 M6). Before the plan's game day this service reads nothing
/// from Tracking and returns no row and no count. The check is on the server, so the page cannot show a number
/// it was never given.</para>
///
/// <para><b>COUNTS ARE TRACKING'S.</b> Every number is a count of the members Tracking reports on the live read
/// (<c>GET events/{id}</c>, as the sender), so the page and Tracking agree. The names come from Planning, matched
/// by email. Tracking may hide an email; such a row shows only its callsign. Planning adds no number of its own.</para>
///
/// <para><b>GATE (T4).</b> When Tracking's <c>/meta</c> lists <c>members.gateScan</c>, each row carries the time a marshal
/// marked the player at the gate, and the view carries a count. Otherwise both are null or false, as before.
/// The mark is apart from "checked in": a player with no phone can be through the gate and have no account.</para>
///
/// <para><b>WHO.</b> The faction leader and co-leaders, like G03. The rows hold names and email-matched data,
/// and a unit leader or player has no use for them.</para>
/// </summary>
public sealed class GameDayService(
    AppDbContext db, IPlanAccess access, SenderTokenService tokens, ITrackingApi tracking, TimeProvider clock, ILogger<GameDayService> log)
{
    public async Task<GameDayView> ReadAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        string side = plan.ShortName ?? plan.SideName;

        // The send that made the game, as G03 reads it. An update job has no walk-up code, and its sender may be another leader
        // than the game's owner, so the last job of any kind gave 0 walk-ups after one update (#1294).
        SendJob? job = await db.SendJobs.AsNoTracking().Where(j => j.FactionPlanId == planId && j.State == SendJobState.Done && j.Kind == SendJobKinds.Send)
            .OrderByDescending(j => j.FinishedAt).FirstOrDefaultAsync(ct);
        GameDayView view = await ReadViewAsync(plan, side, job, ct);
        // "Open in Tracking" opens this game, not the Games list (#1372). Known once the side is sent, read or not.
        return view with { TrackingEventId = job?.TrackingEventId };
    }

    private async Task<GameDayView> ReadViewAsync(FactionPlan plan, string side, SendJob? job, CancellationToken ct)
    {
        Guid planId = plan.Id;
        if (job is null || job.TrackingEventId is null)
            return new GameDayView(false, false, side, plan.StartsOn, plan.GateOpensAtTime, plan.TimeZone, null, null, "ok", null, null, null, null, null, []);

        // Before game day: no read of Tracking at all, so no number can leak from this class.
        if (!TrackingStatusService.IsGameDay(clock, plan, null) && plan.StartsOn is not null)
            return new GameDayView(true, false, side, plan.StartsOn, plan.GateOpensAtTime, plan.TimeZone, null, null, "ok", null, null, null, null, null, []);

        TrackingToken? opened = await tokens.OpenAsync(planId, job.SenderAccountId, ct);
        if (opened is not { } token)
            return Unavailable(plan, side, "Planning has no Tracking access for the sender any more. The check-in is not shown.");
        try
        {
            TrackingEventDetail game = await tracking.GetEventAsync(token, job.TrackingEventId.Value, ct);
            // The date may come from the game itself when the plan has none.
            if (plan.StartsOn is null && !TrackingStatusService.IsGameDay(clock, plan, game.StartsAt))
                return new GameDayView(true, false, side, null, plan.GateOpensAtTime, plan.TimeZone, game.Name, game.State, "ok", null, null, null, null, null, []);

            List<TrackingMember> live = game.Members.Where(m => m.Kind == "Player" && !m.Revoked).ToList();
            Dictionary<string, EventPlayer> byEmail = (await db.EventPlayers.AsNoTracking()
                    .Where(p => p.FactionPlanId == planId && p.Status == RosterStatus.OnTheSide && p.Email != null).ToListAsync(ct))
                .GroupBy(p => p.Email!.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());

            // The same unit as G03 (#1207). When the side says one per squad or leaders only, the question is "which squads
            // have a tracker in the game", so the server sends squads and no per-player rows or counts: a page cannot
            // draw "40 not checked in" for people who were never meant to run Tracking.
            if (plan.TrackingRunners != TrackingRunners.EveryPlayer)
            {
                var onSide = await db.EventPlayers.AsNoTracking().Where(p => p.FactionPlanId == planId && p.Status == RosterStatus.OnTheSide).ToListAsync(ct);
                // "In the game" is Tracking's roster, exactly as G03 reads it, so the two pages never give different numbers.
                HashSet<string> inGame = live.Where(m => m.Email is { Length: > 0 }).Select(m => m.Email!.ToLowerInvariant()).ToHashSet();
                TrackingCoverageView cover = await TrackingRunnersPolicy.CoverageForPlanAsync(db, plan, onSide, inGame, ct);
                int walk = job.JoinCodeId is { } wc ? (await tracking.ListJoinCodesAsync(token, job.TrackingEventId.Value, ct)).FirstOrDefault(c => c.Id == wc)?.Uses ?? 0 : 0;
                return new GameDayView(true, true, side, plan.StartsOn, plan.GateOpensAtTime, plan.TimeZone, game.Name, game.State, "ok", null,
                    null, null, walk, null, [], TrackingRunnersPolicy.Word(plan.TrackingRunners), cover);
            }

            // Path B (T4): a marshal marks a player at the gate, with no phone. Only a Tracking that lists the feature has the
            // field, so an older one gives no gate data and the view stays as it was. A /meta that did not answer reads as "no".
            bool gateScan = (await tracking.ReadMetaAsync(ct))?.Features.Contains(TrackingFeatures.MembersGateScan, StringComparer.OrdinalIgnoreCase) == true;
            var rows = new List<GameDayRow>();
            foreach (TrackingMember m in live.OrderBy(m => m.Callsign, StringComparer.OrdinalIgnoreCase))
            {
                EventPlayer? p = m.Email is { Length: > 0 } e && byEmail.TryGetValue(e.ToLowerInvariant(), out EventPlayer? found) ? found : null;
                // Checked in wins: a person in the gate's list is in, whatever else Tracking says about the account.
                string state = m.CheckedIn ? "checkedIn" : m.SignedUp ? "notCheckedIn" : "noAccount";
                rows.Add(new GameDayRow(p?.Id, p?.Name ?? m.Callsign, p?.TeamAffiliation, m.Callsign, m.Unit, state, gateScan ? m.GateScannedAt : null));
            }
            int checkedIn = rows.Count(r => r.State == "checkedIn");
            int walkUps = 0;
            if (job.JoinCodeId is { } codeId)
                walkUps = (await tracking.ListJoinCodesAsync(token, job.TrackingEventId.Value, ct)).FirstOrDefault(c => c.Id == codeId)?.Uses ?? 0;
            return new GameDayView(true, true, side, plan.StartsOn, plan.GateOpensAtTime, plan.TimeZone, game.Name, game.State, "ok", null,
                checkedIn, rows.Count - checkedIn, walkUps, rows.Count, rows, TrackingRunnersPolicy.Every, null,
                gateScan, gateScan ? rows.Count(r => r.GateScannedAt is not null) : null);
        }
        catch (Exception ex) when (ex is TrackingApiException or TrackingUnavailableException && !ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "G05: could not read the game in Tracking for plan {PlanId}", planId);
            return Unavailable(plan, side, ex is TrackingApiException refused ? refused.Message : "BLUFOR Tracking did not answer. Try again in a moment.");
        }
    }

    private static GameDayView Unavailable(FactionPlan plan, string side, string problem) =>
        new(true, true, side, plan.StartsOn, plan.GateOpensAtTime, plan.TimeZone, null, null, "unavailable", problem, null, null, null, null, []);
}
