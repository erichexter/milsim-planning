using System.Text.Json.Serialization;

namespace MilsimPlanning.Import;

/// <summary>What the engine decided the uploaded or pasted data is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ImportSourceKind
{
    Unknown = 0,
    /// <summary>A ticketing export (Eventbrite-style, Shopify/Square/Woo-style, or a field's own sheet).</summary>
    TicketExport,
    /// <summary>A Google Forms CSV export.</summary>
    GoogleForm,
    /// <summary>Some other delimited file with a header row.</summary>
    DelimitedText,
    /// <summary>Names pasted from Facebook, a group chat, or similar. Mostly names, rarely emails.</summary>
    PastedNames,
    /// <summary>A Discord member-list paste.</summary>
    DiscordList,
}

/// <summary>A roster field a source column can be mapped to. Payment columns map to <see cref="DoNotImport"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RosterField
{
    DoNotImport = 0,
    Name,
    Email,
    Callsign,
    Team,
    /// <summary>
    /// Which side the player is on, used ONLY to filter the file down to our own rows. It is never
    /// emitted as a player field: BLUFOR is not a club, and sending it to Tracking as a team label is
    /// how every imported player ended up labelled with their side (ADVERSARIAL REVIEW M8).
    /// </summary>
    Side,
    DiscordName,
    TicketNumber,
    TicketType,
    Phone,
    /// <summary>The person who paid. Used only to fill an attendee's missing email, never emitted as a player.</summary>
    BuyerName,
    /// <summary>The payer's email. Used only as a fallback for an attendee with no email of their own.</summary>
    BuyerEmail,
}

/// <summary>How sure the matcher is that a column means what it says.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MatchConfidence
{
    /// <summary>No usable guess. The leader must choose.</summary>
    None = 0,
    /// <summary>A guess worth showing, but worth a look.</summary>
    Low,
    /// <summary>A header that is close to a known name.</summary>
    Medium,
    /// <summary>An exact match on a known header, or a column whose values prove it (for example, emails).</summary>
    High,
}

/// <summary>One source column and the roster field the engine matched it to.</summary>
public sealed record ColumnMapping
{
    public required int Index { get; init; }
    public required string SourceColumn { get; init; }
    public required RosterField Field { get; init; }
    public required MatchConfidence Confidence { get; init; }
    /// <summary>A few values from the column, for the "Match columns" screen (R03).</summary>
    public IReadOnlyList<string> ExampleValues { get; init; } = [];
    /// <summary>True when the leader overrode the engine's guess.</summary>
    public bool IsOverride { get; init; }

    /// <summary>
    /// True for a column the engine will not import whatever the leader picks: card numbers, prices,
    /// billing addresses, emergency contacts. The Match columns screen shows these as locked.
    ///
    /// Two separate things follow from it, and both matter. Such a column carries no
    /// <see cref="ExampleValues"/>, because the preview is handed to the browser and to the
    /// import_roster MCP tool, and "never stored" has to mean it never left the library either. And an
    /// override that tries to map it to a roster field is refused rather than obeyed
    /// (ADVERSARIAL REVIEW M2).
    /// </summary>
    public bool IsLocked { get; init; }
}

/// <summary>Why a row needs a human's attention. Mirrors the tabs on R04.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RowIssueKind
{
    /// <summary>The callsign is already another player's. The player is still imported (ADVERSARIAL-REVIEW-2 M3).</summary>
    DuplicateCallsign,
    /// <summary>Tracking cannot store the callsign. The player is still imported, with a suggestion.</summary>
    UnstorableCallsign,
    /// <summary>No name and no email, so there is nothing to keep. This row is not imported.</summary>
    NothingToKeep,
    /// <summary>The row carried an email but no usable name.</summary>
    MissingName,
    /// <summary>A team label Tracking would reject, which would fail the whole send.</summary>
    TeamLabelTooLong,
    /// <summary>The value in the email column is not an email.</summary>
    NotAnEmail,
    /// <summary>The engine merged this row into an earlier player.</summary>
    MergedRepeat,
    /// <summary>A column override was refused because the column holds payment or private data.</summary>
    LockedColumn,
    /// <summary>Something about the file itself needs saying, such as unbalanced quoting or truncation.</summary>
    FileWarning,
}

/// <summary>One thing a leader may need to fix, tied to the row it came from.</summary>
public sealed record RowIssue
{
    public required RowIssueKind Kind { get; init; }
    /// <summary>The 1-based row number in the source, as the leader sees it.</summary>
    public required int SourceRow { get; init; }
    /// <summary>Plain words for the "What happens" column on R04.</summary>
    public required string Message { get; init; }
    /// <summary>A storable replacement, when the engine can offer one (for example ZUBR for ZUBR with a diacritic).</summary>
    public string? Suggestion { get; init; }
    /// <summary>True when the player is still imported despite the issue. False only for <see cref="RowIssueKind.NothingToKeep"/>.</summary>
    public bool StillImported { get; init; } = true;
}

/// <summary>One attendee. A buyer who holds three attendee tickets produces three of these.</summary>
public sealed record PlayerRow
{
    public required string? Name { get; init; }
    public string? Email { get; init; }
    public string? Callsign { get; init; }
    public string? DiscordName { get; init; }
    public string? Team { get; init; }
    public string? TicketType { get; init; }
    public string? TicketNumber { get; init; }
    public string? Phone { get; init; }

