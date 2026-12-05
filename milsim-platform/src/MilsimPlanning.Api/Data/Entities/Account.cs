namespace MilsimPlanning.Api.Data.Entities;

/// <summary>
/// A BLUFOR account as Planning knows it. The account itself lives in BLUFOR Tracking (the identity
/// provider); <see cref="Id"/> is Tracking's user id. Planning adds only what Tracking does not keep:
/// the display name (A02, Tracking never sets one) and Planning's own email confirmation (Q18).
/// </summary>
public class Account
{
    /// <summary>Tracking's <c>AppUser.Id</c>. Not generated here.</summary>
    public Guid Id { get; set; }

    /// <summary>The email Tracking reports for this account, refreshed on every validated session.</summary>
    public string Email { get; set; } = null!;

    /// <summary>The name players on the side see (A02, S01). Null until the person sets it.</summary>
    public string? DisplayName { get; set; }

    /// <summary>When Planning confirmed <see cref="EmailConfirmedFor"/> with a 6-digit code.</summary>
    public DateTimeOffset? EmailConfirmedAt { get; set; }

    /// <summary>
    /// The address the confirmation proved. A confirmation is about an address, not an account: when
    /// Tracking reports a different email, the account is unconfirmed again.
    /// </summary>
    public string? EmailConfirmedFor { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }

    public bool IsEmailConfirmed =>
        EmailConfirmedAt is not null &&
        string.Equals(EmailConfirmedFor, Email, StringComparison.OrdinalIgnoreCase);
}
