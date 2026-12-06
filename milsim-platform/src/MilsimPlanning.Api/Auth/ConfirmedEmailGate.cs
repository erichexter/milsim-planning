using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Auth;

/// <summary>
/// THE ONE CHECK that an account has confirmed its email, for every path that lets somebody claim
/// a place (#990).
///
/// <para>Why it exists as a service rather than a line of code in each handler. Tracking's
/// <c>REQUIRE_CONFIRMED_EMAIL</c> is off in production, so anyone can register any address — which
/// means the first person to register a rostered email could otherwise claim that rostered player's
/// place. The defence is that Planning confirms the address itself with a 6-digit code, and no
/// claim path accepts an unconfirmed account.</para>
///
/// <para>That defence is only as good as its least careful caller. The check lived inside
/// <c>EmailConfirmationService</c> as a private method, reachable only by that class's own
/// invitation methods; the claim paths that M1a adds (#1002 pasted rows, #1005 link joins,
/// #1010 co-leader invites) live elsewhere and could not have called it even if someone
/// remembered to. A rule enforced in three hand-written places is a rule that will be enforced in
/// two of them.</para>
///
/// <para><b>Confirmed means confirmed FOR THE CURRENT ADDRESS.</b> <see cref="Account.IsEmailConfirmed"/>
/// requires <c>EmailConfirmedFor</c> to equal the account's email, so confirming
/// <c>a@example.com</c> and then changing the Tracking address to <c>b@example.com</c> does not
/// carry the confirmation across. That is the whole attack this guards against, read backwards.</para>
/// </summary>
public sealed class ConfirmedEmailGate(AppDbContext db, ICurrentUser me)
{
    /// <summary>
    /// The account, if it may claim. Throws rather than returning false, so a caller that forgets
    /// to check the result still fails closed.
    /// </summary>
    /// <exception cref="InteractiveSessionRequiredException">
    /// An API token is asking. Claiming a place is a person's decision about their own identity;
    /// a script or an assistant holding a token must not make it on their behalf.
    /// </exception>
    /// <exception cref="ApiProblemException">403, the email is not confirmed.</exception>
    public async Task<Account> RequireAsync(CancellationToken ct)
    {
        if (me.IsApiToken) throw new InteractiveSessionRequiredException();

        Account account = await AccountAsync(ct);
        if (!account.IsEmailConfirmed)
            throw new ApiProblemException(403, "emailNotConfirmed", "Confirm your email address first.");

        return account;
    }

    /// <summary>
    /// Whether this account may claim, without throwing — for deciding what to SHOW, never for
    /// deciding what to allow. Anything that grants a place calls <see cref="RequireAsync"/>.
    /// </summary>
    public async Task<bool> IsConfirmedAsync(CancellationToken ct) =>
        !me.IsApiToken && (await AccountAsync(ct)).IsEmailConfirmed;

    private async Task<Account> AccountAsync(CancellationToken ct) =>
        await db.Accounts.FirstOrDefaultAsync(a => a.Id == me.AccountId, ct)
        ?? throw new InvalidOperationException("The signed-in account has no Planning row.");
}
