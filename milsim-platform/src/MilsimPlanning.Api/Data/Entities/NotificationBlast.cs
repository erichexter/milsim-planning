namespace MilsimPlanning.Api.Data.Entities;

public class NotificationBlast
{
    public Guid Id { get; set; }
    public Guid FactionPlanId { get; set; }
    public string Subject { get; set; } = null!;
    public string Body { get; set; } = null!;
    public DateTime SentAt { get; set; }
    public int RecipientCount { get; set; }
    /// <summary>
    /// Who it was for (CM1, #1034): <c>everyone</c>, <c>leaders</c>, <c>coLeaders</c> or <c>notInSquad</c>.
    /// Older rows, from before audiences, are <c>everyone</c>.
    /// </summary>
    public string Audience { get; set; } = "everyone";
    public FactionPlan FactionPlan { get; set; } = null!;
}
