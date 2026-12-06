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
    public string Email { get; set; } = null!;         // natural key; stored lowercase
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
    public FactionPlan FactionPlan { get; set; } = null!;
    public Platoon? Platoon { get; set; }
    public Squad? Squad { get; set; }
}
