using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Auth;

/// <summary>One token as the Settings list shows it. Never the token itself.</summary>
public sealed record AccessTokenDto(
    Guid Id,
    string Name,
    string Scope,
    string Hint,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? LastUsedAt);

/// <summary>The reply to a create: the one and only time <paramref name="Token"/> leaves the server.</summary>
public sealed record AccessTokenMade(AccessTokenDto Details, string Token);

public sealed record CreateAccessTokenRequest(string? Name, string? Scope);

/// <summary>
/// Settings › API tokens (#1015): make, list and revoke the tokens an AI assistant uses for
/// <c>/plan/mcp</c>.
///
/// <para><b>INTERACTIVE ONLY, CHECKED HERE.</b> Creating a credential is a person's decision. If a
/// token could make tokens, one leaked token could mint a replacement that outlives its revocation,
/// and an assistant could quietly give itself a write token. So every method refuses a caller that
/// is itself a token, whatever route reached it. The route gate refuses them too
/// (<see cref="Middleware.UseApiTokenScopeGate"/>); this is the copy that cannot be routed around.</para>
/// </summary>
public sealed class AccessTokenService(AppDbContext db, ICurrentUser me, TimeProvider clock)
{
    public static readonly string[] Scopes = ["read", "write"];

    public async Task<IReadOnlyList<AccessTokenDto>> ListAsync(CancellationToken ct)
    {
        RequireSession();
        DateTimeOffset now = clock.GetUtcNow();
        List<PersonalAccessToken> rows = await db.PersonalAccessTokens.AsNoTracking()
            .Where(t => t.AccountId == me.AccountId && t.RevokedAt == null && t.ExpiresAt > now)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync(ct);
        return rows.Select(ToDto).ToList();
    }

    public async Task<AccessTokenMade> CreateAsync(CreateAccessTokenRequest body, CancellationToken ct)
    {
        RequireSession();

        string name = Problems.Required(body.Name, "name", "a name you will recognize", 60);
        if (name.Any(char.IsControl))
            throw new ApiProblemException(400, "nameInvalid", "The name has characters we cannot show.");

        /* NO DEFAULT SCOPE. Least privilege is a choice the person makes on purpose; a missing field
         * quietly becoming "write" is how an assistant ends up able to change a plan nobody meant it
         * to touch. */
        string scope = (body.Scope ?? "").Trim().ToLowerInvariant();
        if (!Scopes.Contains(scope))
            throw new ApiProblemException(400, "badScope", "Choose read or write.");

        DateTimeOffset now = clock.GetUtcNow();
        int active = await db.PersonalAccessTokens
            .CountAsync(t => t.AccountId == me.AccountId && t.RevokedAt == null && t.ExpiresAt > now, ct);
        if (active >= PersonalAccessToken.MaxActivePerAccount)
            throw new ApiProblemException(409, "tooManyTokens",
                $"You have {PersonalAccessToken.MaxActivePerAccount} tokens. Revoke one you no longer use first.");

        if (!await db.Accounts.AnyAsync(a => a.Id == me.AccountId, ct))
            throw new InvalidOperationException("The signed-in account has no Planning row.");

        string secret = TokenCredential.New();
        string token = PersonalAccessToken.Prefix + secret;
        var row = new PersonalAccessToken
        {
            AccountId = me.AccountId,
            Name = name,
            Scope = scope,
            TokenHash = TokenCredential.Hash(token),
            Hint = secret[..4],
            CreatedAt = now,
            ExpiresAt = now + PersonalAccessToken.Lifetime,
        };
        db.PersonalAccessTokens.Add(row);
        await db.SaveChangesAsync(ct);
        return new AccessTokenMade(ToDto(row), token);
    }

    /// <summary>
    /// Revokes at once: the auth handler reads the row on every request and caches nothing, so the
    /// very next call with this token is a 401.
    /// </summary>
    public async Task RevokeAsync(Guid id, CancellationToken ct)
    {
        RequireSession();
        /* Somebody else's token id is answered exactly like a missing one, so ids cannot be probed. */
        int changed = await db.PersonalAccessTokens
            .Where(t => t.Id == id && t.AccountId == me.AccountId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, clock.GetUtcNow()), ct);
        if (changed == 0) throw new ApiProblemException(404, "notFound", "That token does not exist, or it is already revoked.");
    }

    private void RequireSession()
    {
        if (me.IsApiToken) throw new InteractiveSessionRequiredException();
    }

    private static AccessTokenDto ToDto(PersonalAccessToken t) =>
        new(t.Id, t.Name, t.Scope, PersonalAccessToken.Prefix + t.Hint, t.CreatedAt, t.ExpiresAt, t.LastUsedAt);
}
