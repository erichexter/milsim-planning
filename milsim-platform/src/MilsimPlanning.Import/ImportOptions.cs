namespace MilsimPlanning.Import;

/// <summary>What the leader asked for on the import screens.</summary>
public sealed record ImportOptions
{
    /// <summary>
    /// Keep only rows whose team column matches this side, for example "BLUFOR". Null keeps every row.
    /// Matching is case-insensitive and uses <see cref="SideSynonyms"/> as well as the value itself.
    /// </summary>
    public string? SideFilter { get; init; }

    /// <summary>
    /// Extra words that mean the same side, for example "Blue", "Allied" or the faction name "Task Force Raven".
    /// The engine already knows the common ones; this adds the leader's own.
    /// </summary>
    public IReadOnlyList<string> SideSynonyms { get; init; } = [];

    /// <summary>
    /// Callsigns already on the roster. A row whose callsign is in here is imported and marked
    /// "duplicate: needs a new one" (ADVERSARIAL-REVIEW-2 M3).
    /// </summary>
    public IReadOnlyCollection<string> ExistingCallsigns { get; init; } = [];

    /// <summary>
    /// Emails already on the roster, normalized or not. A row matching one of these counts as an update,
    /// not a new player.
    /// </summary>
    public IReadOnlyCollection<string> ExistingEmails { get; init; } = [];

    /// <summary>
    /// Split a single "Full name" column into first and last only when the leader asks (ADVERSARIAL-REVIEW-2 M1).
    /// The engine never does it on its own.
    /// </summary>
    public bool SplitFullName { get; init; }

    /// <summary>
    /// The longest team label Tracking will store. A longer one fails the WHOLE import there
    /// (TR/FieldCoordDb.cs:100), so the engine flags it here instead.
    /// </summary>
    public int MaxTeamLabelLength { get; init; } = 32;

    /// <summary>A guard so one bad paste cannot spend the whole request. The brief asks for 5,000 rows quickly.</summary>
    public int MaxRows { get; init; } = 50_000;
}
