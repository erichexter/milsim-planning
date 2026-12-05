using MilsimPlanning.Import.Rules;

namespace MilsimPlanning.Import.Mapping;

/// <summary>
/// Guesses what each column means, and says how sure it is (board R03 shows the guess with a confidence mark).
/// Header text is the first evidence. When the header says nothing useful, the values are asked instead:
/// a column of addresses is an email column whatever it is called.
/// </summary>
internal static class ColumnMatcher
{
    internal static List<ColumnMapping> Match(
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var mappings = new List<ColumnMapping>(headers.Count);
        var taken = new HashSet<RosterField>();

        for (var i = 0; i < headers.Count; i++)
        {
            var header = headers[i] ?? string.Empty;
            var samples = SampleValues(rows, i);
            var (field, confidence) = Guess(header, samples, taken);

            // A payment or private column is locked, and its values do not leave this library -- not even
            // as examples on the Match columns screen (ADVERSARIAL REVIEW M2).
            var locked = header.Trim().Length > 0 && HeaderVocabulary.IsNeverImport(header)
                         && !HeaderVocabulary.Exact.ContainsKey(Collapse(header.Trim()));

            // Name is the one field that may legitimately appear twice (First Name + Last Name).
            if (field is not RosterField.DoNotImport and not RosterField.Name) taken.Add(field);

            mappings.Add(new ColumnMapping
            {
                Index = i,
                SourceColumn = header,
                Field = field,
                Confidence = confidence,
                IsLocked = locked,
                ExampleValues = locked ? [] : samples.Take(3).ToList(),
            });
        }

        return mappings;
    }

    private static (RosterField Field, MatchConfidence Confidence) Guess(
        string header,
        IReadOnlyList<string> samples,
        HashSet<RosterField> taken)
    {
        var trimmed = header.Trim();

        // 1. A header we know by name wins over the blocklist below. The blocklist matches fragments, and
        //    "Email Address" — the header Google Forms always writes — contains "address". A named field
        //    is a deliberate decision; the blocklist is a heuristic, so the decision goes first.
        if (trimmed.Length > 0 && HeaderVocabulary.Exact.TryGetValue(Collapse(trimmed), out var exact))
        {
            if (!taken.Contains(exact) || exact == RosterField.Name)
                return Decide(exact, MatchConfidence.High);
        }

        // 2. Otherwise a payment or postal column is refused before anything else looks at it.
        if (trimmed.Length > 0 && HeaderVocabulary.IsNeverImport(trimmed))
            return (RosterField.DoNotImport, MatchConfidence.High);

        // 3. The values themselves, when they prove the point.
        if (samples.Count > 0 && samples.Count(EmailRules.IsPlausible) >= Math.Max(1, samples.Count / 2))
        {
            var field = taken.Contains(RosterField.Email) ? RosterField.BuyerEmail : RosterField.Email;
            if (!taken.Contains(field)) return (field, MatchConfidence.High);
        }

        // 4. A fragment of a known header.
        if (trimmed.Length > 0)
        {
            var lower = Collapse(trimmed);
            foreach (var (fragment, field) in HeaderVocabulary.Fuzzy)
            {
                if (!lower.Contains(fragment, StringComparison.Ordinal)) continue;
                if (taken.Contains(field) && field != RosterField.Name) continue;
                return Decide(field, MatchConfidence.Medium);
            }
        }

        // 5. Nothing to go on. The leader chooses on R03.
        return (RosterField.DoNotImport, MatchConfidence.None);
    }

    /// <summary>
    /// Fields the engine recognizes but will not import unless the leader asks for them on R03.
    /// Phone is here by Wolf's call: ticket exports often carry it, and a roster should not quietly
    /// collect a phone number nobody asked it to keep.
    /// </summary>
    private static readonly RosterField[] OptIn = [RosterField.Phone];

    private static (RosterField, MatchConfidence) Decide(RosterField field, MatchConfidence confidence) =>
        OptIn.Contains(field)
            ? (RosterField.DoNotImport, MatchConfidence.High)   // recognized, deliberately not mapped
            : (field, confidence);

    /// <summary>Lower-case, collapse runs of space and strip the trailing colon forms often seen in exports.</summary>
    private static string Collapse(string header)
    {
        var lower = header.Trim().ToLowerInvariant().TrimEnd(':').Trim();
        return string.Join(' ', lower.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    private static List<string> SampleValues(IReadOnlyList<IReadOnlyList<string>> rows, int column)
    {
        var samples = new List<string>();
        foreach (var row in rows)
        {
            if (column >= row.Count) continue;
            var value = row[column];
            if (string.IsNullOrWhiteSpace(value)) continue;
            samples.Add(value.Trim());
            if (samples.Count == 12) break;
        }
        return samples;
    }
}
