namespace MilsimPlanning.Api.Data.Entities;

/// <summary>
/// When one person last opened one side's briefing (B02 "2 sections changed since your last visit", #1024).
/// A section counts as changed for them when it was published after this moment. No row means they have
/// never opened it, and then nothing is marked: a first read has no "before" to compare with.
/// </summary>
public class BriefingVisit
{
    public Guid AccountId { get; set; }
    public Guid FactionPlanId { get; set; }
    public DateTimeOffset SeenAt { get; set; }

    public FactionPlan FactionPlan { get; set; } = null!;
}
