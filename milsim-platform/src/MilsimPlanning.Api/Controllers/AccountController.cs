using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Accounts;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Email;
using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Controllers;

public sealed record AccountDto(Guid Id, string Email, string? DisplayName, bool EmailConfirmed, DateTimeOffset? EmailConfirmedAt, DateTimeOffset CreatedAt, string Via, bool HasAnyPlan = false);
public sealed record UpdateAccountRequest(string? DisplayName);
/// <summary>
/// <paramref name="PlanId"/> is the plan the person is joining through, when they followed that plan's
/// recruiting link. Only that plan's rows are claimed on confirmation; rows on other plans become
/// invitations they accept or decline themselves (M0 review M2). Absent means "claim nothing", which is
/// what confirming from Settings does.
/// </summary>
public sealed record VerifyCodeRequest(string? Code, Guid? PlanId = null);

/// <summary>
/// The signed-in account (A02 name, S01 name and email) and Planning's email confirmation (Q18).
/// Email and password belong to the BLUFOR account in Tracking; Planning keeps only the name.
/// </summary>
[ApiController]
[Route("api/account")]
[Authorize]
public sealed class AccountController(AppDbContext db, ICurrentUser me, EmailConfirmationService confirmations, AccountDeletionService deletion, MilsimPlanning.Api.Plans.FactionPlanService plans, AccountBillingService billing, MilsimPlanning.Api.Send.SenderTokenService senderTokens) : ControllerBase
{
    /// <summary>
    /// The account, and the moment Planning learns the person has opened it: their next interactive
    /// sign-in. That is when a Tracking send token waiting to be revoked (the game ended, the side changed
    /// hands) is revoked for real, because only now does Planning hold their session, which is what
    /// Tracking demands (#1049). It is best effort and quiet: it never changes this answer.
    /// </summary>
    [HttpGet]
    public async Task<AccountDto> Get(CancellationToken ct)
    {
        try { await senderTokens.RevokePendingAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { /* the page that asked must not fail for this; the token stays queued */ }
        return ToDto(await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == me.AccountId, ct), await plans.HasAnyPlanAsync(me.AccountId, ct));
    }

    /// <summary>
    /// S01's delete-account card: every side this account leads, and what happens to it on delete. A
    /// side with a co-leader is handed on; a side with none is deleted.
    /// </summary>
    [HttpGet("deletion")]
    public Task<AccountDeletionPreview> DeletionPreview(CancellationToken ct) => deletion.PreviewAsync(ct);

    /// <summary>S02's "This year" tiles: real counts from the person's own sides. Beta is free.</summary>
    [HttpGet("billing")]
    public Task<AccountBillingView> Billing(CancellationToken ct) => billing.GetAsync(ct);

    /// <summary>
    /// Delete the account (S01). Interactive sessions only: an AI assistant cannot delete the person's
    /// account (the token gate refuses a token here before this runs). Hands owned sides to staff or
    /// deletes them, revokes every AI-assistant token, then removes the Planning account.
    /// </summary>
    [HttpDelete]
    public async Task<IActionResult> Delete(CancellationToken ct)
    {
        await deletion.DeleteAsync(ct);
        return NoContent();
    }

    [HttpPut]
    public async Task<AccountDto> Update(UpdateAccountRequest body, CancellationToken ct)
    {
        string name = (body.DisplayName ?? "").Trim();
        if (name.Length == 0) throw new ApiProblemException(400, "nameBlank", "Enter your name.");
        if (name.Length > 100) throw new ApiProblemException(400, "nameTooLong", "A name can be at most 100 characters.");
        if (name.Any(char.IsControl)) throw new ApiProblemException(400, "nameInvalid", "The name has characters we cannot show.");
        var account = await db.Accounts.FirstAsync(a => a.Id == me.AccountId, ct);
        account.DisplayName = name;
        await db.SaveChangesAsync(ct);
        return ToDto(account, await plans.HasAnyPlanAsync(me.AccountId, ct));
    }

    [HttpGet("email-confirmation")]
    public Task<ConfirmationState> ConfirmationState(CancellationToken ct) => confirmations.StateAsync(ct);

    /// <summary>Sends a new 6-digit code to the account's email. Interactive sessions only.</summary>
    [HttpPost("email-confirmation")]
    [EnableRateLimiting(RateLimits.EmailCode)]
    public Task<ConfirmationState> SendCode(CancellationToken ct) => confirmations.SendCodeAsync(ct);

    /// <summary>Checks a code. Interactive sessions only: an AI assistant cannot confirm its own email.</summary>
    [HttpPost("email-confirmation/verify")]
    [EnableRateLimiting(RateLimits.EmailCode)]
    public Task<ConfirmationState> Verify(VerifyCodeRequest body, CancellationToken ct) =>
        confirmations.VerifyAsync(body.Code, body.PlanId, ct);

    /// <summary>
    /// Roster rows naming this confirmed address that nobody holds yet. Invitations, not memberships:
    /// the person is not on the plan and is not emailed until they accept (M0 review M2).
    /// </summary>
    [HttpGet("invitations")]
    public Task<PendingInvitations> Invitations(CancellationToken ct) =>
        confirmations.PendingInvitationsAsync(ct);

    /// <summary>
    /// Turns down every pending invitation from one leader, for good. The way out of a flood: somebody
    /// who pastes an address into plan after plan is dismissed once rather than row by row.
    /// </summary>
    [HttpPost("invitations/decline-all-from/{senderAccountId:guid}")]
    public async Task<IActionResult> DeclineAllFrom(Guid senderAccountId, CancellationToken ct)
    {
        int declined = await confirmations.DeclineAllFromAsync(senderAccountId, ct);
        return Ok(new { declined });
    }

    /// <summary>Takes the place on that plan.</summary>
    [HttpPost("invitations/{eventPlayerId:guid}/accept")]
    public async Task<IActionResult> AcceptInvitation(Guid eventPlayerId, CancellationToken ct)
    {
        await confirmations.AcceptInvitationAsync(eventPlayerId, ct);
        return NoContent();
    }

    /// <summary>Turns it down, for good: a declined row is never offered or claimed again.</summary>
    [HttpPost("invitations/{eventPlayerId:guid}/decline")]
    public async Task<IActionResult> DeclineInvitation(Guid eventPlayerId, CancellationToken ct)
    {
        await confirmations.DeclineInvitationAsync(eventPlayerId, ct);
        return NoContent();
    }

    private AccountDto ToDto(Data.Entities.Account a, bool hasAnyPlan) =>
        new(a.Id, a.Email, a.DisplayName, a.IsEmailConfirmed, a.IsEmailConfirmed ? a.EmailConfirmedAt : null, a.CreatedAt, me.Via, hasAnyPlan);
}
