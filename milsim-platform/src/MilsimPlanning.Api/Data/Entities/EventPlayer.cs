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
    public Guid? PlatoonId { get; set; }
    public Guid? SquadId { get; set; }
    public FactionPlan FactionPlan { get; set; } = null!;
    public Platoon? Platoon { get; set; }
    public Squad? Squad { get; set; }
}
