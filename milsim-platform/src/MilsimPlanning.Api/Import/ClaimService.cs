using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Import;

/// <summary>
/// Taking a place on a roster with a claim link (#1000).
/// </summary>
public sealed class ClaimService(AppDbContext db, ConfirmedEmailGate gate, TimeProvider clock)
{
    /// <summary>
    /// Bind the signed-in account to the place that this token opens.
    ///
    /// <para>The #990 gate runs FIRST, before the token is even looked up. Claiming a place puts a
    /// real address on a roster a leader reads and sends mail to, so an unconfirmed account must not
    /// reach it. Checking the token first would also tell an unconfirmed caller whether a token is
    /// valid, which is a probe.</para>
    /// </summary>
    public async Task<ClaimOutcome> ClaimAsync(string token, CancellationToken ct)
    {
        Account account = await gate.RequireAsync(ct);

        if (string.IsNullOrWhiteSpace(token))
            throw new ApiProblemException(400, "noToken", "That link is not complete.");

        /* Looked up BY HASH. The token itself is never stored, so this is the only way to find the
         * place, and a database copy cannot be read for live links. */
        string hash = EventPlayerClaim.Hash(token);
        DateTimeOffset now = clock.GetUtcNow();

        EventPlayer? place = await db.EventPlayers
            .FirstOrDefaultAsync(p => p.ClaimTokenHash == hash, ct);

        /* ONE MESSAGE for every unusable link: unknown, already taken, revoked, expired. A caller
         * holding a wrong token learns nothing about which of those it is. */
        if (place is null || !place.CanBeClaimed(now))
            throw new ApiProblemException(404, "claimUnavailable", "That link does not work any more.");

        /* The address arrives here, from the account, and not from the import file. This is the
         * moment an unclaimed place becomes a player. */
        bool alreadyOnThisPlan = await db.EventPlayers.AnyAsync(
            p => p.FactionPlanId == place.FactionPlanId && p.Email == account.Email, ct);

        if (alreadyOnThisPlan)
        {
            /* The person is already on this side under their own address. Consuming the token
             * rather than failing: the place was meant for them, it is now redundant, and leaving a
             * live link lying around is worse than closing it. */
            place.ClaimRevokedAt = now;
            await db.SaveChangesAsync(ct);
            return new ClaimOutcome(place.FactionPlanId, AlreadyOnPlan: true);
        }

        place.Email = account.Email;
        place.AccountId = account.Id;
        place.ClaimedAt = now;   // who claimed it is AccountId, set above; a second column would drift
        /* THEY OPENED THEIR OWN LINK, so they are in at once. The leader sent that link to that
         * person, which is the check (#1002, C03b). */
        place.Status = RosterStatus.OnTheSide;

        await db.SaveChangesAsync(ct);
        return new ClaimOutcome(place.FactionPlanId, AlreadyOnPlan: false);
    }

    // ── Picking your name off the shared list (#1002, C03b) ───────────────────────────────────

    /// <summary>
    /// The open places on a side, by name only.
    ///
    /// <para>NAMES ONLY, and that is the design. The link may sit in a Facebook group, so the list
    /// must not show who has claimed already, their address, or anything else about the side. It
    /// is also for confirmed accounts only (M7).</para>
    /// </summary>
    public async Task<IReadOnlyList<OpenPlace>> OpenPlacesAsync(string slug, CancellationToken ct)
    {
        /* GATE FIRST, before the slug is looked up, so an unconfirmed caller learns nothing about
         * whether a slug exists. The list is pasted player names, and a link in a public group
         * must not hand them to a stranger (M7). */
        await gate.RequireAsync(ct);

        FactionPlan plan = await db.FactionPlans.FirstOrDefaultAsync(p => p.JoinSlug == slug, ct)
            ?? throw new ApiProblemException(404, "noSuchLink", "That link does not work.");

        DateTimeOffset now = clock.GetUtcNow();

        return await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == plan.Id && p.Email == null
                        && p.ClaimedAt == null && p.ClaimRevokedAt == null
                        && p.ClaimTokenExpiresAt > now)
            .OrderBy(p => p.Name)
            .Select(p => new OpenPlace(p.Id, p.Name))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Claim a place by picking your own name off the list.
    ///
    /// <para>This WAITS FOR A LEADER. Only the leader knows which name belongs to whom, so a
    /// stranger picking "Sam Patel" off a public list has to be checked. C03b: "a name picked from
    /// the list waits for you or a co-leader".</para>
    /// </summary>
    public async Task<ClaimOutcome> ClaimByNameAsync(string slug, Guid placeId, string? callsign, CancellationToken ct)
    {
        Account account = await gate.RequireAsync(ct);

        FactionPlan plan = await db.FactionPlans.FirstOrDefaultAsync(p => p.JoinSlug == slug, ct)
            ?? throw new ApiProblemException(404, "noSuchLink", "That link does not work.");

        DateTimeOffset now = clock.GetUtcNow();

        EventPlayer? place = await db.EventPlayers
            .FirstOrDefaultAsync(p => p.Id == placeId && p.FactionPlanId == plan.Id, ct);

        /* ONE MESSAGE for every unusable place, as with the token path. A caller must not learn
         * which names on a public list are already taken. */
        if (place is null || place.Email is not null || !place.CanBeClaimed(now))
            throw new ApiProblemException(404, "placeUnavailable", "That place is not open any more.");

        bool alreadyOnPlan = await db.EventPlayers
            .AnyAsync(p => p.FactionPlanId == plan.Id && p.Email == account.Email, ct);

        /* CHANGE NOTHING. The place list is public, so every place id is known. The first version
         * revoked the place for any caller already on the plan, which let one joined account close
         * every open place in a loop (#1226, M2). Only a person holding the place's own claim link
         * proves the place is theirs, and that path closes its own token. A request here proves
         * nothing about the place, so it must never change it. */
        if (alreadyOnPlan)
            return new ClaimOutcome(plan.Id, AlreadyOnPlan: true);

        place.Email = account.Email;
        place.AccountId = account.Id;
        if (!string.IsNullOrWhiteSpace(callsign)) place.Callsign = callsign.Trim();
        place.ClaimedAt = now;
        place.ClaimedByName = true;
        place.Status = RosterStatus.WaitingForApproval;

        await db.SaveChangesAsync(ct);
        return new ClaimOutcome(plan.Id, AlreadyOnPlan: false, NeedsApproval: true);
    }
}

/// <summary>An open place, as the join page offers it (#1002, C03b). A name, and nothing else.</summary>
public sealed record OpenPlace(Guid Id, string Name);

public sealed record ClaimOutcome(Guid FactionPlanId, bool AlreadyOnPlan, bool NeedsApproval = false);
