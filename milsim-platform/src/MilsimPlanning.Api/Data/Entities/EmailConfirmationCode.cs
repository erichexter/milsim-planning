namespace MilsimPlanning.Api.Data.Entities;

/// <summary>
/// One 6-digit code sent to prove an address (Q18). Only an HMAC of the code is stored. A code works
/// once, for 15 minutes, and for at most 5 tries; sending a new one retires the older ones.
/// </summary>
public class EmailConfirmationCode
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }

    /// <summary>The address the code was sent to. Verifying it confirms this address only.</summary>
    public string Email { get; set; } = null!;

    /// <summary>Lowercase hex HMAC-SHA256 of (account id, email, code).</summary>
    public string CodeHash { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public int Attempts { get; set; }

    /// <summary>Set when the code was used, or retired by a newer code.</summary>
    public DateTimeOffset? ConsumedAt { get; set; }

    public Account Account { get; set; } = null!;
}
