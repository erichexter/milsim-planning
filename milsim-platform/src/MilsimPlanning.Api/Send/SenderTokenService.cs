using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Plans;
using Npgsql;

namespace MilsimPlanning.Api.Send;

/// <summary>
/// What the browser may know about the sender's token: that it exists, what it is called, and the hint
/// Tracking shows. Never the token. <c>State</c>: <c>none</c>, <c>ready</c>, <c>revokePending</c> (it goes
/// at the sender's next sign-in) or <c>lost</c> (it cannot be opened: the key ring changed).
/// </summary>
public sealed record SenderTokenStatus(bool HasToken, string State, string? Name, string? Hint, DateTimeOffset? CreatedAt);

/// <summary>
/// The sender's Tracking API token (#1049): make it, keep it sealed, hand it to the send job, and revoke it.
///
/// <para>BUILD-PLAN 3.1 step 7. A scheduled send, and its retries, run with nobody signed in, so the
/// sender's own Tracking token is made when they schedule or make the first send. It is the
/// SENDER'S: Tracking makes a token's owner the game's owner. Staff only (owner or co-leader), and only
/// for oneself: every method here reads or changes the caller's own row and nobody else's.</para>
///
/// <para><b>THE TOKEN LEAVES THIS CLASS IN ONE PLACE</b>: <see cref="OpenAsync"/>, for the send job, as a
/// <see cref="TrackingToken"/> (prints as "[Tracking token]"). It is not in a response, a log line, the
/// activity log or an exception message; the tests read each of those for it.</para>
///
/// <para><b>INTERACTIVE ONLY.</b> A token that could make tokens could outlive its own revocation, and
/// Tracking itself refuses token management to an API token. So making and revoking need the sender's
/// session, and they use the session's own bearer.</para>
/// </summary>
public sealed class SenderTokenService(
    AppDbContext db, IPlanAccess access, ICurrentUser me, IHttpContextAccessor http, ITrackingApi tracking,
    SenderTokenProtector protector, IActivityLog activity, TimeProvider clock, ILogger<SenderTokenService> log)
{
    /// <summary>Tracking's limit on active tokens for one account (<c>ApiTokens.MaxActivePerUser</c>).</summary>
    public const int TrackingTokenLimit = 50;

    public const string Prefix = "BLUFOR Planning: ";

    public const string ReasonGameEnded = "gameEnded", ReasonOwnerChanged = "ownerChanged", ReasonStaffRemoved = "staffRemoved",
        ReasonLost = "lost", ReasonReplaced = "replaced";

    // ── What the sender sees ─────────────────────────────────────────────────────────────────────

    public async Task<SenderTokenStatus> StatusAsync(Guid planId, CancellationToken ct)
    {
        RequireSession();
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        return ToStatus(await ActiveAsync(planId, me.AccountId, tracked: false, ct));
    }

    /// <summary>
    /// Makes the sender's token for this plan if they have none. A second call changes nothing and
    /// makes no second token: every token made here counts against Tracking's 50.
    /// </summary>
    public async Task<SenderTokenStatus> EnsureAsync(Guid planId, CancellationToken ct)
    {
        TrackingToken session = RequireSession();
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        protector.EnsureReady();

        SenderToken? current = await ActiveAsync(planId, me.AccountId, tracked: true, ct);
        if (current is not null)
        {
            if (current.RevokeRequestedAt is null && protector.Open(planId, me.AccountId, current.Cipher) is not null)
                return ToStatus(current);

            /* A token waiting to be revoked, or one that cannot be opened, is not one to send with. The
             * sender is here in a session, which is exactly what revoking needs: do it now, then make a
             * new one. (A token that cannot be opened is revoked by its id; the secret is not needed.) */
            await RevokeRowAsync(session, current, current.RevokeRequestedAt is null ? ReasonLost : (current.RevokeReason ?? ReasonReplaced), ct);
        }

        // One call to find out whether Tracking would refuse, so the sender is told in words and no half-made state exists.
        IReadOnlyList<TrackingApiTokenInfo> existing = await Guarded(() => tracking.ListApiTokensAsync(session, ct));
        if (existing.Count(t => t.RevokedAt is null) >= TrackingTokenLimit) throw TokenLimit();

        (string side, string game) = await NamesAsync(planId, ct);
        string name = TokenName(side, game);
        TrackingApiTokenMade made;
        try
        {
            made = await Guarded(() => tracking.CreateApiTokenAsync(session, name, "write", ct));
        }
        catch (TrackingApiException ex) when (ex.Reason == "tokenLimit")
        {
            throw TokenLimit();
        }

        /* FROM HERE A TOKEN EXISTS IN TRACKING THAT NOTHING ELSE KNOWS ABOUT. If anything below fails, it
         * is revoked before the error goes on: a failed send setup must not leave a live write token
         * behind, and each one that did would use up a place of the 50. */
        try
        {
            var row = new SenderToken
            {
                FactionPlanId = planId,
                AccountId = me.AccountId,
                TrackingTokenId = made.Id,
                Name = made.Name,
                Hint = made.Hint,
                Cipher = protector.Seal(planId, me.AccountId, made.Token),
                CreatedAt = clock.GetUtcNow(),
            };
            db.SenderTokens.Add(row);
            activity.Record(planId, "send.tokenMade", made.Name);
            await db.SaveChangesAsync(ct);
            return ToStatus(row);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two requests from the same sender made a token at once. The other one won; this one's is surplus.
            await ReleaseSurplusAsync(session, made.Id);
            db.ChangeTracker.Clear();
            return ToStatus(await ActiveAsync(planId, me.AccountId, tracked: false, ct));
        }
        catch
        {
            await ReleaseSurplusAsync(session, made.Id);
            throw;
        }
    }

    /// <summary>
    /// Revokes the caller's own token for this plan now. They are in a session, which is what Tracking
    /// needs. Nothing to revoke is not an error.
    /// </summary>
    public async Task<SenderTokenStatus> RevokeMineAsync(Guid planId, CancellationToken ct)
    {
        TrackingToken session = RequireSession();
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        SenderToken? row = await ActiveAsync(planId, me.AccountId, tracked: true, ct);
        if (row is not null) await RevokeRowAsync(session, row, ReasonReplaced, ct);
        return ToStatus(null);
    }

    // ── What the send job uses ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// The sender's token, for the send job (#1051), or null when they have none, it is waiting to be
    /// revoked, or it cannot be opened. This is server-side only: no route returns it. It checks nobody's
    /// access, because it has no caller; the job says which sender it runs for.
    /// </summary>
    public async Task<TrackingToken?> OpenAsync(Guid planId, Guid senderAccountId, CancellationToken ct)
    {
        SenderToken? row = await db.SenderTokens.AsNoTracking()
            .FirstOrDefaultAsync(t => t.FactionPlanId == planId && t.AccountId == senderAccountId && t.RevokedAt == null, ct);
        if (row is null || row.RevokeRequestedAt is not null) return null;
        TrackingToken? token = protector.Open(planId, senderAccountId, row.Cipher);
        if (token is null)
            log.LogWarning("The send token for plan {PlanId} could not be opened. The key ring has changed; the sender must make a new one.", planId);
        return token;
    }

    // ── Revoking later ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Marks the live tokens of a plan (of one sender, or of everybody) to be revoked at their owners'
    /// next sign-in. It changes tracked rows and does NOT save, so a caller can make it part of the
    /// same save as the change that caused it (an owner changing, for example).
    /// </summary>
    public static async Task QueueRevokeAsync(AppDbContext db, Guid planId, Guid? senderAccountId, string reason, DateTimeOffset now, CancellationToken ct)
    {
        IQueryable<SenderToken> live = db.SenderTokens.Where(t => t.FactionPlanId == planId && t.RevokedAt == null && t.RevokeRequestedAt == null);
        if (senderAccountId is { } id) live = live.Where(t => t.AccountId == id);
        foreach (SenderToken t in await live.ToListAsync(ct))
        {
            t.RevokeRequestedAt = now;
            t.RevokeReason = reason;
        }
    }

    /// <summary>The same, saved: for when the game ends and nothing else changes with it.</summary>
    public async Task QueueRevokeAsync(Guid planId, string reason, CancellationToken ct)
    {
        await QueueRevokeAsync(db, planId, null, reason, clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Revokes every token of the CALLER that is waiting. Called when they open Planning (the account
    /// load), which is their next interactive sign-in: that is the first moment Planning holds the one
    /// thing Tracking needs to revoke, their own session. Best effort and quiet: a failure leaves the
    /// token queued for the next time, and no failure may stop the page that asked.
    /// </summary>
    public async Task<int> RevokePendingAsync(CancellationToken ct)
    {
        if (me.IsApiToken || SessionOrNull() is not { } session) return 0;

        await QueueEndedGamesAsync(ct);

        List<SenderToken> pending = await db.SenderTokens
            .Where(t => t.AccountId == me.AccountId && t.RevokedAt == null && t.RevokeRequestedAt != null)
            .ToListAsync(ct);
        int done = 0;
        foreach (SenderToken row in pending)
        {
            try
            {
                await RevokeRowAsync(session, row, row.RevokeReason ?? ReasonReplaced, ct);
                done++;
            }
            catch (Exception ex) when (ex is TrackingUnavailableException or ApiProblemException or TrackingApiException)
            {
                // The token id is not a secret; the token never reaches a log.
                log.LogWarning("Could not revoke the send token {TrackingTokenId} for plan {PlanId} yet; it stays queued.", row.TrackingTokenId, row.FactionPlanId);
                if (ex is ApiProblemException { Status: 401 }) break;   // the session is not good: the rest would fail the same way
            }
        }
        return done;
    }

    /// <summary>
    /// Queues a revoke for each live token of the CALLER whose game is over, however it ended (#1273).
    /// The withdraw route queues its own. A side that plays, ends in Tracking and is never withdrawn
    /// would otherwise keep a write token for the leader's whole Tracking account, with no expiry.
    ///
    /// <para>"Over" means the plan is marked Ended, or its end date is before today in the plan's own
    /// time zone. The end day itself still counts as a game day: the send job may run on it. An unknown
    /// time zone falls back to UTC, so a bad value never stops the sweep.</para>
    /// </summary>
    private async Task QueueEndedGamesAsync(CancellationToken ct)
    {
        var live = await db.SenderTokens
            .Where(t => t.AccountId == me.AccountId && t.RevokedAt == null && t.RevokeRequestedAt == null)
            .Select(t => new { Row = t, t.FactionPlan.Status, t.FactionPlan.EndsOn, t.FactionPlan.TimeZone })
            .ToListAsync(ct);
        DateTimeOffset now = clock.GetUtcNow();
        bool any = false;
        foreach (var t in live)
        {
            if (t.Status != PlanStatus.Ended && !(t.EndsOn is { } ends && ends < LocalToday(t.TimeZone, now))) continue;
            t.Row.RevokeRequestedAt = now;
            t.Row.RevokeReason = ReasonGameEnded;
            any = true;
        }
        if (any) await db.SaveChangesAsync(ct);
    }

    private static DateOnly LocalToday(string? zoneId, DateTimeOffset now)
    {
        TimeZoneInfo zone = TimeZoneInfo.Utc;
        if (!string.IsNullOrWhiteSpace(zoneId))
        {
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        }
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
    }

    // ── Plumbing ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>Revokes in Tracking (a token already gone is done), then clears the sealed token and marks the row.</summary>
    private async Task RevokeRowAsync(TrackingToken session, SenderToken row, string reason, CancellationToken ct)
    {
        try
        {
            await Guarded(() => tracking.RevokeApiTokenAsync(session, row.TrackingTokenId, ct));
        }
        catch (TrackingApiException ex) when (ex.Status == 404)
        {
            // Revoked in Tracking already (the sender did it in Settings): nothing left to revoke.
        }
        row.Cipher = "";
        row.RevokedAt = clock.GetUtcNow();
        row.RevokeReason = reason;
        activity.Record(row.FactionPlanId, "send.tokenRevoked", row.Name);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Best effort, for a token made a moment ago that nothing uses. Failure is logged without the token.</summary>
    private async Task ReleaseSurplusAsync(TrackingToken session, Guid tokenId)
    {
        try { await tracking.RevokeApiTokenAsync(session, tokenId, CancellationToken.None); }
        catch (Exception ex) when (ex is TrackingUnavailableException or TrackingApiException)
        {
            log.LogWarning("A surplus Tracking token {TrackingTokenId} could not be revoked. Revoke it in Tracking's Settings.", tokenId);
        }
    }

    private Task<SenderToken?> ActiveAsync(Guid planId, Guid accountId, bool tracked, CancellationToken ct)
    {
        IQueryable<SenderToken> q = tracked ? db.SenderTokens : db.SenderTokens.AsNoTracking();
        return q.FirstOrDefaultAsync(t => t.FactionPlanId == planId && t.AccountId == accountId && t.RevokedAt == null, ct);
    }

    private SenderTokenStatus ToStatus(SenderToken? row)
    {
        if (row is null) return new SenderTokenStatus(false, "none", null, null, null);
        string state = row.RevokeRequestedAt is not null ? "revokePending"
            : protector.Open(row.FactionPlanId, row.AccountId, row.Cipher) is null ? "lost" : "ready";
        return new SenderTokenStatus(true, state, row.Name, row.Hint, row.CreatedAt);
    }

    private async Task<(string Side, string Game)> NamesAsync(Guid planId, CancellationToken ct)
    {
        var p = await db.FactionPlans.AsNoTracking().Where(x => x.Id == planId).Select(x => new { x.SideName, x.EventName }).FirstAsync(ct);
        return (p.SideName, p.EventName);
    }

    /// <summary>
    /// "BLUFOR Planning: &lt;side&gt; · &lt;event&gt;" in at most 100 characters (Tracking's limit). A name that is too
    /// long is shortened with an ellipsis, side first kept to 40, so a long event name never fails the mint.
    /// </summary>
    public static string TokenName(string side, string game)
    {
        const int max = TrackingCaps.TokenNameMax;
        string s = Shorten(side.Trim(), 40), g = game.Trim();
        string name = $"{Prefix}{s} · {g}";
        return name.Length <= max ? name : $"{Prefix}{s} · {Shorten(g, max - Prefix.Length - s.Length - 3)}";
    }

    private static string Shorten(string value, int max) => value.Length <= max ? value : value[..Math.Max(0, max - 1)].TrimEnd() + "…";

    private static ApiProblemException TokenLimit() => new(409, "trackingTokenLimit",
        $"You already have {TrackingTokenLimit} API tokens in BLUFOR Tracking. Open Tracking, go to Settings, then API tokens, and revoke the ones you no longer use. Then try again.");

    /// <summary>Tracking's refusals as Planning's own: a clear message and a status, never an unhandled exception.</summary>
    private static async Task<T> Guarded<T>(Func<Task<T>> call)
    {
        try { return await call(); }
        catch (TrackingApiException ex) when (ex.Status == 401)
        {
            throw new ApiProblemException(401, "trackingSessionExpired", "Your BLUFOR sign-in has run out. Sign in again, then try again.");
        }
    }

    private static async Task Guarded(Func<Task> call)
    {
        try { await call(); }
        catch (TrackingApiException ex) when (ex.Status == 401)
        {
            throw new ApiProblemException(401, "trackingSessionExpired", "Your BLUFOR sign-in has run out. Sign in again, then try again.");
        }
    }

    /// <summary>The caller's own session bearer, or a refusal for an API token. Making and revoking tokens is a person's job.</summary>
    public TrackingToken RequireSession()
    {
        if (me.IsApiToken) throw new InteractiveSessionRequiredException();
        return SessionOrNull() ?? throw new InteractiveSessionRequiredException();
    }

    private TrackingToken? SessionOrNull()
    {
        string? header = http.HttpContext?.Request.Headers.Authorization;
        return AuthenticationHeaderValue.TryParse(header, out AuthenticationHeaderValue? h)
               && string.Equals(h.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(h.Parameter)
            ? new TrackingToken(h.Parameter)
            : null;
    }
}
