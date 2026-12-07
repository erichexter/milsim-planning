namespace MilsimPlanning.Api.Data.Entities;

/// <summary>
/// Who may read a briefing section (B01, #1023). The numbers are stored, so do not reorder them.
/// Leaders means a squad leader or above; co-leaders only is never read by a player or a unit leader.
/// </summary>
public enum BriefingAudience
{
    Everyone = 0,
    Leaders = 1,
    CoLeaders = 2,
}

/// <summary>
/// One section of the side's briefing. It keeps TWO copies of what a reader sees: the working draft
/// (<see cref="Title"/>, <see cref="BodyMarkdown"/>, <see cref="Audience"/>) that staff edit, and the last
/// PUBLISHED snapshot that every other reader gets. A half-written OPORD is therefore never shown to
/// 164 players, and "Players see the last published version until you publish" (board B01) holds.
/// </summary>
public class InfoSection
{
    public Guid Id { get; set; }
    public Guid FactionPlanId { get; set; }
    public string Title { get; set; } = null!;
    public string? BodyMarkdown { get; set; }
    public int Order { get; set; }

    /// <summary>Who may read the PUBLISHED section. Changing it is a draft change until the next publish.</summary>
    public BriefingAudience Audience { get; set; } = BriefingAudience.Everyone;

    /// <summary>
    /// "In the Event briefing": the section is also sent to BLUFOR Tracking. Never true for a
    /// co-leaders-only section, because Tracking's event briefing has only everyone or leaders.
    /// </summary>
    public bool InTracking { get; set; }

    public string? PublishedTitle { get; set; }
    public string? PublishedBodyMarkdown { get; set; }
    public BriefingAudience PublishedAudience { get; set; } = BriefingAudience.Everyone;

    /// <summary>When the section was last published. Null means it was never published, so only staff see it.</summary>
    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>Who published it, as a name to show ("Last published Dec 3 by ATLAS"), not an account id.</summary>
    public string? PublishedBy { get; set; }

    /// <summary>The editor who holds the section lock (B01), or null. A lock older than the idle limit is void.</summary>
    public Guid? LockedByAccountId { get; set; }
    public string? LockedByName { get; set; }

    /// <summary>
    /// Which door the holder came through ("web" or "AI assistant (Claude)"). The lock belongs to the
    /// account AND the door: an assistant acting for BARON must not overwrite BARON's open editor, and
    /// with the account alone both would read as the same editor.
    /// </summary>
    public string? LockedVia { get; set; }
    public DateTimeOffset? LockedAt { get; set; }

    public FactionPlan FactionPlan { get; set; } = null!;
    public ICollection<InfoSectionAttachment> Attachments { get; set; } = [];
}
