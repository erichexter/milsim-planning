namespace MilsimPlanning.Api.Data.Entities;

/// <summary>
/// One preview an AI assistant was shown, waiting for the person to say yes (#1016).
///
/// <para>A tool that emails people, sends to Tracking or changes who has access answers its first
/// call with a preview and a confirm token. Only a second call that brings the token back does the
/// thing. This row is what the second call is checked against: the same account, the same tool,
/// the same plan, the same arguments, the plan unchanged since, inside ten minutes, and once.</para>
///
/// <para><b>WHY A ROW AND NOT A SEALED TOKEN.</b> BUILD-PLAN 3.3 sketches a Data Protection-sealed
/// token. A sealed token proves everything except "once": the server would still need somewhere to
/// write that it was used. With a row, the single-use check is one conditional UPDATE, which two
/// racing calls cannot both win. Only the hash of the token is stored, as for every other credential
/// here.</para>
/// </summary>
public class McpConfirmation
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public Guid Id { get; set; }

    /// <summary>SHA-256 of the confirm token (<see cref="Infrastructure.TokenCredential.Hash"/>).</summary>
    public string TokenHash { get; set; } = null!;

    public Guid AccountId { get; set; }
    public string Tool { get; set; } = null!;

    /// <summary>Null for a tool that makes a plan, which has no plan yet to be about.</summary>
    public Guid? FactionPlanId { get; set; }

    /// <summary>SHA-256 of the tool's arguments as previewed, so a changed argument is refused.</summary>
    public string ArgumentsHash { get; set; } = null!;

    /// <summary>The plan's state when previewed (<see cref="Mcp.McpConfirm.PlanStampAsync"/>).</summary>
    public string PlanStamp { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
}
