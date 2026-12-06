namespace MilsimPlanning.Api.Data.Entities;

/// <summary>Role that comes from the units (S03): a squad or platoon leader sees the side and their unit's emails.</summary>
public enum UnitRole { Player = 0, SquadLeader = 1, PlatoonLeader = 2 }

/// <summary>
/// A row on a faction plan's roster. Keyed by plan and email. <see cref="AccountId"/> binds the row to a
/// BLUFOR account; a bound row counts for access only once that account has confirmed this email (Q18),
/// so registering someone else's pasted address claims nothing.
/// </summary>
public class EventPlayer
{
    public Guid Id { get; set; }
    public Guid FactionPlanId { get; set; }
    /// <summary>
    /// The player's address, lowercase. NULL for a place to claim: a pasted list or a ticket export
    /// often has a name and no email, and that person still has a place on the side (#1000).
    ///
    /// The unique index on (FactionPlanId, Email) still holds. Postgres allows repeated NULLs in a
    /// unique index, so many unclaimed places can sit on one plan while two identical addresses
    /// still collide.
    /// </summary>
    public string? Email { get; set; }
    public string Name { get; set; } = null!;
    public string? Callsign { get; set; }
    public string? TeamAffiliation { get; set; }
    public string? Role { get; set; }                  // free-text position label e.g. "Platoon Commander", "XO"
    public UnitRole UnitRole { get; set; } = UnitRole.Player;
    public Guid? AccountId { get; set; }               // Tracking user id once claimed

    /// <summary>
    /// When the person who owns this email turned the invitation down. Sticky: a declined row is never
    /// offered again and is never claimed, however many times they confirm (M0 review M2).
    ///
    /// It exists because confirming an email used to claim every matching row on EVERY plan, so anybody
    /// who pasted a scraped address into a roster collected that person as a mailable recipient the
    /// moment they confirmed with Planning for some unrelated reason.
    /// </summary>
    public DateTimeOffset? InvitationDeclinedAt { get; set; }
    public Guid? PlatoonId { get; set; }
    public Guid? SquadId { get; set; }

    // ── A place to claim (#1000) ──────────────────────────────────────────────────────────────
    //
    // THE CLAIM TOKEN IS A CREDENTIAL, so only its hash is stored. Anybody holding the token can
    // take this place on the roster. A stored token is a stored password: a database copy, a backup
    // on the NAS, or a support query that prints a row would hand somebody else's place away. The
    // token is shown once, when the place is made, and never again.

    /// <summary>SHA-256 of the claim token, hex, upper case. Never the token. NULL for a real player.</summary>
    public string? ClaimTokenHash { get; set; }

    /// <summary>
    /// After this, the link stops working. A roster link that lives forever is a roster link that
    /// leaks: it is pasted into a group chat and stays there long after the event.
    /// </summary>
    public DateTimeOffset? ClaimTokenExpiresAt { get; set; }

    /// <summary>Set when the place is claimed. Single use.</summary>
    public DateTimeOffset? ClaimedAt { get; set; }

    /// <summary>Set when the leader withdraws the place. A revoked place cannot be claimed.</summary>
    public DateTimeOffset? ClaimRevokedAt { get; set; }

    /// <summary>A place nobody has taken yet: no email, and a live token.</summary>
    public bool IsPlaceToClaim => Email is null;

    /// <summary>Can this place still be claimed? Not consumed, not revoked, not expired.</summary>
    public bool CanBeClaimed(DateTimeOffset now) =>
        IsPlaceToClaim && ClaimedAt is null && ClaimRevokedAt is null && ClaimTokenExpiresAt > now;
    public FactionPlan FactionPlan { get; set; } = null!;
    public Platoon? Platoon { get; set; }
    public Squad? Squad { get; set; }
}
