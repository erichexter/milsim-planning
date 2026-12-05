namespace MilsimPlanning.Import.Rules;

/// <summary>
/// Planning joins players by email (README Q8) and Tracking's roster is unique on (EventId, Email)
/// (TR/FieldCoordDb.cs:96). So two rows that differ only in case or spacing must land on one player.
/// </summary>
public static class EmailRules
{
    /// <summary>
    /// Lower-cases and trims. It does not strip dots or plus-tags: two addresses that differ there are
    /// different mailboxes at some providers, and silently merging two real people is worse than a repeat.
    /// </summary>
    public static string? Normalize(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var value = email.Trim().Trim('<', '>', '"', '\'', ',', ';').Trim();
        return value.Length == 0 ? null : value.ToLowerInvariant();
    }

    /// <summary>
    /// A deliberately plain check: one @, something either side, a dot in the domain, no spaces.
    /// The engine reports what it cannot use; it never throws and never drops the row for this alone.
    /// </summary>
    public static bool IsPlausible(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;
        var value = email.Trim();
        if (value.Any(char.IsWhiteSpace)) return false;

        var at = value.IndexOf('@');
        if (at <= 0 || at != value.LastIndexOf('@')) return false;

        var domain = value[(at + 1)..];
        if (domain.Length < 3 || !domain.Contains('.')) return false;
        if (domain.StartsWith('.') || domain.EndsWith('.')) return false;

        return true;
    }
}
