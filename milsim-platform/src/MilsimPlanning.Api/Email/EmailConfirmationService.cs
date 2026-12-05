using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Email;

public sealed record ConfirmationState(bool Confirmed, string Email, DateTimeOffset? ConfirmedAt, DateTimeOffset? CodeSentAt, DateTimeOffset? CodeExpiresAt);

/// <summary>
/// Planning's own email confirmation (Q18, review 2 B2): a 6-digit code, sent with Resend, valid for
/// 15 minutes. Tracking's <c>REQUIRE_CONFIRMED_EMAIL</c> is off in production and a rostered email is
/// claimed by whoever registers it first, so nothing in Planning trusts an email until this passes.
///
/// Abuse limits (all server-side):
///   * the code goes only to the email Tracking reports for the signed-in account: a caller cannot name
///     an address;
///   * one send per <see cref="ResendCooldown"/>, at most <see cref="MaxSendsPerHour"/> per account per hour
///     (plus the per-IP limiter on the route);
///   * a code allows <see cref="MaxAttempts"/> wrong tries, then it is dead and a new one is needed;
///     a new code retires every older one; codes are stored as HMAC-SHA256 and compared in constant time;
///   * API tokens (scripts, AI assistants) cannot send or verify: <see cref="InteractiveSessionRequiredException"/>.
/// </summary>
public sealed class EmailConfirmationService(
    AppDbContext db,
    ICurrentUser me,
    IEmailService email,
    IConfiguration config,
    TimeProvider clock,
    ILogger<EmailConfirmationService> log)
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);
    public const int MaxSendsPerHour = 5;
    public const int MaxAttempts = 5;

    public async Task<ConfirmationState> StateAsync(CancellationToken ct)
    {
        Account account = await AccountAsync(ct);
        EmailConfirmationCode? live = await LiveCodeAsync(account, ct);
        return new ConfirmationState(account.IsEmailConfirmed, account.Email, account.IsEmailConfirmed ? account.EmailConfirmedAt : null,
            live?.CreatedAt, live?.ExpiresAt);
    }

    public async Task<ConfirmationState> SendCodeAsync(CancellationToken ct)
    {
        if (me.IsApiToken) throw new InteractiveSessionRequiredException();
        Account account = await AccountAsync(ct);
        if (account.IsEmailConfirmed) return await StateAsync(ct);

        DateTimeOffset now = clock.GetUtcNow();
        List<EmailConfirmationCode> recent = await db.EmailConfirmationCodes
            .Where(c => c.AccountId == account.Id && c.CreatedAt > now.AddHours(-1))
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);

        if (recent.Count > 0 && now - recent[0].CreatedAt < ResendCooldown)
        {
            TimeSpan wait = ResendCooldown - (now - recent[0].CreatedAt);
            throw new ApiProblemException(429, "tooSoon", "A code was just sent. Wait a minute before asking for another.", wait);
        }
        if (recent.Count >= MaxSendsPerHour)
        {
            TimeSpan wait = recent[^1].CreatedAt.AddHours(1) - now;
            throw new ApiProblemException(429, "tooManyCodes", "Too many codes this hour. Try again later.", wait);
        }

        // Retire every older code: only the newest one works.
        await db.EmailConfirmationCodes
            .Where(c => c.AccountId == account.Id && c.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ConsumedAt, now), ct);

        string code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var row = new EmailConfirmationCode
        {
            AccountId = account.Id,
            Email = account.Email,
            CodeHash = Hash(account.Id, account.Email, code),
            CreatedAt = now,
            ExpiresAt = now + CodeLifetime,
        };
        db.EmailConfirmationCodes.Add(row);
        await db.SaveChangesAsync(ct);

        string spaced = $"{code[..3]} {code[3..]}";
        try
        {
            await SendCodeEmailAsync(account.Email, spaced, ct);
        }
        catch (EmailSendException)
        {
            // Nothing reached the inbox: drop the code so the cooldown does not block a retry.
            await db.EmailConfirmationCodes.Where(c => c.Id == row.Id).ExecuteDeleteAsync(CancellationToken.None);
            throw;
        }
        log.LogInformation("Confirmation code sent for account {AccountId}", account.Id);

        return new ConfirmationState(false, account.Email, null, row.CreatedAt, row.ExpiresAt);
    }

    private Task SendCodeEmailAsync(string to, string spaced, CancellationToken ct) =>
        email.SendAsync(new OutgoingEmail(
            to,
            $"Your BLUFOR code: {spaced}",
            EmailHtml.Paragraphs("Confirm your email",
                $"Your BLUFOR Planning code is {spaced}.",
                "It works for 15 minutes. It proves this address is yours, so nobody else can take your place on a side.",
                "If you did not ask for it, ignore this email."),
            $"Your BLUFOR Planning code is {spaced}. It works for 15 minutes. If you did not ask for it, ignore this email."),
            ct);

    public async Task<ConfirmationState> VerifyAsync(string? code, CancellationToken ct)
    {
        if (me.IsApiToken) throw new InteractiveSessionRequiredException();
        Account account = await AccountAsync(ct);
        if (account.IsEmailConfirmed) return await StateAsync(ct);

        string digits = new((code ?? "").Where(char.IsAsciiDigit).ToArray());
        if (digits.Length != 6)
            throw new ApiProblemException(400, "badCode", "Enter the 6-digit code from the email.");

        DateTimeOffset now = clock.GetUtcNow();
        EmailConfirmationCode? row = await db.EmailConfirmationCodes
            .Where(c => c.AccountId == account.Id && c.ConsumedAt == null)
            .OrderByDescending(c => c.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (row is null || row.Email != account.Email)
            throw new ApiProblemException(400, "noCode", "Ask for a new code first.");
        if (row.ExpiresAt <= now)
            throw new ApiProblemException(400, "expired", "That code has expired. Send a new code.");

        // Count the try BEFORE comparing, atomically, so parallel guesses cannot exceed the limit.
        int counted = await db.EmailConfirmationCodes
            .Where(c => c.Id == row.Id && c.ConsumedAt == null && c.Attempts < MaxAttempts)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Attempts, c => c.Attempts + 1), ct);
        if (counted == 0)
            throw new ApiProblemException(400, "tooManyTries", "Too many wrong codes. Send a new code.");

        byte[] expected = Convert.FromHexString(row.CodeHash);
        byte[] actual = Convert.FromHexString(Hash(account.Id, account.Email, digits));
        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
            throw new ApiProblemException(400, "wrongCode", "That code is not right. Check the email and try again.");

        // Single use: only the request that flips ConsumedAt confirms.
        int consumed = await db.EmailConfirmationCodes
            .Where(c => c.Id == row.Id && c.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ConsumedAt, now), ct);
        if (consumed == 0)
            throw new ApiProblemException(400, "noCode", "Ask for a new code first.");

        account.EmailConfirmedAt = now;
        account.EmailConfirmedFor = account.Email;

        // Claim this address's places: roster rows with this email that no account holds yet (P02b
        // "On BARON's list: you are in"). A row already bound to another account is left alone.
        await db.EventPlayers
            .Where(p => p.Email == account.Email && p.AccountId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.AccountId, account.Id), ct);

        await db.SaveChangesAsync(ct);
        return new ConfirmationState(true, account.Email, now, null, null);
    }

    private async Task<Account> AccountAsync(CancellationToken ct) =>
        await db.Accounts.FirstOrDefaultAsync(a => a.Id == me.AccountId, ct)
        ?? throw new InvalidOperationException("The signed-in account has no Planning row.");

    private async Task<EmailConfirmationCode?> LiveCodeAsync(Account account, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        return await db.EmailConfirmationCodes
            .Where(c => c.AccountId == account.Id && c.ConsumedAt == null && c.ExpiresAt > now && c.Email == account.Email)
            .OrderByDescending(c => c.CreatedAt)
            .FirstOrDefaultAsync(ct);
    }

    private string Hash(Guid accountId, string address, string code)
    {
        byte[] key = HashKey(config);
        byte[] data = Encoding.UTF8.GetBytes($"{accountId:N}|{address.ToLowerInvariant()}|{code}");
        return Convert.ToHexString(HMACSHA256.HashData(key, data)).ToLowerInvariant();
    }

    private static byte[]? _devKey;

    /// <summary>
    /// <c>EmailCodes:HmacKey</c> (base64, 32+ bytes). Required outside Development (checked at startup);
    /// in Development a random per-process key is used.
    /// </summary>
    internal static byte[] HashKey(IConfiguration config)
    {
        string? configured = config["EmailCodes:HmacKey"];
        if (!string.IsNullOrWhiteSpace(configured)) return Convert.FromBase64String(configured);
        return _devKey ??= RandomNumberGenerator.GetBytes(32);
    }
}
