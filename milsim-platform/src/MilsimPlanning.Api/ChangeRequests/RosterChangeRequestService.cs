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
        (string kind, Guid? targetPlatoon, Guid? targetSquad) = await TargetAsync(planId, request, ct);

        if (await db.RosterChangeRequests.AnyAsync(r => r.EventPlayerId == player.Id && r.Status == RosterChangeStatus.Pending, ct))
            throw new ApiProblemException(409, "alreadyPending", "You already have a pending change request for this event.");

        var row = new RosterChangeRequest
        {
            FactionPlanId = planId,
            EventPlayerId = player.Id,
            Note = note,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
            Kind = kind,
            TargetPlatoonId = targetPlatoon,
            TargetSquadId = targetSquad,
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
        RosterChangeRequest? r = await db.RosterChangeRequests.AsNoTracking()
            .Where(r => r.FactionPlanId == planId && r.EventPlayer.FactionPlanId == planId && r.EventPlayer.AccountId == accountId)
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (r is null) return null;
        Units units = await UnitsAsync(planId, ct);
        return new MyChangeRequestDto(r.Id, r.Note, r.Status.ToString(), r.CommanderNote, r.CreatedAt, r.ResolvedAt,
            r.Kind, units.Describe(r.TargetPlatoonId, r.TargetSquadId));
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

    /// <summary>
    /// R05 (#1038): every request on the side for staff, who decide. A platoon leader sees the requests
    /// from players in their platoon, and a squad leader those from their squad, to read only: the
    /// decision stays with the faction leader and co-leaders. A player has no view of this list.
    /// </summary>
    public async Task<ChangeRequestBoard> BoardAsync(Guid planId, CancellationToken ct = default)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.SquadLeader, ct);
        bool staff = PlanAccess.IsStaff(role);
        Units units = await UnitsAsync(planId, ct);

        List<RosterChangeRequest> all = await db.RosterChangeRequests.AsNoTracking()
            .Include(r => r.EventPlayer)
            .Where(r => r.FactionPlanId == planId && r.EventPlayer.FactionPlanId == planId)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(ct);

        if (!staff)
        {
            /* THE LEADER'S OWN UNIT, from their own roster row: a platoon leader's platoon, a squad
             * leader's squad. A leader with no unit yet sees nothing rather than everything. */
            Guid accountId = me.AccountId;
            EventPlayer? mine = await db.EventPlayers.AsNoTracking()
                .FirstOrDefaultAsync(p => p.FactionPlanId == planId && p.AccountId == accountId && p.Status == RosterStatus.OnTheSide, ct);
            Guid? platoon = mine is null ? null : mine.PlatoonId ?? units.PlatoonOf(mine.SquadId);
            Guid? squad = mine?.SquadId;
            all = role == PlanRole.PlatoonLeader
                ? all.Where(r => platoon is not null && (r.EventPlayer.PlatoonId ?? units.PlatoonOf(r.EventPlayer.SquadId)) == platoon).ToList()
                : all.Where(r => squad is not null && r.EventPlayer.SquadId == squad).ToList();
        }

        // Team mates per squad, for the "4 of the 8 players in 1-2 are on team Bravo-6" line.
        var teams = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.Status == RosterStatus.OnTheSide && p.SquadId != null && p.TeamAffiliation != null)
            .Select(p => new { p.Id, p.SquadId, p.TeamAffiliation })
            .ToListAsync(ct);

        BoardRequest Card(RosterChangeRequest r)
        {
            EventPlayer p = r.EventPlayer;
            Dictionary<Guid, int> mates = p.TeamAffiliation is null
                ? []
                : teams.Where(t => t.Id != p.Id && string.Equals(t.TeamAffiliation, p.TeamAffiliation, StringComparison.OrdinalIgnoreCase))
                    .GroupBy(t => t.SquadId!.Value).ToDictionary(g => g.Key, g => g.Count());
            return new BoardRequest(r.Id, r.Status.ToString(), r.Kind, r.Note, r.CommanderNote, r.CreatedAt, r.ResolvedAt,
                new BoardPlayer(p.Id, p.Name, p.Callsign, p.TeamAffiliation, p.PlatoonId, p.SquadId,
                    units.Describe(p.PlatoonId, p.SquadId) ?? "not assigned"),
                r.TargetPlatoonId, r.TargetSquadId, units.Describe(r.TargetPlatoonId, r.TargetSquadId), mates);
        }

        Dictionary<Guid, int> counts = (await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.Status == RosterStatus.OnTheSide && p.SquadId != null)
            .GroupBy(p => p.SquadId).Select(g => new { g.Key, N = g.Count() })
            .ToListAsync(ct)).ToDictionary(x => x.Key!.Value, x => x.N);

        string shortName = await db.FactionPlans.Where(p => p.Id == planId).Select(p => p.ShortName ?? p.SideName).FirstAsync(ct);
        return new ChangeRequestBoard(
            shortName,
            staff,
            all.Where(r => r.Status == RosterChangeStatus.Pending).Select(Card).ToList(),
            all.Where(r => r.Status == RosterChangeStatus.Approved).OrderByDescending(r => r.ResolvedAt).Select(Card).ToList(),
            all.Where(r => r.Status == RosterChangeStatus.Denied).OrderByDescending(r => r.ResolvedAt).Select(Card).ToList(),
            staff ? units.Squads.Select(q => new BoardSquad(q.Id, q.Name, q.PlatoonId, units.PlatoonName(q.PlatoonId), counts.GetValueOrDefault(q.Id))).ToList() : []);
    }

    /// <summary>The platoons and squads of a plan, for naming where somebody is and where they want to go.</summary>
    private sealed record Units(IReadOnlyList<(Guid Id, string Name)> Platoons, IReadOnlyList<(Guid Id, string Name, Guid PlatoonId)> Squads)
    {
        public string PlatoonName(Guid id) => Platoons.FirstOrDefault(p => p.Id == id).Name ?? "";
        public Guid? PlatoonOf(Guid? squad) => squad is null ? null : Squads.Where(s => s.Id == squad).Select(s => (Guid?)s.PlatoonId).FirstOrDefault();

        /// <summary>"1st Platoon · 1-1 Viper", "2nd Platoon", or null when neither is known.</summary>
        public string? Describe(Guid? platoon, Guid? squad)
        {
            var s = Squads.FirstOrDefault(x => x.Id == squad);
            if (squad is not null && s.Name is not null) return $"{PlatoonName(s.PlatoonId)} · {s.Name}";
            if (platoon is not null && PlatoonName(platoon.Value) is { Length: > 0 } name) return name;
            return null;
        }
    }

    private async Task<Units> UnitsAsync(Guid planId, CancellationToken ct)
    {
        var platoons = await db.Platoons.AsNoTracking().Where(p => p.FactionPlanId == planId).OrderBy(p => p.Order)
            .Select(p => new { p.Id, p.Name }).ToListAsync(ct);
        var squads = await db.Squads.AsNoTracking().Where(s => s.Platoon.FactionPlanId == planId)
            .OrderBy(s => s.Platoon.Order).ThenBy(s => s.Order)
            .Select(s => new { s.Id, s.Name, s.PlatoonId }).ToListAsync(ct);
        return new Units(platoons.Select(p => (p.Id, p.Name)).ToList(), squads.Select(s => (s.Id, s.Name, s.PlatoonId)).ToList());
    }

    /// <summary>
    /// P08's choice, checked: the kind is one of three, and a named squad or platoon is in this plan.
    /// A target from another plan is answered like a missing one.
    /// </summary>
    private async Task<(string Kind, Guid? Platoon, Guid? Squad)> TargetAsync(Guid planId, SubmitChangeRequest r, CancellationToken ct)
    {
        string kind = string.IsNullOrWhiteSpace(r.Kind) ? "other" : r.Kind.Trim().ToLowerInvariant();
        if (kind is not ("squad" or "platoon" or "other"))
            throw Problems.Invalid("badKind", "Choose another squad, another platoon, or something else.");
        Guid? squad = kind == "squad" ? r.TargetSquadId : null;
        Guid? platoon = kind == "platoon" ? r.TargetPlatoonId : null;
        if (squad is { } s && !await db.Squads.AnyAsync(x => x.Id == s && x.Platoon.FactionPlanId == planId, ct))
            throw Problems.NotFound("squad");
        if (platoon is { } p && !await db.Platoons.AnyAsync(x => x.Id == p && x.FactionPlanId == planId, ct))
            throw Problems.NotFound("platoon");
        return (kind, platoon, squad);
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
        if (body.Notify) await NotifyAsync(planId, request.EventPlayer, "approved", request.Note, note, ct);
    }

    public async Task DenyAsync(Guid planId, Guid requestId, DenyChangeRequest body, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        RosterChangeRequest request = await PendingAsync(planId, requestId, ct);
        string? note = Problems.Optional(body.CommanderNote, "commanderNote", 1000);
        Resolve(request, RosterChangeStatus.Denied, note);
        activity.Record(planId, "changeRequest.denied", request.EventPlayer.Name);
        await db.SaveChangesAsync(ct);
        if (body.Notify) await NotifyAsync(planId, request.EventPlayer, "denied", request.Note, note, ct);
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
