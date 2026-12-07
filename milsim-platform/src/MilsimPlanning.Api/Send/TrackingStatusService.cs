using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Send;

/// <summary>What Tracking says about the walk-up code. The code itself is never here: Tracking lists only a hint.</summary>
public sealed record WalkUpCodeView(string? Hint, int MaxUses, int Uses, DateTimeOffset ExpiresAt, bool Usable);

/// <summary>"Checked in" counts. Present only from game day on (review 2 M6).</summary>
public sealed record CheckedInView(int CheckedIn, int Total);

/// <summary>One player the send reached, for "Resend our email to one player". <c>Email</c> is <c>sent</c>, <c>failed</c> or <c>notSent</c>.</summary>
public sealed record TrackingPlayerView(Guid PlayerId, string Name, string? Callsign, string Email, DateTimeOffset? EmailedAt);

public sealed record PendingChangeView(string Kind, int Count);

/// <summary>
/// G03, "Raven in Tracking" (#1056).
/// <para><c>Read</c> says whether the live read of Tracking worked: <c>ok</c>, or <c>unavailable</c> with
/// <c>ReadProblem</c> in words. When it did not, the numbers Tracking gives (<c>InTracking</c>, the code's
/// uses, the game's state) are null and the numbers Planning keeps (<c>Emailed</c>, <c>NotConfirmed</c>) still show.</para>
/// </summary>
public sealed record TrackingStatusView(
    bool Sent, string? State, string? StateWord, string SideName, DateTimeOffset? SentAt, string? GameName, DateTimeOffset? StartsAt,
    string? TimeZone, string? GameState, string Read, string? ReadProblem,
    int? InTracking, int Emailed, int NotConfirmed, CheckedInView? GameDay,
    WalkUpCodeView? WalkUp, IReadOnlyList<PendingChangeView> Pending, IReadOnlyList<TrackingPlayerView> Players,
    string Runners = TrackingRunnersPolicy.PerSquad, TrackingCoverageView? Coverage = null);

