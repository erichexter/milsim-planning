using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Files;

namespace MilsimPlanning.Api.Accounts;

/// <summary>What the S01 delete-account card shows: every side this account leads, and its fate.</summary>
public sealed record AccountDeletionPreview(IReadOnlyList<OwnedPlanFate> OwnedPlans);

/// <summary>
/// One side this account leads, and what happens to it when the account is deleted (board S01).
/// <paramref name="GoesTo"/> names the co-leader the side is handed to, already formatted as
/// "ATLAS (Jo Park)" or "Jo Park". It is null when no co-leader can take it, and the side is deleted.
/// </summary>
public sealed record OwnedPlanFate(Guid PlanId, string Side, string EventName, bool IsDraft, string? GoesTo);

/// <summary>
/// Deleting a BLUFOR account (#1012, board S01). The rule the board states: a side with a co-leader is
/// handed to the senior co-leader; a side with none goes with the account.
///
/// <para>Planning stores the name only; the email and password live in BLUFOR Tracking, so Tracking
/// deletes its own half. This service deletes the Planning side and, because Planning cannot see an
/// account Tracking removes, revokes every AI-assistant token here (#1015) in the same step.</para>
/// </summary>
public sealed class AccountDeletionService(AppDbContext db, ICurrentUser me, UploadSlotService slots)
{
    /// <summary>The owned-plan rows the delete card lists, newest side first.</summary>
    public async Task<AccountDeletionPreview> PreviewAsync(CancellationToken ct)
    {
        Guid accountId = me.AccountId;

        var owned = await db.FactionStaff
            .Where(s => s.AccountId == accountId && s.Role == StaffRole.Owner)
            .OrderByDescending(s => s.FactionPlan.CreatedAt)
            .Select(s => new
            {
                s.FactionPlanId,
                Side = s.FactionPlan.ShortName ?? s.FactionPlan.SideName,
                s.FactionPlan.EventName,
                s.FactionPlan.Status,
            })
            .ToListAsync(ct);

        var fates = new List<OwnedPlanFate>(owned.Count);
        foreach (var p in owned)
        {
            string? goesTo = await SeniorCoLeaderLabelAsync(p.FactionPlanId, ct);
            fates.Add(new OwnedPlanFate(p.FactionPlanId, p.Side, p.EventName, p.Status == PlanStatus.Draft, goesTo));
        }

        return new AccountDeletionPreview(fates);
    }

    /// <summary>
    /// Hand each owned side on, or delete it, then remove the account.
    ///
    /// <para>One transaction: a half-done deletion that moved one side and stranded the next would be
    /// worse than one that fails and is retried.</para>
    /// </summary>
    public async Task DeleteAsync(CancellationToken ct)
    {
        if (!await EraseAsync(me.AccountId, ct))
            throw new InvalidOperationException("The signed-in account has no Planning row.");
    }

    /// <summary>
    /// The same erase for any account id, with no signed-in user. <see cref="AccountDeletionPoller"/> calls
    /// it for an account deleted in BLUFOR Tracking (#1127). False, and no change, when Planning has no row
    /// for the account: the poller reads the same deletion more than once, so a second erase must be a no-op.
    /// </summary>
    public async Task<bool> EraseAsync(Guid accountId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        List<(Guid PlanId, IReadOnlyList<string> Held)> deletedPlans = [];

        Account? account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == accountId, ct);
        if (account is null) return false;
        List<FactionStaff> mine = await db.FactionStaff.Where(s => s.AccountId == accountId).ToListAsync(ct);

