using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Auth;

/// <summary>
/// The only way into the Planning API: a BLUFOR Tracking token (BUILD-PLAN 3.1).
///
/// The browser sends <c>Authorization: Bearer &lt;fc_token&gt;</c>, the same token Tracking web keeps in
/// same-origin localStorage. An AI assistant sends a Tracking personal API token (<c>bft_…</c>). Either
/// way Planning asks Tracking <c>GET /me</c> and caches the answer for 60 seconds, keyed by a SHA-256 of
/// the token (never the token itself). A token Tracking refuses is a 401 here too, so a deleted Tracking
/// account stops working in Planning within the cache lifetime. If Tracking cannot answer, the request
/// fails with 503 (see <see cref="TrackingUnavailableException"/>), not 401, so a Tracking restart does
/// not sign anyone out.
///
/// No cookies are read or written anywhere, so there is no ambient credential for CSRF to ride on.
/// </summary>
public sealed class TrackingAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    ITrackingClient tracking,
    IMemoryCache cache,
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IConfiguration config)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "BluforTracking";
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(60);
    /// <summary>Refusals are cached briefly so a client retrying a dead token does not hammer Tracking.</summary>
    public static readonly TimeSpan RefusalCacheLifetime = TimeSpan.FromSeconds(5);
    /// <summary>The Account row's LastSeenAt is written at most this often per account.</summary>
    public static readonly TimeSpan SeenResolution = TimeSpan.FromMinutes(5);

    private const int MaxTokenLength = 4096;
    /// <summary>Refused tokens one client IP may present per minute before Planning stops asking Tracking.</summary>
    public const int MaxRefusalsPerMinute = 60;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? header = Request.Headers.Authorization.FirstOrDefault();
        if (string.IsNullOrEmpty(header) || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        string token = header["Bearer ".Length..].Trim();
        if (token.Length == 0 || token.Length > MaxTokenLength)
            return AuthenticateResult.Fail("Malformed bearer token.");

        /* A PLANNING TOKEN (#1015) is checked here, against Planning's own table, and Tracking is
         * never asked about it: Tracking did not issue it and would only say no. */
        if (token.StartsWith(PersonalAccessToken.Prefix, StringComparison.Ordinal))
            return await AuthenticatePlanningTokenAsync(token);

        string key = "me:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        if (!cache.TryGetValue(key, out TrackingMe? me))
        {
            // A client spraying made-up tokens would make every one a call to Tracking. After
            // MaxRefusalsPerMinute refused tokens from one IP, stop asking Tracking for a minute.
            string refusedKey = "refused:" + (Context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
            // 429, not 401: a 401 would make every browser behind that address (a field's one Wi-Fi) drop
            // its session, which would turn this limit into a way to sign other people out.
            if (cache.TryGetValue(refusedKey, out int refused) && refused >= MaxRefusalsPerMinute)
                throw new ApiProblemException(429, "rateLimited", "Too many refused sign-ins from this network. Wait a minute.", TimeSpan.FromMinutes(1));

            me = await tracking.GetMeAsync(token, Context.RequestAborted);   // throws → 503 upstream
            TimeSpan lifetime = TimeSpan.FromSeconds(config.GetValue("Auth:MeCacheSeconds", CacheLifetime.TotalSeconds));
            cache.Set(key, me, me is null ? RefusalCacheLifetime : lifetime);
            if (me is null) cache.Set(refusedKey, refused + 1, TimeSpan.FromMinutes(1));
        }
        if (me is null) return AuthenticateResult.Fail("BLUFOR Tracking refused the token.");

        await SyncAccountAsync(me);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, me.UserId.ToString()),
            new(PlanningClaims.Email, me.Email),
            new(PlanningClaims.Via, me.Token is null ? PlanningClaims.ViaSession : PlanningClaims.ViaApiToken),
        };
        if (me.Token is not null)
        {
            claims.Add(new Claim(PlanningClaims.TokenId, me.Token.Id.ToString()));
            claims.Add(new Claim(PlanningClaims.TokenName, me.Token.Name));
            claims.Add(new Claim(PlanningClaims.TokenScope, me.Token.Scope));
        }
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    /// <summary>LastUsedAt on a Planning token is written at most this often.</summary>
    public static readonly TimeSpan TokenUseResolution = TimeSpan.FromMinutes(1);

    /// <summary>
    /// A Planning personal access token (#1015), made in Settings › API tokens.
    ///
    /// <para><b>NOTHING IS CACHED.</b> Revoke has to take effect at once, and a cache would let a
    /// revoked token keep working for its lifetime. The lookup is one indexed read by hash, which is
    /// cheap next to the tool call it guards.</para>
    ///
    /// <para>The claims say <c>apiToken</c>, so every rule that already applies to a Tracking API
    /// token applies here too: interactive-only routes, read-only scope, the "via AI assistant"
    /// tag. The kind claim narrows it further: the route gate lets this token reach only the MCP
    /// server.</para>
    /// </summary>
    private async Task<AuthenticateResult> AuthenticatePlanningTokenAsync(string token)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        DateTimeOffset now = clock.GetUtcNow();
        string hash = TokenCredential.Hash(token);

        var row = await db.PersonalAccessTokens.AsNoTracking()
            .Where(t => t.TokenHash == hash && t.RevokedAt == null && t.ExpiresAt > now)
            .Select(t => new { t.Id, t.Name, t.Scope, t.AccountId, t.Account.Email, t.LastUsedAt })
            .FirstOrDefaultAsync(Context.RequestAborted);
        if (row is null) return AuthenticateResult.Fail("Unknown, revoked or expired Planning token.");

        if (row.LastUsedAt is null || now - row.LastUsedAt.Value >= TokenUseResolution)
            await db.PersonalAccessTokens.Where(t => t.Id == row.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.LastUsedAt, now), Context.RequestAborted);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, row.AccountId.ToString()),
            new(PlanningClaims.Email, row.Email),
            new(PlanningClaims.Via, PlanningClaims.ViaApiToken),
            new(PlanningClaims.TokenKind, PlanningClaims.KindPlanning),
            new(PlanningClaims.TokenId, row.Id.ToString()),
            new(PlanningClaims.TokenName, row.Name),
            new(PlanningClaims.TokenScope, row.Scope),
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    /// <summary>
    /// Upserts the Planning account for this Tracking user. When Tracking reports a new email, the
    /// account's Planning confirmation no longer applies (it proved the old address).
    /// </summary>
    private async Task SyncAccountAsync(TrackingMe me)
    {
        string seenKey = $"seen:{me.UserId}:{me.Email.ToLowerInvariant()}";
        if (cache.TryGetValue(seenKey, out _)) return;

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        DateTimeOffset now = clock.GetUtcNow();
        string email = me.Email.Trim().ToLowerInvariant();

        // Insert-or-ignore first so two parallel first requests cannot both insert.
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO ""Accounts"" (""Id"", ""Email"", ""CreatedAt"", ""LastSeenAt"")
            VALUES ({me.UserId}, {email}, {now}, {now})
            ON CONFLICT (""Id"") DO NOTHING", Context.RequestAborted);

        await db.Accounts.Where(a => a.Id == me.UserId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Email, email)
                .SetProperty(a => a.LastSeenAt, now), Context.RequestAborted);

        cache.Set(seenKey, true, SeenResolution);
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        // RFC 9728: an MCP client follows resource_metadata to find where to sign the user in.
        string metadata = $"{Request.Scheme}://{Request.Host}{Request.PathBase}/.well-known/oauth-protected-resource";
        Response.Headers.WWWAuthenticate = $"Bearer resource_metadata=\"{metadata}\"";
        return Task.CompletedTask;
    }
}

public static class PlanningClaims
{
    public const string Email = "blufor_email";
    public const string Via = "blufor_via";
    public const string ViaSession = "session";
    public const string ViaApiToken = "apiToken";
    public const string TokenId = "blufor_token_id";
    public const string TokenName = "blufor_token_name";
    public const string TokenScope = "blufor_token_scope";
    /// <summary>Which product issued the API token: only <see cref="KindPlanning"/> is written today.</summary>
    public const string TokenKind = "blufor_token_kind";
    /// <summary>A Planning personal access token (<c>bpt_…</c>, #1015). It reaches /mcp and nothing else.</summary>
    public const string KindPlanning = "planning";
}
