namespace MilsimPlanning.Api.Data.Entities;

/// <summary>Role that comes from the units (S03): a squad or platoon leader sees the side and their unit's emails.</summary>
public enum UnitRole { Player = 0, SquadLeader = 1, PlatoonLeader = 2 }

/// <summary>
/// How a person stands on the roster (#1003, board E04).
///
/// <para>Imports and link joins are ONE list: the same address is one player. That sentence is on
/// the board, and it is why this is a state on the roster row and not a separate requests table.
/// A person who was imported and then uses the link is the same row, not a second one.</para>
/// </summary>
public enum RosterStatus
{
    /// <summary>On the side. Imported rows and approved joins are both this.</summary>
    OnTheSide = 0,

    /// <summary>
    /// Joined by link, not on the imported list, and waiting for a co-leader. They see nothing of
    /// the plan until somebody approves them.
    /// </summary>
    WaitingForApproval = 1,

    /// <summary>The side was full when they joined. No place yet, and no offer yet.</summary>
    Waitlisted = 2,

    /// <summary>A place opened and it is being held for them until the offer runs out.</summary>
    Offered = 3,

    /// <summary>They turned the place down, or the offer ran out.</summary>
    Lapsed = 4,

    /// <summary>
    /// A leader turned them away (#1224, review B1). Separate from <see cref="Lapsed"/> on purpose:
    /// a lapsed person may join again, but a declined one stays declined, so tapping the join
    /// link again cannot undo the leader's decision. Holds no place and grants no access.
    /// </summary>
    Declined = 5,
}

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
    /// <summary>
    /// Who this person asked to play with, as they typed it: callsigns or names, comma separated (path B,
    /// K02, #1089). K03's sign-up asks "Play with (optional)", and a field's ticket export may carry it.
    ///
    /// <para>Free text on purpose. A player names a friend before the friend has signed up, so there is no
    /// row to point at yet. The auto-balance matches it against callsigns and names when it runs.</para>
    /// </summary>
    public string? PlayWith { get; set; }

    /// <summary>
    /// The emergency contact a player gave on the sign-up page (path B, K03, #1090): a name and a phone, as
    /// typed. K03 says "Only the organizer sees this", so no roster, unit or player view selects it. Null for
    /// every path A row and for any row that did not come through the sign-up page.
    /// </summary>
    public string? EmergencyContact { get; set; }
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

    // ── Recruiting (#1003) ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Where this person stands. Imported rows are <see cref="RosterStatus.OnTheSide"/>, which is
    /// the default, so every row that existed before this field keeps its meaning.
    /// </summary>
    public RosterStatus Status { get; set; } = RosterStatus.OnTheSide;

    /// <summary>
    /// Set when they arrived through the join link rather than an import. It decides whether
    /// approval applies: the board says imported addresses get in at once and others wait.
    /// </summary>
    public DateTimeOffset? JoinedByLinkAt { get; set; }

    /// <summary>
    /// When a held place stops being held. The board: an offer lasts 48 hours, or until the link
    /// closes, or until the side is sent to Tracking, whichever is sooner.
    /// </summary>
    public DateTimeOffset? OfferExpiresAt { get; set; }

    /// <summary>When a co-leader approved an off-list join.</summary>
    public DateTimeOffset? ApprovedAt { get; set; }

    /// <summary>Who approved it, for the activity trail.</summary>
    public Guid? ApprovedByAccountId { get; set; }

    /// <summary>
    /// Counts against the cap? A waitlisted person does not hold a place, and somebody waiting for
    /// approval does not either: approving them is the moment the place is taken, so the cap is
    /// checked then rather than at join time.
    /// </summary>
    public bool HoldsAPlace => Status is RosterStatus.OnTheSide or RosterStatus.Offered;
    public Guid? PlatoonId { get; set; }

    /// <summary>
    /// A leader marked this person as a tracker for their squad (#1207). It counts only when the side's
    /// setting is "At least one per squad": squad and platoon leaders always count, and "Every player"
    /// needs no marks.
    /// </summary>
    public bool IsTracker { get; set; }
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

    /// <summary>
    /// Where this name came from, for C03b's FROM column (#1002): "Facebook event", "Group text",
    /// "Group post", "Ticket export".
    ///
    /// <para>A leader pasting a Going list and then a group text cannot tell the two apart a week
    /// later, and "who have I already asked" is the question this column answers.</para>
    /// </summary>
    public string? ImportSource { get; set; }

    /// <summary>
    /// Set when somebody picked this NAME off the shared list rather than opening their own claim
    /// link (#1002, C03b).
    ///
    /// <para>The board separates the two: "a name picked from the list waits for you or a
    /// co-leader; a player who opens their own claim link is in at once". Only the leader knows
    /// which name belongs to whom, so a stranger picking "Sam Patel" has to be checked.</para>
    /// </summary>
    public bool ClaimedByName { get; set; }

    /// <summary>A place nobody has taken yet: no email, and a live token.</summary>
    public bool IsPlaceToClaim => Email is null;

    /// <summary>Can this place still be claimed? Not consumed, not revoked, not expired.</summary>
    public bool CanBeClaimed(DateTimeOffset now) =>
        IsPlaceToClaim && ClaimedAt is null && ClaimRevokedAt is null && ClaimTokenExpiresAt > now;
    public FactionPlan FactionPlan { get; set; } = null!;
    public Platoon? Platoon { get; set; }
    public Squad? Squad { get; set; }
}