        foreach (FactionStaff owner in mine.Where(s => s.Role == StaffRole.Owner))
        {
            Guid planId = owner.FactionPlanId;

            FactionStaff? next = await db.FactionStaff
                .Where(s => s.FactionPlanId == planId && s.Role == StaffRole.CoLeader)
                .OrderBy(s => s.AddedAt)
                .FirstOrDefaultAsync(ct);

            if (next is not null)
            {
                /* BOTH ROWS TOGETHER, as in StaffService.TransferOwnershipAsync: a unique index allows
                 * one owner per plan, so two saves would hit it halfway. The departing owner's row is
                 * then removed, because the account is going. */
                owner.Role = StaffRole.CoLeader;
                next.Role = StaffRole.Owner;
                await db.SaveChangesAsync(ct);
                db.FactionStaff.Remove(owner);
            }
            else
            {
                /* No co-leader: nobody can take the side, so it goes with the account. The cascade
                 * removes the staff, roster, units, briefing, maps, radio and announcements with it. */
                FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == planId, ct);
                deletedPlans.Add((planId, await slots.KeysHeldByAsync(planId, ct)));
                await Plans.PlanErasure.RemoveLooseRowsAsync(db, planId, ct);
                db.FactionPlans.Remove(plan);
            }
        }

        // A co-leader on somebody else's side simply steps down.
        foreach (FactionStaff coLeader in mine.Where(s => s.Role == StaffRole.CoLeader))
            db.FactionStaff.Remove(coLeader);

        /* Fields (#1087) follow the same rule as sides: the senior staff member takes a field the
         * account owns, and a field with no other staff goes with the account. Its events stay,
         * with no field (FieldId is set null). */
        List<FieldStaff> fieldRows = await db.FieldStaff.Where(s => s.AccountId == accountId).ToListAsync(ct);
        foreach (FieldStaff row in fieldRows)
        {
            if (row.Role == FieldRole.Owner)
            {
                FieldStaff? heir = await db.FieldStaff
                    .Where(s => s.FieldId == row.FieldId && s.Role == FieldRole.Staff)
                    .OrderBy(s => s.AddedAt)
                    .FirstOrDefaultAsync(ct);
                if (heir is null)
                {
                    db.Fields.Remove(await db.Fields.FirstAsync(f => f.Id == row.FieldId, ct));
                    continue;
                }
                // Both rows in one save, for IX_FieldStaff_OneOwner, then the old row goes.
                row.Role = FieldRole.Staff;
                heir.Role = FieldRole.Owner;
                await db.SaveChangesAsync(ct);
            }
            db.FieldStaff.Remove(row);
        }

        /* Their roster rows on other leaders' plans stay, with the name the leader typed (Hex, 2026-12-08:
         * unlink and keep the name). Everything that identifies the person goes: the account link and the
         * email. A row with no email and no claim token cannot be claimed, so nobody can take the place by
         * accident, and the leader still sees the name on the roster. Rows on sides deleted above are gone
         * already, so this touches only sides that survive. */
        List<EventPlayer> claimed = await db.EventPlayers.Where(p => p.AccountId == accountId).ToListAsync(ct);
        HashSet<string> erasedAddresses = claimed.Where(p => p.Email != null).Select(p => p.Email!).ToHashSet();
        foreach (EventPlayer p in claimed)
        {
            p.AccountId = null;
            p.Email = null;
        }

        // Where this person approved a join, keep the approval but drop the pointer to the account.
        List<EventPlayer> approved = await db.EventPlayers.Where(p => p.ApprovedByAccountId == accountId).ToListAsync(ct);
        foreach (EventPlayer p in approved) p.ApprovedByAccountId = null;

        /* Mail records name the address, not the account, so match on the addresses just erased. The row
         * stays (a leader's send report still counts it) but the address is replaced. */
        if (erasedAddresses.Count > 0)
        {
            List<EmailDelivery> deliveries = await db.EmailDeliveries.Where(d => erasedAddresses.Contains(d.ToAddress)).ToListAsync(ct);
            foreach (EmailDelivery d in deliveries) d.ToAddress = "(erased)";
        }

        /* The assistant's call records for this account, including calls made on plans somebody else owns.
         * Deleting the plan removes the plan's own rows; this removes the rest. Pending confirmations go too. */
        db.McpToolCalls.RemoveRange(await db.McpToolCalls.Where(c => c.AccountId == accountId).ToListAsync(ct));
        db.McpConfirmations.RemoveRange(await db.McpConfirmations.Where(c => c.AccountId == accountId).ToListAsync(ct));

        /* Revoke every AI-assistant token (#1015). Planning cannot see an account Tracking deletes, so
         * this is the only place the tokens can be stopped. A call with one now finds no row and gets 401. */
        List<PersonalAccessToken> tokens = await db.PersonalAccessTokens.Where(t => t.AccountId == accountId).ToListAsync(ct);
        db.PersonalAccessTokens.RemoveRange(tokens);

        db.Accounts.Remove(account);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        // Files last, after the commit (#1252): a rolled-back delete must not lose its files, and the
        // disk is not part of the transaction. A leftover file is a leak; a missing one is data loss.
        foreach ((Guid planId, IReadOnlyList<string> held) in deletedPlans) await slots.DeletePlanFilesAsync(planId, held, ct);
        return true;
    }

    /// <summary>
    /// "ATLAS (Jo Park)" for the senior co-leader, or "Jo Park" with no callsign, or null when the side
    /// has no co-leader. The senior one is the earliest to join, which is deterministic and matches who
    /// the side would be handed to.
    /// </summary>
    private async Task<string?> SeniorCoLeaderLabelAsync(Guid planId, CancellationToken ct)
    {
        var coLeader = await db.FactionStaff
            .Where(s => s.FactionPlanId == planId && s.Role == StaffRole.CoLeader)
            .OrderBy(s => s.AddedAt)
            .Select(s => new { s.AccountId, s.Account.DisplayName, s.Account.Email })
            .FirstOrDefaultAsync(ct);

        if (coLeader is null) return null;

        string name = string.IsNullOrWhiteSpace(coLeader.DisplayName) ? coLeader.Email : coLeader.DisplayName;

        string? callsign = await db.EventPlayers
            .Where(p => p.FactionPlanId == planId && p.AccountId == coLeader.AccountId && p.Callsign != null)
            .Select(p => p.Callsign)
            .FirstOrDefaultAsync(ct);

        return callsign is null ? name : $"{callsign} ({name})";
    }
}
