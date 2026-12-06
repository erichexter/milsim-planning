using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Staff;

/// <summary>
/// Co-leaders: inviting them, and the staff list on Faction settings (#1010, boards A05 and S03).
/// </summary>
public sealed class StaffService(
    AppDbContext db, IPlanAccess access, ConfirmedEmailGate gate, ICurrentUser me,
    IActivityLog activity, TimeProvider clock)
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
    /// Ask somebody to co-lead. Returns the token ONCE, for the link in the email.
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
            return new InviteMade(open.Id, address, token, open.ExpiresAt, Resent: true);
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

        return new InviteMade(invite.Id, address, token, invite.ExpiresAt, Resent: false);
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

        activity.Record(planId, "staff.ownershipTransferred", toAccountId.ToString());
        await db.SaveChangesAsync(ct);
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

/// <summary>The token appears here and nowhere else.</summary>
public sealed record InviteMade(Guid Id, string Email, string Token, DateTimeOffset ExpiresAt, bool Resent);

public sealed record InvitePageView(
    string InvitedBy, string SideName, string ShortName, string EventName,
    DateOnly? StartsOn, DateOnly? EndsOn, string? FieldName, string Email, DateTimeOffset ExpiresAt);

public sealed record AcceptOutcome(Guid PlanId);
