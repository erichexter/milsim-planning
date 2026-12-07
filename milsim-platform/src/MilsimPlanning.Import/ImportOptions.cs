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
    /// Who holds each of those callsigns, by email address: callsign to the address of the player on
    /// the roster using it.
    ///
    /// <para>WITHOUT THIS, A RE-IMPORT MARKS EVERY RETURNING PLAYER. Exporting the ticket list again
    /// after more sales is the normal case, and the same people come back with the same callsigns.
    /// Their own callsign is "already on the roster", so each of them was told to pick another one
    /// and R04 showed a dozen callsigns to fix that nobody has to fix. A row whose address matches
    /// the holder's is the holder.</para>
    /// </summary>
    public IReadOnlyDictionary<string, string> CallsignOwners { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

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

    // -------------------------------------------------------------------------------------------------
    // Input limits (ADVERSARIAL REVIEW M1).
    //
    // A roster upload arrives from a browser, so every one of these is attacker-controlled as well as
    // leader-controlled. Without them the library reads whatever it is handed: a 5 GB file, a sheet whose
    // used range reaches column 16,000, or a 1 MB xlsx whose shared-strings table expands to gigabytes.
    // Each limit answers with a sentence the leader can read, never an exception.
    // -------------------------------------------------------------------------------------------------

    /// <summary>Largest upload read at all. A real 5,000-player export is well under a megabyte.</summary>
    public int MaxBytes { get; init; } = 10 * 1024 * 1024;

    /// <summary>
    /// Widest sheet or file accepted. A stray value far to the right makes a spreadsheet report a used
    /// range that wide, and one ColumnMapping per column then costs hundreds of megabytes.
    /// </summary>
    public int MaxColumns { get; init; } = 200;

    /// <summary>Longest single cell kept. Anything past this is cut, because no roster field is that long.</summary>
    public int MaxCellLength { get; init; } = 1_000;

    /// <summary>Largest total uncompressed size of a spreadsheet's parts, as a guard against zip expansion.</summary>
    public long MaxUncompressedBytes { get; init; } = 100L * 1024 * 1024;

    /// <summary>Largest uncompressed-to-compressed ratio accepted for a spreadsheet.</summary>
    public int MaxCompressionRatio { get; init; } = 100;
}
