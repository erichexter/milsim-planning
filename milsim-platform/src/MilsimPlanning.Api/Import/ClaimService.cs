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

        await db.SaveChangesAsync(ct);
        return new ClaimOutcome(place.FactionPlanId, AlreadyOnPlan: false);
    }
}

public sealed record ClaimOutcome(Guid FactionPlanId, bool AlreadyOnPlan);
