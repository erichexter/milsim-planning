namespace MilsimPlanning.Api.Data.Entities;

/// <summary>Staff roles on one faction plan (S03). Unit leader roles come from the units, not from here.</summary>
public enum StaffRole { CoLeader = 1, Owner = 2 }

/// <summary>
/// Per-plan staff: the faction leader (owner) and co-leaders. This replaces the old global Identity
/// roles, so one person can lead one side and play in another. Exactly one owner per plan.
/// </summary>
public class FactionStaff
{
    public Guid Id { get; set; }
    public Guid FactionPlanId { get; set; }
    public Guid AccountId { get; set; }
    public StaffRole Role { get; set; }
    public DateTimeOffset AddedAt { get; set; }
    public Guid? AddedByAccountId { get; set; }

    public FactionPlan FactionPlan { get; set; } = null!;
    public Account Account { get; set; } = null!;
}
