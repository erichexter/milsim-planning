using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Email;
using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Controllers;

public sealed record AccountDto(Guid Id, string Email, string? DisplayName, bool EmailConfirmed, DateTimeOffset? EmailConfirmedAt, DateTimeOffset CreatedAt, string Via);
public sealed record UpdateAccountRequest(string? DisplayName);
public sealed record VerifyCodeRequest(string? Code);

/// <summary>
/// The signed-in account (A02 name, S01 name and email) and Planning's email confirmation (Q18).
/// Email and password belong to the BLUFOR account in Tracking; Planning keeps only the name.
/// </summary>
[ApiController]
[Route("api/account")]
[Authorize]
public sealed class AccountController(AppDbContext db, ICurrentUser me, EmailConfirmationService confirmations) : ControllerBase
{
    [HttpGet]
    public async Task<AccountDto> Get(CancellationToken ct) => ToDto(await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == me.AccountId, ct));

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
        return ToDto(account);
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
    public Task<ConfirmationState> Verify(VerifyCodeRequest body, CancellationToken ct) => confirmations.VerifyAsync(body.Code, ct);

    private AccountDto ToDto(Data.Entities.Account a) =>
        new(a.Id, a.Email, a.DisplayName, a.IsEmailConfirmed, a.IsEmailConfirmed ? a.EmailConfirmedAt : null, a.CreatedAt, me.Via);
}
