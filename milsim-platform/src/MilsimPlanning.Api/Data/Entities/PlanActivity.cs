namespace MilsimPlanning.Api.Data.Entities;

/// <summary>
/// The plan's activity log. Every change made through the API or the MCP server lands here with who
/// did it and how: <c>web</c>, or <c>AI assistant (token name)</c> for an MCP or API-token caller.
/// </summary>
public class PlanActivity
{
    public Guid Id { get; set; }
    public Guid FactionPlanId { get; set; }
    public Guid AccountId { get; set; }
    /// <summary>Machine name, e.g. <c>plan.created</c>.</summary>
    public string Action { get; set; } = null!;
    public string? Detail { get; set; }
    /// <summary><c>web</c> or <c>AI assistant (token name)</c>.</summary>
    public string Via { get; set; } = null!;
    public DateTimeOffset At { get; set; }

    public FactionPlan FactionPlan { get; set; } = null!;
}