/// <summary>
/// What a leader sees after the send (#1056, board G03).
///
/// <para><b>ONLY WHAT TRACKING REALLY HAS.</b> Tracking binds a player's account at check-in or at a code
/// join, not before, so "signed in" before game day is near zero and means nothing (review 2 M6). This view
/// shows the roster Tracking holds, the mails Planning sent and how many emails are unconfirmed. "Checked in"
/// appears only from game day (G05 shows it in full). The field is absent, not zero, before that: a zero would
/// read as "nobody came".</para>
///
/// <para><b>THE READ RUNS AS THE SENDER.</b> Tracking lets only the game's owner read its roster, and Planning
/// holds the sender's sealed token for that (#1049). A co-leader who opens this page causes a read-only call
/// with the owner's token; nothing is written. If the token is gone, the page still shows Planning's own numbers.</para>
/// </summary>
public sealed class TrackingStatusService(
    AppDbContext db, IPlanAccess access, SenderTokenService tokens, ITrackingApi tracking, TimeProvider clock, ILogger<TrackingStatusService> log)
{
    /// <summary>Which plan actions mean "this changed after the send and Tracking does not know yet", and the word for each.</summary>
    private static readonly (string Kind, Func<string, bool> Matches)[] Kinds =
    [
        ("schedule", a => a is "plan.datesMoved" or "plan.updated"),
        ("roster", a => a.StartsWith("roster.", StringComparison.Ordinal) || a.StartsWith("player", StringComparison.Ordinal) || a == "changeRequest.approved"),
        ("units", a => a.StartsWith("platoon.", StringComparison.Ordinal) || a.StartsWith("squad.", StringComparison.Ordinal) || a == "units.set"),
        ("map", a => a is "map.boundarySet" or "map.boundaryCleared" or "map.basemapSet" or "map.basemapCleared" or "map.gridSet"
            || a.StartsWith("map.point", StringComparison.Ordinal) || a.StartsWith("map.zone", StringComparison.Ordinal)),
        ("briefing", a => a is "briefing.sectionPublished" or "briefing.sectionDeleted"),
    ];

    public async Task<TrackingStatusView> StatusAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        string side = plan.ShortName ?? plan.SideName;

        // The send that put the side in Tracking: the latest one that finished.
        SendJob? job = await db.SendJobs.AsNoTracking().Where(j => j.FactionPlanId == planId && j.State == SendJobState.Done && j.Kind == SendJobKinds.Send)
            .OrderByDescending(j => j.FinishedAt).FirstOrDefaultAsync(ct);
        if (job is null || job.TrackingEventId is null)
            return new TrackingStatusView(false, null, null, side, null, null, null, plan.TimeZone, null, "ok", null, null, 0, 0, null, null, [], [], TrackingRunnersPolicy.Word(plan.TrackingRunners));

        // Planning's own side of it: who was mailed, who is unconfirmed.
        List<EventPlayer> players = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.Status == RosterStatus.OnTheSide && p.Email != null)
            .OrderBy(p => p.Callsign).ThenBy(p => p.Name).ToListAsync(ct);
        Dictionary<Guid, SendEmail> mails = await db.SendEmails.AsNoTracking().Where(x => x.FactionPlanId == planId).ToDictionaryAsync(x => x.EventPlayerId, ct);
        Dictionary<Guid, Account> accounts = await db.Accounts.AsNoTracking()
            .Where(a => players.Select(p => p.AccountId).Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        string sender = await db.Accounts.AsNoTracking().Where(a => a.Id == job.SenderAccountId).Select(a => a.Email).FirstOrDefaultAsync(ct) ?? "";
        // The sender owns the game; they are never mailed and never "unconfirmed" in the sense this card counts.
        List<EventPlayer> reached = players.Where(p => !string.Equals(p.Email, sender, StringComparison.OrdinalIgnoreCase)).ToList();
        // "Every player" keeps the per-player counts. Otherwise the app mail went to the expected runners only, so only they are counted.
        bool everyone = plan.TrackingRunners == TrackingRunners.EveryPlayer;
        List<EventPlayer> counted = everyone ? reached : reached.Where(p => TrackingRunnersPolicy.Runs(plan.TrackingRunners, p.UnitRole, p.IsTracker)).ToList();
        int emailed = counted.Count(p => mails.TryGetValue(p.Id, out SendEmail? m) && m.SentAt is not null);
        int notConfirmed = counted.Count(p => !(p.AccountId is { } id && accounts.TryGetValue(id, out Account? a) && a.IsEmailConfirmed));
        var rows = reached.Where(p => mails.ContainsKey(p.Id))
            .Select(p => new TrackingPlayerView(p.Id, p.Name ?? p.Email!, p.Callsign, mails[p.Id].SentAt is null ? "failed" : "sent", mails[p.Id].SentAt)).ToList();

        // Tracking's side of it: a live read, as the sender. Failing it must not hide the rest.
        string read = "ok"; string? problem = null;
        HashSet<string>? liveEmails = null;
        string? gameName = null, gameState = null; DateTimeOffset? startsAt = null; int? inTracking = null; int checkedIn = 0;
        WalkUpCodeView? walkUp = null;
        TrackingToken? opened = await tokens.OpenAsync(planId, job.SenderAccountId, ct);
        if (opened is not { } token)
        {
            read = "unavailable";
            problem = "Planning has no Tracking access for the sender any more. The counts from Tracking are not shown.";
        }
        else
        {
            try
            {
                TrackingEventDetail game = await tracking.GetEventAsync(token, job.TrackingEventId.Value, ct);
                gameName = game.Name; gameState = game.State; startsAt = game.StartsAt;
                List<TrackingMember> live = game.Members.Where(m => m.Kind == "Player" && !m.Revoked).ToList();
                inTracking = live.Count;
                liveEmails = live.Where(m => m.Email is not null).Select(m => m.Email!.ToLowerInvariant()).ToHashSet();
                checkedIn = live.Count(m => m.CheckedIn);
                if (job.JoinCodeId is { } codeId)
                {
                    TrackingJoinCodeInfo? code = (await tracking.ListJoinCodesAsync(token, job.TrackingEventId.Value, ct)).FirstOrDefault(c => c.Id == codeId);
                    if (code is not null) walkUp = new WalkUpCodeView(code.Hint, code.MaxUses, code.Uses, code.ExpiresAt, code.Usable);
                }
            }
            catch (Exception ex) when (ex is TrackingApiException or TrackingUnavailableException && !ct.IsCancellationRequested)
            {
                log.LogWarning(ex, "G03: could not read the game in Tracking for plan {PlanId}", planId);
                read = "unavailable";
                problem = ex is TrackingApiException refused ? refused.Message : "BLUFOR Tracking did not answer. Try again in a moment.";
            }
        }

        // "Live in Tracking" is the game running or paused; Scheduled is "In Tracking"; an ended game says so.
        string stateWord = gameState switch { "Active" or "Paused" => "Live in Tracking", "Ended" => "Ended in Tracking", _ => "In Tracking" };

        // Game day: the plan's own day, in its zone. Before it, no check-in count leaves this class.
        CheckedInView? gameDay = read == "ok" && inTracking is { } total && IsGameDay(clock, plan, startsAt) ? new CheckedInView(checkedIn, total) : null;

        TrackingCoverageView? coverage = everyone ? null : await CoverageAsync(plan, players, liveEmails, ct);

        return new TrackingStatusView(true, "done", stateWord, side, job.FinishedAt, gameName, startsAt, plan.TimeZone, gameState, read, problem,
            inTracking, emailed, notConfirmed, gameDay, walkUp, await PendingAsync(planId, job.FinishedAt ?? job.CreatedAt, ct), rows,
            TrackingRunnersPolicy.Word(plan.TrackingRunners), coverage);
    }

    /// <summary>
    /// Squads with a tracker (#1207). The sender is not a roster member here but may be on the roster as a
    /// player, and counts like any other person: Tracking lists them in its roster.
    /// </summary>
    private async Task<TrackingCoverageView> CoverageAsync(FactionPlan plan, List<EventPlayer> players, HashSet<string>? liveEmails, CancellationToken ct)
    {
        var squads = await db.Squads.AsNoTracking().Where(s => s.Platoon.FactionPlanId == plan.Id)
            .OrderBy(s => s.Platoon.Order).ThenBy(s => s.Order).Select(s => new { s.Id, s.Name, Platoon = s.Platoon.Name }).ToListAsync(ct);
        return TrackingRunnersPolicy.Coverage(plan.TrackingRunners, squads.Select(s => (s.Id, s.Name, s.Platoon)),
            [.. players.Select(p => new TrackingRunnersPolicy.Member(p.Name, p.Callsign, p.Email, p.SquadId, p.UnitRole, p.IsTracker))], liveEmails);
    }

    internal static bool IsGameDay(TimeProvider clock, FactionPlan plan, DateTimeOffset? startsAt)
    {
        TimeZoneInfo zone = plan.TimeZone is { Length: > 0 } id && TimeZoneInfo.TryFindSystemTimeZoneById(id, out TimeZoneInfo? z) ? z : TimeZoneInfo.Utc;
        DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);
        DateOnly? day = plan.StartsOn ?? (startsAt is { } s ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s, zone).DateTime) : null);
        return day is { } d && today >= d;
    }

    /// <summary>Changes made after the send that Tracking does not have. The words follow G03: "2 roster · 1 map".</summary>
    private async Task<IReadOnlyList<PendingChangeView>> PendingAsync(Guid planId, DateTimeOffset since, CancellationToken ct)
    {
        List<string> actions = await db.PlanActivities.AsNoTracking().Where(a => a.FactionPlanId == planId && a.At > since).Select(a => a.Action).ToListAsync(ct);
        var result = new List<PendingChangeView>();
        foreach ((string kind, Func<string, bool> matches) in Kinds)
            if (actions.Count(matches) is > 0 and int n) result.Add(new PendingChangeView(kind, n));
        return result;
    }
}
