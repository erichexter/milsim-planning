namespace MilsimPlanning.Api.Data.Entities;

/// <summary>
/// The Tracking API token that one sender uses to send one side (#1049, BUILD-PLAN 3.1 step 7).
///
/// <para>A scheduled send, and every retry, must run when nobody is signed in. So when the faction leader or
/// a co-leader schedules or makes the first send, Planning makes a Tracking personal API token (scope
/// write) FOR THAT SENDER, in their interactive session, and keeps it here. Tracking makes the token's
/// owner the game's owner, which is why it must be the sender's own and never a shared one.</para>
///
/// <para><b>THE TOKEN IS NEVER IN THIS ROW AS TEXT.</b> <see cref="Cipher"/> is the token sealed by ASP.NET
/// Data Protection, with the plan and the sender bound into its purpose, so a row copied to another plan
/// or account does not open. The key ring is on disk outside the repo (<c>DataProtection:KeysPath</c>).
/// <see cref="TrackingTokenId"/> and <see cref="Hint"/> are not secrets: they name the token for
/// revocation and for the sender's own list in Tracking.</para>
///
/// <para><b>REVOKING.</b> Tracking refuses token management to an API token (403 under /auth), so a token
/// cannot revoke itself, and Planning cannot revoke when nobody is signed in. After the game ends or the
/// side changes hands, <see cref="RevokeRequestedAt"/> is set, and the sender's next interactive
/// request revokes it for real (<c>SenderTokenService.RevokePendingAsync</c>). Revoking clears
/// <see cref="Cipher"/>: a revoked token is not kept, even as ciphertext.</para>
/// </summary>
public class SenderToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactionPlanId { get; set; }

    /// <summary>The sender: Tracking's user id, which is also the Planning <c>Account.Id</c>.</summary>
    public Guid AccountId { get; set; }

    /// <summary>The token's id in Tracking (<c>DELETE /auth/tokens/{id}</c>).</summary>
    public Guid TrackingTokenId { get; set; }

    /// <summary>"BLUFOR Planning: &lt;side&gt; · &lt;event&gt;", as the sender sees it in Tracking's token list.</summary>
    public string Name { get; set; } = "";

    /// <summary>The last characters Tracking shows for the token. Not enough to use it.</summary>
    public string Hint { get; set; } = "";

    /// <summary>The token, sealed by Data Protection. Empty once revoked.</summary>
    public string Cipher { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Set when the token must go at the sender's next interactive request. Null while it is in use.</summary>
    public DateTimeOffset? RevokeRequestedAt { get; set; }

    /// <summary>Why: <c>gameEnded</c>, <c>ownerChanged</c>, <c>staffRemoved</c>, <c>lost</c> or <c>replaced</c>.</summary>
    public string? RevokeReason { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public FactionPlan FactionPlan { get; set; } = null!;
    public Account Account { get; set; } = null!;
}