    /// <summary>
    /// The address of whoever paid for this ticket, when the export carried one. It is shown to the
    /// leader as a way of reaching the order, and it is NEVER this player's identity: it is not used
    /// for matching, it is not sent to Tracking, and it does not stop the row being a place to claim.
    /// Board C03: "we never use the buyer's email for them" (ADVERSARIAL REVIEW B2).
    /// </summary>
    public string? BuyerEmail { get; init; }

    /// <summary>Every source row that fed this player. More than one means repeats were merged.</summary>
    public IReadOnlyList<int> SourceRows { get; init; } = [];

    /// <summary>
    /// True when the row has no email. C03b keeps these as places to claim, each with its own claim link.
    /// </summary>
    public bool IsPlaceToClaim => string.IsNullOrWhiteSpace(Email);

    /// <summary>Issues that belong to this player.</summary>
    public IReadOnlyList<RowIssue> Issues { get; init; } = [];
}

/// <summary>The four counts on R04. The UI binds to these, so the names follow the board.</summary>
public sealed record ImportSummary
{
    /// <summary>Players not already on the roster.</summary>
    public required int NewPlayers { get; init; }
    /// <summary>Rows that update a player already there, plus repeats merged inside this file.</summary>
    public required int UpdatesAndMergedRepeats { get; init; }
    /// <summary>Callsigns to fix. These players ARE imported and marked.</summary>
    public required int CallsignsToFix { get; init; }
    /// <summary>Rows with nothing to keep. These are NOT imported.</summary>
    public required int Errors { get; init; }

    /// <summary>Rows read from the source before filtering and merging.</summary>
    public int SourceRowCount { get; init; }
    /// <summary>Rows left after the side filter. Equals <see cref="SourceRowCount"/> when no filter was asked for.</summary>
    public int AfterSideFilter { get; init; }
    /// <summary>Players with an email. The rest are places to claim.</summary>
    public int WithEmail { get; init; }
    /// <summary>
    /// Players this import would ADD who have an address of their own: exactly the people the
    /// "email them the link now" box would mail, and the number printed on it.
    /// </summary>
    public int NewWithEmail { get; init; }
    /// <summary>Players with no email, kept as places to claim (C03b).</summary>
    public int PlacesToClaim { get; init; }
}

/// <summary>What <c>Parse</c> returns and the "Match columns" and "Check" screens render.</summary>
public sealed record ImportPreview
{
    public required ImportSourceKind SourceKind { get; init; }
    public required IReadOnlyList<ColumnMapping> Columns { get; init; }
    public required IReadOnlyList<PlayerRow> Players { get; init; }
    public required IReadOnlyList<RowIssue> Issues { get; init; }
    public required ImportSummary Summary { get; init; }

    /// <summary>The file or paste the preview came from, for the header on R03.</summary>
    public string? FileName { get; init; }

    /// <summary>
    /// Set when the engine could not read the input at all (wrong file type, empty sheet). Never thrown:
    /// a leader sees a sentence, not a stack trace.
    /// </summary>
    public string? FatalMessage { get; init; }

    /// <summary>True when there is nothing to import and the reason is in <see cref="FatalMessage"/>.</summary>
    public bool IsFatal => FatalMessage is not null;

    /// <summary>
    /// Names in this import that match an OPEN place already on the side (#1147, board C03d).
    ///
    /// <para>The library cannot fill this: it does not know the side. The API sets it after the
    /// parse. A leader who pastes the same Going list twice sees these names and chooses "Skip
    /// these" (the default) or "Add them anyway". The commit does not trust this list, which comes
    /// back from the browser; it matches again against the roster as it is then.</para>
    /// </summary>
    public IReadOnlyList<string> AlreadyOnList { get; init; } = [];

    internal IReadOnlyList<IReadOnlyList<string>> RawRows { get; init; } = [];
    internal IReadOnlyList<string> RawHeaders { get; init; } = [];

    /// <summary>
    /// The real line number in the uploaded file for each raw row, which is NOT 1..N: a banner above the
    /// header, or a blank line, shifts every row below it. The leader is told "row 5", so row 5 has to
    /// stay row 5 after they change a column on R03 (ADVERSARIAL REVIEW B1).
    /// </summary>
    internal IReadOnlyList<int> RawSourceRows { get; init; } = [];

    /// <summary>
    /// The options this preview was read with. <see cref="ImportEngine.Apply"/> rebuilds the preview, so
    /// without these the side filter and the existing-roster lists would silently vanish the moment the
    /// leader corrected one column, and R04 would show the wrong side and the wrong counts.
    /// </summary>
    internal ImportOptions Options { get; init; } = new();
}

/// <summary>The leader's corrections on the "Match columns" screen.</summary>
public sealed record MappingOverrides
{
    /// <summary>Source column index to the field the leader chose.</summary>
    public IReadOnlyDictionary<int, RosterField> ByIndex { get; init; } = new Dictionary<int, RosterField>();

    /// <summary>Source column name to the field the leader chose. Used when an index is not to hand.</summary>
    public IReadOnlyDictionary<string, RosterField> ByName { get; init; } =
        new Dictionary<string, RosterField>(StringComparer.OrdinalIgnoreCase);
}
