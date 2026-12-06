namespace MilsimPlanning.Api.Data.Entities;

/// <summary>
/// One row per MCP tool call: who acted, which tool, and through what (#984).
///
/// WHY NOT <see cref="PlanActivity"/>. That log says what CHANGED on a plan, and its own description
/// says so. Two of the three things this records do not fit it: a call can fail authorization and
/// change nothing, and <c>whoami</c> has no plan at all. Writing those into the plan's activity log
/// would mean a leader opening their plan's history to find entries that changed nothing and entries
/// belonging to no plan.
///
/// So the plan is nullable here, and a change still writes its own PlanActivity row as well. The two
/// answer different questions: "what happened to my plan" and "what has the assistant been doing".
/// </summary>
public class McpToolCall
{
    public Guid Id { get; set; }

    /// <summary>The BLUFOR account the assistant acted for.</summary>
    public Guid AccountId { get; set; }

    /// <summary>
    /// The plan the call was about, when it was about one. Null for tools that are not plan-scoped,
    /// which is both of M0's.
    /// </summary>
    public Guid? FactionPlanId { get; set; }

    /// <summary>The tool name as the client asked for it, e.g. <c>list_my_plans</c>.</summary>
    public string Tool { get; set; } = null!;

    /// <summary><c>AI assistant (token name)</c>, or <c>session</c> when a browser session drove it.</summary>
    public string Via { get; set; } = null!;

    /// <summary>
    /// False when the tool threw — including when it was refused by the per-plan policy. A refused
    /// call is the one worth keeping: it is the record that an assistant tried something it could
    /// not do.
    /// </summary>
    public bool Ok { get; set; }

    public DateTimeOffset At { get; set; }
}
