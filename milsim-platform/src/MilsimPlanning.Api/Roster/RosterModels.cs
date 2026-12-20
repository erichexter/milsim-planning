using CsvHelper.Configuration.Attributes;

namespace MilsimPlanning.Api.Roster;

public enum Severity { Error, Warning }

/// <summary>One problem in one CSV row. Row numbers count the header as row 1, as a spreadsheet shows them.</summary>
public sealed record CsvRowError(int Row, string Field, string Message, Severity Severity);

public sealed class CsvValidationResult
{
    public string? FatalError { get; set; }
    public int ValidCount { get; set; }
    public int ErrorCount { get; set; }
    public int WarningCount { get; set; }
    public List<CsvRowError> Errors { get; set; } = [];
}

/// <summary>R04: what a commit did, as "add N, update M".</summary>
public sealed record RosterCommitResult(int Added, int Updated);

public sealed class RosterImportRow
{
    [Name("name")] public string Name { get; set; } = null!;
    [Name("email")] public string Email { get; set; } = null!;
    [Name("callsign")][Optional] public string? Callsign { get; set; }
    [Name("team")][Optional] public string? TeamAffiliation { get; set; }
    /// <summary>K02's friends (#1089): a ticket export's "play with" column. Read by the auto-balance.</summary>
    [Name("play with", "playwith", "play_with", "play-with")][Optional] public string? PlayWith { get; set; }
}
