namespace MilsimPlanning.Import.Rules;

/// <summary>
/// A promoter's export holds both sides. The leader picks theirs ("Team = BLUFOR": 164 of 300, board C03),
/// but the column rarely says exactly that, so a small set of well-known synonyms is built in and the
/// leader can add the faction's own name.
/// </summary>
public static class SideMatcher
{
    private static readonly Dictionary<string, string[]> KnownSides = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BLUFOR"] = ["BLUFOR", "BLUE", "BLUE FORCE", "BLUE TEAM", "ALLIED", "ALLIES", "NATO", "FRIENDLY", "TF BLUE"],
        ["OPFOR"]  = ["OPFOR", "RED", "RED FORCE", "RED TEAM", "RED CELL", "ENEMY", "HOSTILE", "TF RED"],
        ["GREEN"]  = ["GREEN", "GREENFOR", "GREEN TEAM", "INDEPENDENT", "MILITIA"],
    };

    /// <summary>
    /// True when a team cell belongs to the side the leader asked for. Comparison ignores case, spacing and
    /// common punctuation, so "Blue Force", "blue-force" and "BLUFOR" all match a BLUFOR filter.
    /// </summary>
    public static bool Matches(string? teamValue, string? sideFilter, IReadOnlyList<string> extraSynonyms)
    {
        if (string.IsNullOrWhiteSpace(sideFilter)) return true;      // No filter asked for: keep every row.
        if (string.IsNullOrWhiteSpace(teamValue)) return false;      // A filter was asked for and this row has no side.

        var cell = Canonical(teamValue);
        var wanted = Canonical(sideFilter);
        if (cell == wanted) return true;

        foreach (var extra in extraSynonyms)
        {
            if (!string.IsNullOrWhiteSpace(extra) && cell == Canonical(extra)) return true;
        }

        // The filter and the cell are each resolved to a known side first. The leader may type "Blue"
        // while the file says "BLUFOR", so looking the filter up as a key alone is not enough: both
        // sides of the comparison have to be resolved before they are compared.
        // A synonym that is itself a known side counts the same way (#1374). The side "WAS" plays as
        // BLUFOR, so its synonyms carry "BLUFOR", and a file that says "Blue Force" is still ours.
        var wantedGroups = extraSynonyms
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => GroupOf(Canonical(e)))
            .Append(GroupOf(wanted))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var cellGroup = GroupOf(cell);
        if (cellGroup is not null && wantedGroups.Contains(cellGroup, StringComparer.OrdinalIgnoreCase)) return true;

        // "BLUFOR - 1st Platoon" or "Task Force Raven (BLUFOR)" still means BLUFOR.
        if (ContainsWord(cell, wanted)) return true;
        if (extraSynonyms.Any(e => !string.IsNullOrWhiteSpace(e) && ContainsWord(cell, Canonical(e)))) return true;
        if (wantedGroups.Any(g => KnownSides[g].Any(s => ContainsWord(cell, Canonical(s))))) return true;

        return false;
    }

    /// <summary>
    /// The known side a name means, "BLUFOR", "OPFOR" or "GREEN", or null when it is not one of them.
    /// "Blue Force" is BLUFOR; "Task Force Raven" is nothing.
    /// </summary>
    public static string? KnownSideOf(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : GroupOf(Canonical(name));

    /// <summary>The side that plays against a known side: BLUFOR and OPFOR swap. GREEN has no single opponent.</summary>
    public static string? OppositeOf(string? knownSide) => knownSide?.ToUpperInvariant() switch
    {
        "BLUFOR" => "OPFOR",
        "OPFOR" => "BLUFOR",
        _ => null,
    };

    /// <summary>The known side a word belongs to, whether it is the side's name or one of its synonyms.</summary>
    private static string? GroupOf(string canonicalValue)
    {
        foreach (var (side, synonyms) in KnownSides)
        {
            if (Canonical(side) == canonicalValue) return side;
            if (synonyms.Any(s => Canonical(s) == canonicalValue)) return side;
        }
        return null;
    }

    private static bool ContainsWord(string haystack, string needle)
    {
        if (needle.Length == 0) return false;
        var i = haystack.IndexOf(needle, StringComparison.Ordinal);
        if (i < 0) return false;
        var beforeOk = i == 0 || haystack[i - 1] == ' ';
        var endsAt = i + needle.Length;
        var afterOk = endsAt == haystack.Length || haystack[endsAt] == ' ';
        return beforeOk && afterOk;
    }

    /// <summary>
    /// Longest cell this will put on the stack. A Team cell is user input, and `stackalloc` sized by
    /// its length is a stack overflow that .NET cannot catch: it takes the whole process down, not
    /// just the request (ADVERSARIAL REVIEW B3). A side name is a few words, so anything longer is
    /// cut before it is compared.
    /// </summary>
    private const int MaxStackChars = 256;

    private static string Canonical(string value)
    {
        // Compare on at most MaxStackChars: a real side or team name is far shorter, and a cell that
        // long is never going to match a side anyway.
        if (value.Length > MaxStackChars) value = value[..MaxStackChars];

        Span<char> buffer = stackalloc char[MaxStackChars];
        var n = 0;
        var lastWasSpace = true;
        foreach (var raw in value.Trim().ToUpperInvariant())
        {
            var c = char.IsLetterOrDigit(raw) ? raw : ' ';
            if (c == ' ')
            {
                if (lastWasSpace) continue;
                lastWasSpace = true;
            }
            else
            {
                lastWasSpace = false;
            }
            buffer[n++] = c;
        }
        return new string(buffer[..n]).Trim();
    }
}
