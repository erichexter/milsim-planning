using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Notifications;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.ChangeRequests;

/// <summary>
/// Players ask to move; staff approve or deny (RCHG-01..05). Moved out of the two old controllers, which
/// held 14 direct database calls. A player only ever touches their own requests: their roster row is
/// the one bound to their account on this plan. Staff decide; approving moves the player and resolves
/// the request in one save. Fixed: approve checked that the squad was in the given platoon but not that
/// the platoon was in this event, so a player could be moved into another event's squad.
/// </summary>
public sealed class RosterChangeRequestService(
    AppDbContext db,
    IPlanAccess access,
    ICurrentUser me,
    IActivityLog activity,
    INotificationQueue notifications,
    TimeProvider clock,
    Microsoft.Extensions.Options.IOptions<MilsimPlanning.Api.Announcements.AnnouncementLimits> limits)
{
    private MilsimPlanning.Api.Announcements.AnnouncementLimits Limits => limits.Value;

    // ── The player's side ────────────────────────────────────────────────────

    /// <summary>One pending request per player per plan.</summary>
    public async Task<ChangeRequestCreated> SubmitAsync(Guid planId, SubmitChangeRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.Player, ct);
        string note = Problems.Required(request.Note, "note", "what you would like changed", 1000);
        EventPlayer player = await MyRowAsync(planId, ct);

        if (await db.RosterChangeRequests.AnyAsync(r => r.EventPlayerId == player.Id && r.Status == RosterChangeStatus.Pending, ct))
            throw new ApiProblemException(409, "alreadyPending", "You already have a pending change request for this event.");

        var row = new RosterChangeRequest
        {
            FactionPlanId = planId,
            EventPlayerId = player.Id,
            Note = note,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
        };
        db.RosterChangeRequests.Add(row);
        activity.Record(planId, "changeRequest.submitted", player.Name);
        await db.SaveChangesAsync(ct);
        return new ChangeRequestCreated(row.Id, row.Status.ToString());
    }

    /// <summary>The caller's newest request, or null.</summary>
    public async Task<MyChangeRequestDto?> GetMineAsync(Guid planId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.Player, ct);
        Guid accountId = me.AccountId;
        return await db.RosterChangeRequests
            .Where(r => r.FactionPlanId == planId && r.EventPlayer.FactionPlanId == planId && r.EventPlayer.AccountId == accountId)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new MyChangeRequestDto(r.Id, r.Note, r.Status.ToString(), r.CommanderNote, r.CreatedAt, r.ResolvedAt))
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>Cancels the caller's own pending request. Someone else's request is "not found".</summary>
    public async Task CancelAsync(Guid planId, Guid requestId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.Player, ct);
        Guid accountId = me.AccountId;
        RosterChangeRequest request = await db.RosterChangeRequests
            .Include(r => r.EventPlayer)
            .FirstOrDefaultAsync(r => r.Id == requestId && r.FactionPlanId == planId
                && r.EventPlayer.FactionPlanId == planId && r.EventPlayer.AccountId == accountId, ct)
            ?? throw Problems.NotFound("change request");
        if (request.Status != RosterChangeStatus.Pending)
            throw new ApiProblemException(422, "notPending", "Only pending requests can be cancelled.");

        db.RosterChangeRequests.Remove(request);
        activity.Record(planId, "changeRequest.cancelled", request.EventPlayer.Name);
        await db.SaveChangesAsync(ct);
    }

    // ── The staff side ───────────────────────────────────────────────────────

    public async Task<List<PendingChangeRequestDto>> ListPendingAsync(Guid planId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        return await db.RosterChangeRequests
            .Where(r => r.FactionPlanId == planId && r.Status == RosterChangeStatus.Pending)
            .OrderBy(r => r.CreatedAt)
            .Select(r => new PendingChangeRequestDto(r.Id, r.Note, r.CreatedAt,
                new PendingPlayerDto(r.EventPlayer.Id, r.EventPlayer.Name, r.EventPlayer.Callsign, r.EventPlayer.PlatoonId, r.EventPlayer.SquadId)))
            .ToListAsync(ct);
    }

    /// <summary>RCHG-05: moves the player to the squad (which must be in the platoon, both in this plan) and resolves the request.</summary>
    public async Task ApproveAsync(Guid planId, Guid requestId, ApproveChangeRequest body, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        RosterChangeRequest request = await PendingAsync(planId, requestId, ct);
        string? note = Problems.Optional(body.CommanderNote, "commanderNote", 1000);

        Squad squad = await db.Squads.Include(s => s.Platoon)
            .FirstOrDefaultAsync(s => s.Id == body.SquadId && s.PlatoonId == body.PlatoonId && s.Platoon.FactionPlanId == planId, ct)
            ?? throw Problems.Invalid("squadNotInPlatoon", "That squad is not in that platoon of this plan.");

        request.EventPlayer.PlatoonId = squad.PlatoonId;
        request.EventPlayer.SquadId = squad.Id;
        Resolve(request, RosterChangeStatus.Approved, note);
        activity.Record(planId, "changeRequest.approved", $"{request.EventPlayer.Name} → {squad.Name}, {squad.Platoon.Name}");
        await db.SaveChangesAsync(ct);
        await NotifyAsync(planId, request.EventPlayer, "approved", request.Note, note, ct);
    }

    public async Task DenyAsync(Guid planId, Guid requestId, DenyChangeRequest body, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        RosterChangeRequest request = await PendingAsync(planId, requestId, ct);
        string? note = Problems.Optional(body.CommanderNote, "commanderNote", 1000);
        Resolve(request, RosterChangeStatus.Denied, note);
        activity.Record(planId, "changeRequest.denied", request.EventPlayer.Name);
        await db.SaveChangesAsync(ct);
        await NotifyAsync(planId, request.EventPlayer, "denied", request.Note, note, ct);
    }

    /// <summary>
    /// Emails a decision to one player of this plan. Only to a player whose account is bound, i.e. who
    /// proved the address: staff cannot use this to mail arbitrary text to any pasted address.
    /// </summary>
    public async Task QueueDecisionEmailAsync(Guid planId, QueueRosterDecisionRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        string decision = (request.Decision ?? "").Trim().ToLowerInvariant();
        if (decision is not ("approved" or "denied"))
            throw Problems.Invalid("badDecision", "Decision must be 'approved' or 'denied'.");
        string summary = Problems.Required(request.RequestedChangeSummary, "requestedChangeSummary", "the requested change", 1000);
        string? note = Problems.Optional(request.CommanderNote, "commanderNote", 1000);

        EventPlayer player = await db.EventPlayers.FirstOrDefaultAsync(p => p.Id == request.EventPlayerId && p.FactionPlanId == planId, ct)
            ?? throw Problems.NotFound("player");
        if (player.AccountId is null)
            throw new ApiProblemException(422, "notRegistered", "This player has not confirmed their email with BLUFOR yet, so they cannot be emailed.");

        activity.Record(planId, "changeDecision.emailed", $"{player.Name}: {decision}");
        await db.SaveChangesAsync(ct);
        await NotifyAsync(planId, player, decision, summary, note, ct);
    }

    private async Task<EventPlayer> MyRowAsync(Guid planId, CancellationToken ct)
    {
        Guid accountId = me.AccountId;
        return await db.EventPlayers.FirstOrDefaultAsync(p => p.FactionPlanId == planId && p.AccountId == accountId, ct)
            ?? throw Problems.NotOnRoster();
    }

    private async Task<RosterChangeRequest> PendingAsync(Guid planId, Guid requestId, CancellationToken ct)
    {
        RosterChangeRequest request = await db.RosterChangeRequests
            .Include(r => r.EventPlayer)
            .FirstOrDefaultAsync(r => r.Id == requestId && r.FactionPlanId == planId && r.EventPlayer.FactionPlanId == planId, ct)
            ?? throw Problems.NotFound("change request");
        if (request.Status != RosterChangeStatus.Pending)
            throw new ApiProblemException(422, "notPending", "Request is no longer pending.");
        return request;
    }

    private void Resolve(RosterChangeRequest request, RosterChangeStatus status, string? note)
    {
        request.Status = status;
        request.CommanderNote = note;
        request.ResolvedAt = clock.GetUtcNow().UtcDateTime;
    }

    /// <summary>
    /// The action recorded for every decision email actually queued, and the only thing the daily cap
    /// counts.
    ///
    /// It exists because the cap used to count "changeDecision.emailed", which only the manual
    /// email-a-decision route records. Approving and denying record "changeRequest.approved" and
    /// "changeRequest.denied" instead, so both passed through the gate below and were never counted: the
    /// counter could sit at zero while mail went out. The gate was in the right place and the measurement
    /// was taken from the wrong source (M0 gate re-review).
    ///
    /// Counting the three existing actions together would not do either, because approve and deny are
    /// recorded even when the player has no account and no email is sent.
    /// </summary>
    private const string DecisionEmailAction = "decisionEmail.queued";

    /// <summary>
    /// The one place a decision email is queued, which is why the daily limit is enforced here rather
    /// than at each of the three callers: a limit applied at some of them is not a limit (M0 review M2).
    /// </summary>
    private async Task NotifyAsync(Guid planId, EventPlayer player, string decision, string summary, string? note, CancellationToken ct)
    {
        // Nothing is sent to a player who has not proved their address, so nothing is counted either.
        if (player.AccountId is null) return;

        // Under the same per-plan mail lock as announcements, and in one transaction with the row that
        // records the send: counting and then inserting lets two callers both read "there is room"
        // (pre-release review, minor).
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(4, {MilsimPlanning.Api.Announcements.AnnouncementService.PlanKey(planId)})", ct);

        DateTimeOffset since = clock.GetUtcNow() - TimeSpan.FromHours(Math.Max(1, Limits.WindowHours));
        int sentToday = await db.PlanActivities
            .CountAsync(a => a.FactionPlanId == planId && a.Action == DecisionEmailAction && a.At > since, ct);

        if (sentToday >= Limits.MaxDecisionsPerPlanPerDay)
        {
            throw new ApiProblemException(429, "tooManyDecisionEmails",
                $"This plan has sent its {Limits.MaxDecisionsPerPlanPerDay} roster decision emails for "
                + "today. The decision is recorded; the player can be told tomorrow.");
        }

        string eventName = await db.FactionPlans.Where(p => p.Id == planId).Select(p => p.EventName).FirstAsync(ct);

        // Recorded and saved BEFORE the email is queued, so the next call counts this one. Every path
        // through here records it, which is the whole point.
        activity.Record(planId, DecisionEmailAction, $"{player.Name}: {decision}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        /* A PLACE TO CLAIM CANNOT HAVE A CHANGE REQUEST (#1000). Making one needs a signed-in
         * account, and an unclaimed place has none, so this is unreachable for one. It is guarded
         * rather than asserted with `!`, because the cost of being wrong is an email job with a
         * null recipient, and the cost of being right is one comparison. */
        if (player.Email is not null)
            await notifications.EnqueueAsync(
                new RosterChangeDecisionJob(player.Email, player.Name, eventName, decision, summary, note), ct);
    }
}
