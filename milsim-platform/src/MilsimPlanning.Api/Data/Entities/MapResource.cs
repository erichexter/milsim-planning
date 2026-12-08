namespace MilsimPlanning.Api.Data.Entities;

public class MapResource
{
    public Guid Id { get; set; }
    public Guid FactionPlanId { get; set; }
    public string? ExternalUrl { get; set; }
    public string? Instructions { get; set; }
    public string? R2Key { get; set; }
    public string? FriendlyName { get; set; }
    public string? ContentType { get; set; }
    public int Order { get; set; }

    /// <summary>
    /// Leaders only (MP1, #1248 M7): squad leaders and up see it; a plain player never lists or opens it.
    /// A leader pastes a private CalTopo link for staff, so this is the field that keeps it off a player's page.
    /// </summary>
    public bool LeadersOnly { get; set; }
    public FactionPlan FactionPlan { get; set; } = null!;
}
