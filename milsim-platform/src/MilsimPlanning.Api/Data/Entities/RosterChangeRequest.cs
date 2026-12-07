namespace MilsimPlanning.Api.Data.Entities;

public enum RosterChangeStatus
{
    Pending,
    Approved,
    Denied
}

public class RosterChangeRequest
{
    public Guid Id { get; set; }
    public Guid FactionPlanId { get; set; }
    public Guid EventPlayerId { get; set; }
    public string Note { get; set; } = null!;
    public RosterChangeStatus Status { get; set; } = RosterChangeStatus.Pending;
    public string? CommanderNote { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }

    /// <summary>
    /// What the player asked for (P08, #1038): <c>squad</c>, <c>platoon</c> or <c>other</c>. Older
    /// requests, from before the choice, are <c>other</c>: a note and nothing more.
    /// </summary>
    public string Kind { get; set; } = "other";

    /// <summary>The squad or platoon the player would like, when they named one. A wish, not a move.</summary>
    public Guid? TargetPlatoonId { get; set; }
    public Guid? TargetSquadId { get; set; }

    // Navigation properties
    public FactionPlan FactionPlan { get; set; } = null!;
    public EventPlayer EventPlayer { get; set; } = null!;
}
