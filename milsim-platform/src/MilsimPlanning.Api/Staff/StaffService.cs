using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Email;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Notifications;
using MilsimPlanning.Api.Plans;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Staff;

/// <summary>
/// Co-leaders: inviting them, and the staff list on Faction settings (#1010, boards A05 and S03).
/// </summary>
public sealed class StaffService(
    AppDbContext db, IPlanAccess access, ConfirmedEmailGate gate, ICurrentUser me,
    IActivityLog activity, INotificationQueue notifications, TimeProvider clock,
    IEmailService email, IConfiguration config, IHttpContextAccessor http, ILogger<StaffService> log)
{
    // ── The leader's side ─────────────────────────────────────────────────────────────────────

    /// <summary>The staff table on S03, plus the invitations nobody has answered yet.</summary>
    public async Task<StaffView> ViewAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        DateTimeOffset now = clock.GetUtcNow();

        var staff = await db.FactionStaff
            .Where(s => s.FactionPlanId == planId)
            .Select(s => new StaffMember(
                s.AccountId,
                s.Account.DisplayName,
                s.Account.Email,
                s.Role == StaffRole.Owner ? "owner" : "coLeader",
                s.Account.EmailConfirmedAt != null && s.Account.EmailConfirmedFor == s.Account.Email,
                s.AddedAt))
            .ToListAsync(ct);

        var invites = await db.StaffInvites
            .Where(i => i.FactionPlanId == planId
                        && i.AcceptedAt == null && i.DeclinedAt == null && i.RevokedAt == null
                        && i.ExpiresAt > now)
            .Select(i => new PendingInvite(i.Id, i.Email, i.CreatedAt, i.ExpiresAt))
            .ToListAsync(ct);

        /* The owner first, then co-leaders by when they joined. S03 draws the owner at the top and
         * a leader scanning the table expects to find themselves where they were last time. */
        /* The SHORT name, for the headings. S03 writes "Raven's leaders" and "Head count (Raven
         * total)", not the full "Task Force Raven": inside one side the long form is noise. */
        string shortName = await db.FactionPlans
            .Where(p => p.Id == planId)
            .Select(p => p.ShortName ?? p.SideName)
            .FirstAsync(ct);

        return new StaffView(
            shortName,
            staff.OrderByDescending(s => s.Role == "owner").ThenBy(s => s.AddedAt).ToList(),
            invites.OrderBy(i => i.CreatedAt).ToList());
    }

    /// <summary>
    /// Ask somebody to co-lead. The token goes into the email and nowhere else (#1225).
    /// It is not in the reply: the caller is the leader, and the leader must not hold the invitee's key.
    /// </summary>
    public async Task<InviteMade> InviteAsync(Guid planId, string? email, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);

        string address = Normalize(email)
            ?? throw new ApiProblemException(400, "noEmail", "Type the address to send the invitation to.");

        if (!address.Contains('@') || address.Length > 320)
            throw new ApiProblemException(400, "badEmail", "That does not look like an email address.");

        DateTimeOffset now = clock.GetUtcNow();

        /* ALREADY STAFF is not an error worth a red message. The leader looked at the table, did
         * not find the name they expected, and tried again. Say so plainly. */
        bool alreadyStaff = await db.FactionStaff
            .AnyAsync(s => s.FactionPlanId == planId && s.Account.Email == address, ct);
        if (alreadyStaff)
            throw new ApiProblemException(409, "alreadyStaff", "That person already leads this side.");

        StaffInvite? open = await db.StaffInvites
            .FirstOrDefaultAsync(i => i.FactionPlanId == planId && i.Email == address
                                      && i.AcceptedAt == null && i.DeclinedAt == null && i.RevokedAt == null, ct);

        string token = TokenCredential.New();

        if (open is not null && open.ExpiresAt > now)
        {
            /* Re-sending to the same person REPLACES the link rather than making a second row. The
             * old link stops working, which is what a leader means by "send it again": the first
             * one went to spam, and two live links to one invitation is one more than anybody
             * needs. */
            open.TokenHash = TokenCredential.Hash(token);
            open.CreatedAt = now;
            open.ExpiresAt = now + StaffInvite.Lifetime;
            open.InvitedByAccountId = me.AccountId;
            await db.SaveChangesAsync(ct);
            return new InviteMade(open.Id, address, open.ExpiresAt, Resent: true,
                EmailSent: await SendInviteAsync(planId, address, token, open.ExpiresAt, ct));
        }

        if (open is not null)
        {
            // Expired, so it is in the way of the unique index. Close it and make a fresh one.
            open.RevokedAt = now;
        }

        StaffInvite invite = new()
        {
            FactionPlanId = planId,
            Email = address,
            Role = StaffRole.CoLeader,
            TokenHash = TokenCredential.Hash(token),
            InvitedByAccountId = me.AccountId,
            CreatedAt = now,
            ExpiresAt = now + StaffInvite.Lifetime,
        };

        db.StaffInvites.Add(invite);
        activity.Record(planId, "staff.invite", address);
        await db.SaveChangesAsync(ct);

        return new InviteMade(invite.Id, address, invite.ExpiresAt, Resent: false,
            EmailSent: await SendInviteAsync(planId, address, token, invite.ExpiresAt, ct));
    }

    /// <summary>
    /// Mail the link. Sent here, not queued, so the reply can say whether it left: a queued job that fails
    /// is only a log line, and the screen used to say "Invitation sent" with nothing sent (#1225). A failure
    /// does not undo the invitation. The leader sends it again, which replaces the link.
    /// </summary>
    private async Task<bool> SendInviteAsync(Guid planId, string to, string token, DateTimeOffset expiresAt, CancellationToken ct)
    {
        string side = await db.FactionPlans.Where(p => p.Id == planId)
            .Select(p => p.ShortName ?? p.SideName).FirstAsync(ct);
        string by = await db.Accounts.Where(a => a.Id == me.AccountId)
            .Select(a => a.DisplayName ?? a.Email).FirstAsync(ct);

        try
        {
            await email.SendAsync(NotificationWorker.BuildCoLeaderInvite(
                new CoLeaderInviteJob(to, side, by, expiresAt, PublicUrls.StaffInvitePage(PublicUrls.PlanBase(config, RequestOrigin()), token))), ct);
            // Codes only: the plan id, never the address or the token.
            log.LogInformation("staffInvite.emailSent plan={Plan}", planId);
            return true;
        }
        catch (EmailSendException ex)
        {
            log.LogWarning("staffInvite.emailFailed plan={Plan} error={Error}", planId, ex.GetType().Name);
            return false;
        }
    }

    /// <summary>
    /// This request's own origin, the fallback when Planning:PublicBaseUrl is not set (a developer's laptop).
    /// <see cref="PublicUrls.PlanBase"/> owns the "/plan" prefix, so this adds nothing to it (#1381).
    /// </summary>
    private string? RequestOrigin()
    {
        HttpRequest? request = http.HttpContext?.Request;
        return request is null ? null : $"{request.Scheme}://{request.Host}{request.PathBase}";
    }

    /// <summary>Take an invitation back before it is answered.</summary>
    public async Task RevokeInviteAsync(Guid planId, Guid inviteId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);

        StaffInvite invite = await db.StaffInvites
            .FirstOrDefaultAsync(i => i.Id == inviteId && i.FactionPlanId == planId, ct)
            ?? throw new ApiProblemException(404, "noSuchInvite", "That invitation does not exist.");

        if (!invite.IsOpen(clock.GetUtcNow()))
            throw new ApiProblemException(409, "inviteClosed", "That invitation was already answered.");

        invite.RevokedAt = clock.GetUtcNow();
        activity.Record(planId, "staff.inviteRevoked", invite.Email);
        await db.SaveChangesAsync(ct);
    }

    // ── The invited person's side ─────────────────────────────────────────────────────────────

    /// <summary>
    /// What A05 shows. Open to anyone holding the link, and deliberately thin: who is asking, which
    /// side, and what a co-leader can do. Nothing of the plan itself, because the person reading
    /// has not accepted and may decline.
    /// </summary>
    public async Task<InvitePageView> InvitePageAsync(string token, CancellationToken ct)
    {
        StaffInvite invite = await OpenInviteAsync(token, ct);

        var plan = await db.FactionPlans
            .Where(p => p.Id == invite.FactionPlanId)
            .Select(p => new { p.SideName, p.ShortName, p.EventName, p.StartsOn, p.EndsOn, p.FieldName })
            .FirstAsync(ct);

        string invitedBy = await db.Accounts
            .Where(a => a.Id == invite.InvitedByAccountId)
            .Select(a => a.DisplayName ?? a.Email)
            .FirstOrDefaultAsync(ct) ?? "A faction leader";

        return new InvitePageView(
            invitedBy, plan.SideName, plan.ShortName ?? plan.SideName, plan.EventName,
            plan.StartsOn, plan.EndsOn, plan.FieldName, invite.Email, invite.ExpiresAt);
    }

    /// <summary>
    /// Accept, and become a co-leader.
    ///
    /// <para>The #990 gate runs first. A co-leader reads every address on the roster and sends mail
    /// as this side, so the account doing it must have proved it owns its own address.</para>
    /// </summary>
    public async Task<AcceptOutcome> AcceptAsync(string token, CancellationToken ct)
    {
        Account account = await gate.RequireAsync(ct);
        StaffInvite invite = await OpenInviteAsync(token, ct);

        /* THE ADDRESS MUST MATCH. The board puts "Not you? Switch account" next to the signed-in
         * name for exactly this: a link forwarded to a colleague, opened by whoever happened to be
         * signed in, would put the wrong person on the side. */
        if (!string.Equals(account.Email, invite.Email, StringComparison.OrdinalIgnoreCase))
            throw new ApiProblemException(403, "wrongAccount",
                $"This invitation was sent to {invite.Email}. Sign in as that person to accept it.");

        DateTimeOffset now = clock.GetUtcNow();

        bool already = await db.FactionStaff
            .AnyAsync(s => s.FactionPlanId == invite.FactionPlanId && s.AccountId == account.Id, ct);

        if (!already)
        {
            db.FactionStaff.Add(new FactionStaff
            {
                FactionPlanId = invite.FactionPlanId,
                AccountId = account.Id,
                Role = StaffRole.CoLeader,
                AddedAt = now,
                AddedByAccountId = invite.InvitedByAccountId,
            });
        }

        invite.AcceptedAt = now;
        activity.Record(invite.FactionPlanId, "staff.inviteAccepted", invite.Email);
        await db.SaveChangesAsync(ct);

        return new AcceptOutcome(invite.FactionPlanId);
    }

    /// <summary>Turn the invitation down. The board: "BARON sees your answer."</summary>
    public async Task<AcceptOutcome> DeclineAsync(string token, CancellationToken ct)
    {
        Account account = await gate.RequireAsync(ct);
        StaffInvite invite = await OpenInviteAsync(token, ct);

        if (!string.Equals(account.Email, invite.Email, StringComparison.OrdinalIgnoreCase))
            throw new ApiProblemException(403, "wrongAccount",
                $"This invitation was sent to {invite.Email}. Sign in as that person to answer it.");

        invite.DeclinedAt = clock.GetUtcNow();
        activity.Record(invite.FactionPlanId, "staff.inviteDeclined", invite.Email);
        await db.SaveChangesAsync(ct);
        return new AcceptOutcome(invite.FactionPlanId);
    }

    // ── Changing the table ────────────────────────────────────────────────────────────────────

    /// <summary>Take somebody off the staff. A co-leader may remove a co-leader; nobody removes the owner.</summary>
    public async Task RemoveAsync(Guid planId, Guid accountId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);

        FactionStaff row = await db.FactionStaff
            .FirstOrDefaultAsync(s => s.FactionPlanId == planId && s.AccountId == accountId, ct)
            ?? throw new ApiProblemException(404, "noSuchStaff", "That person does not lead this side.");

        /* THE OWNER STAYS. S03 is explicit that delete and transfer are the owner's alone, and a
         * side with no owner has nobody who can do either. Removing the owner is the one way a
         * co-leader could strand a plan, so it is refused rather than guarded by convention. */
        if (row.Role == StaffRole.Owner)
            throw new ApiProblemException(409, "cannotRemoveOwner",
                "The faction leader cannot be removed. Transfer the side first.");

        db.FactionStaff.Remove(row);
        // Their Tracking send token goes at their next sign-in (#1049), in the same save as the removal.
        await SenderTokenService.QueueRevokeAsync(db, planId, accountId, SenderTokenService.ReasonStaffRemoved, clock.GetUtcNow(), ct);
        activity.Record(planId, "staff.removed", accountId.ToString());
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Hand the side to a co-leader. OWNER ONLY, as S03 says.
    /// </summary>
    public async Task TransferOwnershipAsync(Guid planId, Guid toAccountId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.Owner, ct);

        FactionStaff current = await db.FactionStaff
            .FirstAsync(s => s.FactionPlanId == planId && s.Role == StaffRole.Owner, ct);

        if (current.AccountId == toAccountId)
            throw new ApiProblemException(409, "alreadyOwner", "That person already leads this side.");

        FactionStaff next = await db.FactionStaff
            .FirstOrDefaultAsync(s => s.FactionPlanId == planId && s.AccountId == toAccountId, ct)
            ?? throw new ApiProblemException(404, "noSuchStaff",
                "Add them as a co-leader first, then hand the side over.");

        /* BOTH ROWS CHANGE TOGETHER. There is a unique index allowing one owner per plan, so doing
         * this in two saves would hit it halfway and leave the side with two owners or none. */
        current.Role = StaffRole.CoLeader;
        next.Role = StaffRole.Owner;
        // The old owner's Tracking send token goes at their next sign-in; the new owner makes their own (#1049).
        await SenderTokenService.QueueRevokeAsync(db, planId, current.AccountId, SenderTokenService.ReasonOwnerChanged, clock.GetUtcNow(), ct);
        await SendJobService.RebindScheduledAsync(db, planId, current.AccountId, next.AccountId, clock.GetUtcNow(), ct);

        activity.Record(planId, "staff.ownershipTransferred", toAccountId.ToString());
        await db.SaveChangesAsync(ct);
    }

    // ── Taking a side over (#1011, Q21) ───────────────────────────────────────────────────────

    /// <summary>
    /// A co-leader asks to take the side over.
    ///
    /// <para>S03: "A co-leader can ask to take over Raven. BARON is emailed; with no answer in 72
    /// hours, the co-leader becomes owner." Asking does not move anything. Silence does.</para>
    /// </summary>
    public async Task<TakeoverView> RequestTakeoverAsync(Guid planId, CancellationToken ct)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        if (role == PlanRole.Owner)
            throw new ApiProblemException(409, "alreadyOwner", "You already lead this side.");

        await SettleTakeoversAsync(planId, ct);
        DateTimeOffset now = clock.GetUtcNow();

        TakeoverRequest? open = await db.TakeoverRequests
            .FirstOrDefaultAsync(t => t.FactionPlanId == planId
                                      && t.DeclinedAt == null && t.CompletedAt == null && t.WithdrawnAt == null, ct);

        if (open is not null)
            throw new ApiProblemException(409, "alreadyAsked",
                open.RequestedByAccountId == me.AccountId
                    ? "You have already asked. The faction leader has until the date shown to answer."
                    : "Another co-leader has already asked to take this side over.");

        FactionStaff owner = await db.FactionStaff
            .FirstAsync(st => st.FactionPlanId == planId && st.Role == StaffRole.Owner, ct);

        TakeoverRequest request = new()
        {
            FactionPlanId = planId,
            RequestedByAccountId = me.AccountId,
            OwnerAccountId = owner.AccountId,
            RequestedAt = now,
            AutoApproveAt = now + TakeoverRequest.Window,
        };

        db.TakeoverRequests.Add(request);
        activity.Record(planId, "staff.takeoverRequested", me.AccountId.ToString());
        await db.SaveChangesAsync(ct);

        /* The owner is told. This is the whole protection: three days of silence hands the side
         * over, so the one email that starts the clock has to go. */
        string ownerEmail = await db.Accounts.Where(a => a.Id == owner.AccountId).Select(a => a.Email).FirstAsync(ct);
        string asker = await db.Accounts.Where(a => a.Id == me.AccountId)
            .Select(a => a.DisplayName ?? a.Email).FirstAsync(ct);
        string side = await db.FactionPlans.Where(p => p.Id == planId)
            .Select(p => p.ShortName ?? p.SideName).FirstAsync(ct);

        await notifications.EnqueueAsync(
            new TakeoverRequestedJob(ownerEmail, asker, side, request.AutoApproveAt), ct);

        return await TakeoverAsync(planId, ct);
    }

    /// <summary>The owner says no. That ends it, and the side does not move.</summary>
    public async Task<TakeoverView> DeclineTakeoverAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.Owner, ct);
        await SettleTakeoversAsync(planId, ct);

        TakeoverRequest request = await db.TakeoverRequests
            .FirstOrDefaultAsync(t => t.FactionPlanId == planId
                                      && t.DeclinedAt == null && t.CompletedAt == null && t.WithdrawnAt == null, ct)
            ?? throw new ApiProblemException(404, "noRequest", "Nobody has asked to take this side over.");

        request.DeclinedAt = clock.GetUtcNow();
        activity.Record(planId, "staff.takeoverDeclined", request.RequestedByAccountId.ToString());
        await db.SaveChangesAsync(ct);
        return await TakeoverAsync(planId, ct);
    }

    /// <summary>The co-leader changes their mind before it is decided.</summary>
    public async Task<TakeoverView> WithdrawTakeoverAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);

        TakeoverRequest request = await db.TakeoverRequests
            .FirstOrDefaultAsync(t => t.FactionPlanId == planId && t.RequestedByAccountId == me.AccountId
                                      && t.DeclinedAt == null && t.CompletedAt == null && t.WithdrawnAt == null, ct)
            ?? throw new ApiProblemException(404, "noRequest", "You have not asked to take this side over.");

        request.WithdrawnAt = clock.GetUtcNow();
        activity.Record(planId, "staff.takeoverWithdrawn", me.AccountId.ToString());
        await db.SaveChangesAsync(ct);
        return await TakeoverAsync(planId, ct);
    }

    /// <summary>What S03 shows about a request, for whoever is looking.</summary>
    public async Task<TakeoverView> TakeoverAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        await SettleTakeoversAsync(planId, ct);

        TakeoverRequest? open = await db.TakeoverRequests.AsNoTracking()
            .FirstOrDefaultAsync(t => t.FactionPlanId == planId
                                      && t.DeclinedAt == null && t.CompletedAt == null && t.WithdrawnAt == null, ct);

        if (open is null) return new TakeoverView(false, null, null, false);

        string asker = await db.Accounts.Where(a => a.Id == open.RequestedByAccountId)
            .Select(a => a.DisplayName ?? a.Email).FirstAsync(ct);

        return new TakeoverView(true, asker, open.AutoApproveAt, open.RequestedByAccountId == me.AccountId);
    }

    /// <summary>
    /// Hand the side to anybody whose 72 hours have run out.
    ///
    /// <para>Called at the top of every takeover path, rather than from a timer. The co-leader
    /// waiting is the person who looks, and the owner answering is the other, so the two people
    /// who care are exactly the two who settle it.</para>
    /// </summary>
    public async Task SettleTakeoversAsync(Guid planId, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();

        List<TakeoverRequest> due = await db.TakeoverRequests
            .Where(t => t.FactionPlanId == planId
                        && t.DeclinedAt == null && t.CompletedAt == null && t.WithdrawnAt == null
                        && t.AutoApproveAt <= now)
            .ToListAsync(ct);

        foreach (TakeoverRequest request in due)
        {
            FactionStaff? next = await db.FactionStaff
                .FirstOrDefaultAsync(st => st.FactionPlanId == planId
                                           && st.AccountId == request.RequestedByAccountId, ct);

            /* They may have been removed while the clock ran. The request simply ends: handing a
             * side to somebody who no longer leads it would be worse than doing nothing. */
            if (next is null)
            {
                request.WithdrawnAt = now;
                continue;
            }

            FactionStaff current = await db.FactionStaff
                .FirstAsync(st => st.FactionPlanId == planId && st.Role == StaffRole.Owner, ct);

            /* BOTH ROWS TOGETHER, as in TransferOwnershipAsync: a unique index allows one owner
             * per plan, so two saves would hit it halfway. */
            current.Role = StaffRole.CoLeader;
            next.Role = StaffRole.Owner;
            request.CompletedAt = now;
            // The scheduled send moves to a token of the new owner's own: the old one goes at their next sign-in (#1049).
            await SenderTokenService.QueueRevokeAsync(db, planId, current.AccountId, SenderTokenService.ReasonOwnerChanged, now, ct);
            await SendJobService.RebindScheduledAsync(db, planId, current.AccountId, next.AccountId, now, ct);

            activity.Record(planId, "staff.takeoverCompleted",
                $"{request.RequestedByAccountId} took over after 72 hours of silence");
        }

        if (due.Count > 0) await db.SaveChangesAsync(ct);
    }

    // ── Shared ────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The invitation this token opens, or a refusal.
    ///
    /// <para>ONE MESSAGE for every unusable link: unknown, answered, withdrawn, out of time. A
    /// caller holding a wrong token learns nothing about which it is.</para>
    /// </summary>
    private async Task<StaffInvite> OpenInviteAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new ApiProblemException(400, "noToken", "That link is not complete.");

        string hash = TokenCredential.Hash(token);
        StaffInvite? invite = await db.StaffInvites.FirstOrDefaultAsync(i => i.TokenHash == hash, ct);

        if (invite is null || !invite.IsOpen(clock.GetUtcNow()))
            throw new ApiProblemException(404, "inviteUnavailable", "That invitation link does not work any more.");

        return invite;
    }

    private static string? Normalize(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToLowerInvariant();
}

public sealed record StaffMember(
    Guid AccountId, string? DisplayName, string Email, string Role, bool EmailConfirmed, DateTimeOffset AddedAt);

public sealed record PendingInvite(Guid Id, string Email, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

public sealed record StaffView(string ShortName, IReadOnlyList<StaffMember> Staff, IReadOnlyList<PendingInvite> Invites);

/// <summary>No token here (#1225). <see cref="EmailSent"/> says whether the mail left.</summary>
public sealed record InviteMade(Guid Id, string Email, DateTimeOffset ExpiresAt, bool Resent, bool EmailSent);

public sealed record InvitePageView(
    string InvitedBy, string SideName, string ShortName, string EventName,
    DateOnly? StartsOn, DateOnly? EndsOn, string? FieldName, string Email, DateTimeOffset ExpiresAt);

public sealed record AcceptOutcome(Guid PlanId);

/// <summary>What S03 shows about a takeover (#1011).</summary>
public sealed record TakeoverView(bool IsOpen, string? RequestedBy, DateTimeOffset? AutoApproveAt, bool IsMine);
