using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Data.Entities;

/// <summary>
/// An invitation to co-lead a side (#1010, board A05).
///
/// <para>Addressed to an EMAIL, not to an account. The person being asked often has no account
/// yet, and the one they make must be the one that accepts: the board shows "Signed in as Jo Park
/// (jo.park@example.com)" with a "Not you? Switch account" link beside it, because signing in as
/// somebody else and accepting would put the wrong person on the side.</para>
///
/// <para>The link carries a token, stored only as a hash (<see cref="TokenCredential"/>). It names
/// the invitation; it does not by itself grant anything. Accepting still needs a signed-in account
/// with a CONFIRMED address that matches, which is the #990 gate.</para>
/// </summary>
public sealed class StaffInvite
{
    public Guid Id { get; set; }
    public Guid FactionPlanId { get; set; }

    /// <summary>The address this was sent to, lowercase. The only account that may accept.</summary>
    public string Email { get; set; } = null!;

    /// <summary>What they are being asked to be. Only co-leader today; the owner is not invited.</summary>
    public StaffRole Role { get; set; } = StaffRole.CoLeader;

    /// <summary>SHA-256 of the link token, hex, upper case. Never the token.</summary>
    public string TokenHash { get; set; } = null!;

    public Guid InvitedByAccountId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// The board says "expires in 14 days". An invitation to co-lead is a standing offer of real
    /// access to a roster, so it must not sit in an old inbox forever.
    /// </summary>
    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? AcceptedAt { get; set; }
    public DateTimeOffset? DeclinedAt { get; set; }

    /// <summary>Set when the leader takes the invitation back before it is answered.</summary>
    public DateTimeOffset? RevokedAt { get; set; }

    public FactionPlan FactionPlan { get; set; } = null!;

    /// <summary>Still open: unanswered, not withdrawn, not out of time.</summary>
    public bool IsOpen(DateTimeOffset now) =>
        AcceptedAt is null && DeclinedAt is null && RevokedAt is null && ExpiresAt > now;

    /// <summary>How long a new invitation lasts.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);
}
