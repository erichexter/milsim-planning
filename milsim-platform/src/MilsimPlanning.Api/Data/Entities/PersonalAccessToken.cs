namespace MilsimPlanning.Api.Data.Entities;

/// <summary>
/// A personal access token for an AI assistant (#1015, Settings › API tokens). It authenticates
/// <c>/plan/mcp</c> as the account that made it, and nothing else.
///
/// <para><b>ONLY THE HASH IS STORED.</b> The token is shown once, in the reply that creates it.
/// Anyone holding it can act as the person, so it is a password: a database copy, a backup or a
/// support query that prints a row must not hand it away.</para>
///
/// <para><b>WHY PLANNING MAKES ITS OWN.</b> Tracking's personal API tokens (<c>bft_…</c>) still work,
/// but they reach every Tracking route too, never expire, and can only be listed in Tracking web. A
/// leader who only wants an assistant to set up a plan should not have to hand it their whole
/// account. This token reaches the MCP server and nothing more.</para>
/// </summary>
public class PersonalAccessToken
{
    /// <summary>What every Planning token starts with, so the auth handler knows not to ask Tracking.</summary>
    public const string Prefix = "bpt_";

    /// <summary>
    /// How long a token works. A token nobody remembers making should stop working on its own, and
    /// Planning cannot see an account deleted in Tracking until a session comes back with a 401.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(90);

    /// <summary>Active tokens one account may hold. Far above real use; stops a script minting them.</summary>
    public const int MaxActivePerAccount = 20;

    public Guid Id { get; set; }
    public Guid AccountId { get; set; }

    /// <summary>The person's own label, for example "Claude on my laptop".</summary>
    public string Name { get; set; } = null!;

    /// <summary><c>read</c> or <c>write</c>. A read token is refused on every write tool.</summary>
    public string Scope { get; set; } = null!;

    /// <summary>SHA-256 of the whole token (<see cref="Infrastructure.TokenCredential.Hash"/>).</summary>
    public string TokenHash { get; set; } = null!;

    /// <summary>
    /// The first four characters after the prefix, so the list can say <c>bpt_k3Xa…</c> and the
    /// person can tell two tokens apart. Four characters of 256 bits cannot be used to guess the rest.
    /// </summary>
    public string Hint { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }

    public Account Account { get; set; } = null!;
}
