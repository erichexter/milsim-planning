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
///     and <see cref="MaxSendsPerDay"/> per day (plus the per-IP limiter on the route);
///   * a code allows <see cref="MaxAttempts"/> wrong tries, then it is dead and a new one is needed;
///     a new code retires every older one; codes are stored as HMAC-SHA256 and compared in constant time;
///   * at most <see cref="MaxWrongCodesPerDay"/> wrong codes a day, after which confirmation is locked
///     for <see cref="LockoutWindow"/>;
///
/// The daily limits are counted per ACCOUNT and per TARGET ADDRESS, and the second is the one that
/// matters (review M1). Tracking does not require a confirmed email, so an attacker can register a
/// victim's address there and then guess Planning's codes for it. Per-account limits alone would let
/// them make a fresh account whenever one locked, while the victim collected every code email. Counting
/// per address binds the limit to the thing being attacked rather than to the attacker's disposable
/// account.
///
/// Numbers are Wolf's (2026-12-06): 5 codes a day per address, and a lock after 10 wrong codes a day.
/// Before this there was no daily bound at all: 5 sends an hour and 5 tries per code is 25 guesses an
/// hour and up to 120 code emails a day to a victim, forever.
///   * API tokens (scripts, AI assistants) cannot send or verify: <see cref="InteractiveSessionRequiredException"/>.
/// </summary>
public sealed class EmailConfirmationService(
    AppDbContext db,
    ICurrentUser me,
    IEmailService email,
    IConfiguration config,
    TimeProvider clock,
    ConfirmedEmailGate gate,
    ILogger<EmailConfirmationService> log)
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);
    public const int MaxSendsPerHour = 5;
    public const int MaxAttempts = 5;

    /// <summary>Codes sent in a day, per account and per target address.</summary>
    public const int MaxSendsPerDay = 5;

    /// <summary>Wrong codes in a day, per account and per target address, before confirmation locks.</summary>
    public const int MaxWrongCodesPerDay = 10;

    /// <summary>How long the day-long counters look back, and how long a lock lasts.</summary>
    public static readonly TimeSpan LockoutWindow = TimeSpan.FromHours(24);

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

        // A daily cap as well as an hourly one, or the hourly limit simply resets 24 times a day and the
        // address collects up to 120 code emails (review M1).
        DateTimeOffset dayAgo = now - LockoutWindow;

        int sentToday = await db.EmailConfirmationCodes
            .CountAsync(c => c.AccountId == account.Id && c.CreatedAt > dayAgo, ct);
        int sentToAddressToday = await db.EmailConfirmationCodes
            .CountAsync(c => c.Email == account.Email && c.CreatedAt > dayAgo, ct);

        if (sentToday >= MaxSendsPerDay || sentToAddressToday >= MaxSendsPerDay)
        {
            // The message is the same either way: a caller must not be able to tell whose limit they hit,
            // or it reports whether somebody else is being sent codes for that address.
            throw new ApiProblemException(429, "tooManyCodesToday",
                "Too many codes for this address today. Try again tomorrow.", LockoutWindow);
        }

        // Someone guessing codes must not be able to clear their own lock by sending a new one.
        await RequireNotLockedAsync(account, now, ct);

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

    /// <summary>
    /// Checks a code and confirms the address.
    ///
    /// <paramref name="planId"/> is the plan the person is joining through, when they arrived by that
    /// plan's recruiting link; the web app knows it from the URL. Only that plan's matching rows are
    /// claimed, which keeps P02b's "On BARON's list: you are in" working. Rows on any OTHER plan are
    /// left for the person to accept or decline themselves (<see cref="PendingInvitationsAsync"/>).
    ///
    /// Confirming from Settings, with no plan context, claims nothing at all.
    ///
    /// This used to claim every matching row on every plan, which is how pasting a list of scraped
    /// addresses into a roster turned each person who later confirmed -- for some unrelated reason --
    /// into a recipient the pasting leader could then email (M0 review M2).
    /// </summary>
    public async Task<ConfirmationState> VerifyAsync(string? code, Guid? planId, CancellationToken ct)
    {
        if (me.IsApiToken) throw new InteractiveSessionRequiredException();
        Account account = await AccountAsync(ct);
        if (account.IsEmailConfirmed) return await StateAsync(ct);

        string digits = new((code ?? "").Where(char.IsAsciiDigit).ToArray());
        if (digits.Length != 6)
            throw new ApiProblemException(400, "badCode", "Enter the 6-digit code from the email.");

        DateTimeOffset now = clock.GetUtcNow();
        await RequireNotLockedAsync(account, now, ct);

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

        // Claim places on THIS plan only, and only when the person actually came in through it.
        // A row already bound to another account, or one this person previously declined, is left alone.
        if (planId is { } joining)
        {
            await db.EventPlayers
                .Where(p => p.FactionPlanId == joining
                            && p.Email == account.Email
                            && p.AccountId == null
                            && p.InvitationDeclinedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.AccountId, account.Id), ct);
        }

        await db.SaveChangesAsync(ct);
        return new ConfirmationState(true, account.Email, now, null, null);
    }

    /// <summary>
    /// Refuses when too many wrong codes have been tried in the last day, for this account OR for this
    /// address. Attempts are summed from the codes themselves, so no new column is needed; a confirmed
    /// code's own successful attempt is included, which can over-count by one on a path that a confirmed
    /// account never reaches.
    /// </summary>
    private async Task RequireNotLockedAsync(Account account, DateTimeOffset now, CancellationToken ct)
    {
        DateTimeOffset dayAgo = now - LockoutWindow;

        int wrongByAccount = await db.EmailConfirmationCodes
            .Where(c => c.AccountId == account.Id && c.CreatedAt > dayAgo)
            .SumAsync(c => c.Attempts, ct);
        int wrongForAddress = await db.EmailConfirmationCodes
            .Where(c => c.Email == account.Email && c.CreatedAt > dayAgo)
            .SumAsync(c => c.Attempts, ct);

        if (wrongByAccount < MaxWrongCodesPerDay && wrongForAddress < MaxWrongCodesPerDay) return;

        // The cool-down runs from the most recent try, so guessing again extends it rather than waiting
        // it out.
        DateTimeOffset? last = await db.EmailConfirmationCodes
            .Where(c => (c.AccountId == account.Id || c.Email == account.Email) && c.CreatedAt > dayAgo)
            .MaxAsync(c => (DateTimeOffset?)c.CreatedAt, ct);

        TimeSpan wait = last is null ? LockoutWindow : (last.Value + LockoutWindow) - now;
        if (wait < TimeSpan.Zero) wait = TimeSpan.Zero;

        throw new ApiProblemException(429, "confirmationLocked",
            "Too many wrong codes. Confirming this address is paused for a day.", wait);
    }

    /// <summary>
    /// Roster rows naming this person's confirmed address that nobody holds yet and they have not turned
    /// down. These are invitations, not memberships: the person is not on the plan and is not emailed
    /// until they accept.
    /// </summary>
    /// <summary>At most this many invitations are listed, and at most this many from any one sender.</summary>
    public const int MaxInvitationsShown = 25;
    public const int MaxInvitationsPerSender = 3;

    /// <summary>
    /// Roster rows naming this person's confirmed address that nobody holds yet and they have not turned
    /// down. These are invitations, not memberships: the person is not on the plan and is not emailed
    /// until they accept.
    ///
    /// A single sender can only fill <see cref="MaxInvitationsPerSender"/> places in the list, so
    /// somebody making plan after plan cannot bury a real invitation under their own. The total says how
    /// many there are in all, and "decline all from this sender" clears a flood in one action.
    /// </summary>
    public async Task<PendingInvitations> PendingInvitationsAsync(CancellationToken ct)
    {
        Account account = await AccountAsync(ct);
        if (!account.IsEmailConfirmed) return new PendingInvitations([], 0, 0);

        IQueryable<EventPlayer> mine = db.EventPlayers
            .Where(p => p.Email == account.Email && p.AccountId == null && p.InvitationDeclinedAt == null);

        int total = await mine.CountAsync(ct);

        // The per-sender limit is applied in the DATABASE, before any cut, by ranking each person's rows
        // within their sender. Reading a fixed number of rows first and thinning afterwards does not
        // work: one sender with a hundred plans fills the window, and a real invitation underneath it
        // never reaches the thinning at all (pre-release review, minor).
        var ranked = mine
            .Select(p => new
            {
                Row = p,
                SenderId = db.FactionStaff
                    .Where(st => st.FactionPlanId == p.FactionPlanId && st.Role == StaffRole.Owner)
                    .Select(st => (Guid?)st.AccountId)
                    .FirstOrDefault(),
            });

        List<PendingInvitation> all = await ranked
            .Select(x => new
            {
                x.Row,
                x.SenderId,
                Rank = ranked.Count(o => o.SenderId == x.SenderId
                                         && (o.Row.FactionPlan.StartsOn ?? DateOnly.MaxValue)
                                            < (x.Row.FactionPlan.StartsOn ?? DateOnly.MaxValue)),
            })
            .Where(x => x.Rank < MaxInvitationsPerSender)
            .Select(x => x.Row)
            .OrderBy(p => p.FactionPlan.StartsOn ?? DateOnly.MaxValue)
            .ThenBy(p => p.FactionPlan.EventName)
            .Take(MaxInvitationsShown)
            .Select(p => new PendingInvitation(
                p.Id,
                p.FactionPlanId,
                p.FactionPlan.EventName,
                p.FactionPlan.SideName,
                p.Name,
                // The display name, or "a leader". Never the address.
                db.FactionStaff
                    .Where(st => st.FactionPlanId == p.FactionPlanId && st.Role == StaffRole.Owner)
                    .Select(st => st.Account.DisplayName)
                    .FirstOrDefault() ?? "a leader",
                db.FactionStaff
                    .Where(st => st.FactionPlanId == p.FactionPlanId && st.Role == StaffRole.Owner)
                    .Select(st => (Guid?)st.AccountId)
                    .FirstOrDefault(),
                p.FactionPlan.StartsOn))
            .ToListAsync(ct);

        return new PendingInvitations(all, total, all.Count);
    }

    /// <summary>
    /// Turns down every pending invitation from one sender, for good. The way out of a flood: somebody
    /// who adds an address to plan after plan can be dismissed once instead of row by row.
    /// </summary>
    public async Task<int> DeclineAllFromAsync(Guid senderAccountId, CancellationToken ct)
    {
        Account account = await RequireConfirmedAsync(ct);
        DateTimeOffset now = clock.GetUtcNow();

        // Only rows naming THIS person's address, on plans that account owns.
        return await db.EventPlayers
            .Where(p => p.Email == account.Email
                        && p.AccountId == null
                        && p.InvitationDeclinedAt == null
                        && db.FactionStaff.Any(st => st.FactionPlanId == p.FactionPlanId
                                                     && st.Role == StaffRole.Owner
                                                     && st.AccountId == senderAccountId))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.InvitationDeclinedAt, now), ct);
    }

    /// <summary>Takes the place. Only a row naming this confirmed address, and only if nobody holds it.</summary>
    public async Task AcceptInvitationAsync(Guid eventPlayerId, CancellationToken ct)
    {
        Account account = await RequireConfirmedAsync(ct);

        int claimed = await db.EventPlayers
            .Where(p => p.Id == eventPlayerId
                        && p.Email == account.Email
                        && p.AccountId == null
                        && p.InvitationDeclinedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.AccountId, account.Id), ct);

        // One message for "no such row", "not yours" and "already taken": a caller must not be able to
        // probe for which roster rows exist.
        if (claimed == 0)
            throw new ApiProblemException(404, "noSuchInvitation", "That invitation is not open to you.");
    }

    /// <summary>
    /// Turns the place down, and keeps it turned down. Sticky on purpose: without that, the next
    /// confirmation would offer it again, and somebody who keeps pasting the address would keep asking.
    /// </summary>
    public async Task DeclineInvitationAsync(Guid eventPlayerId, CancellationToken ct)
    {
        Account account = await RequireConfirmedAsync(ct);
        DateTimeOffset now = clock.GetUtcNow();

        int declined = await db.EventPlayers
            .Where(p => p.Id == eventPlayerId && p.Email == account.Email && p.AccountId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.InvitationDeclinedAt, now), ct);

        if (declined == 0)
            throw new ApiProblemException(404, "noSuchInvitation", "That invitation is not open to you.");
    }

    /// <summary>
    /// Delegates to <see cref="ConfirmedEmailGate"/> rather than repeating it (#990). This was the
    /// only implementation, and it was private here -- so the claim paths M1a adds could not have
    /// used it. Two copies of a rule are one copy and one future bug.
    /// </summary>
    private Task<Account> RequireConfirmedAsync(CancellationToken ct) => gate.RequireAsync(ct);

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
