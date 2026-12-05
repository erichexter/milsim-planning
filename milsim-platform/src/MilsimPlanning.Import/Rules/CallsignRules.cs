using System.Globalization;
using System.Text;

namespace MilsimPlanning.Import.Rules;

/// <summary>
/// One rule everywhere (ADVERSARIAL-REVIEW-2 M3, board R04): a duplicate or unusable callsign never drops the
/// player. It is marked, and the send to Tracking waits until every callsign is unique and storable.
/// Tracking stores callsigns as Latin-1 and rejects anything that looks like an email
/// (TR/CallsignRules.cs:23-28), so both checks happen here, at import, where a leader can still fix them.
/// </summary>
public static class CallsignRules
{
    /// <summary>Tracking's own limit. A longer callsign is cut in the suggestion, not rejected.</summary>
    public const int MaxLength = 32;

    /// <summary>True when Tracking can store this callsign as it stands.</summary>
    public static bool IsStorable(string? callsign)
    {
        if (string.IsNullOrWhiteSpace(callsign)) return true; // Optional at import; G01 requires it before the send.
        var value = callsign.Trim();
        if (value.Length > MaxLength) return false;
        if (LooksLikeEmail(value)) return false;
        return value.All(IsLatin1);
    }

    /// <summary>An email in the callsign column is a mis-mapped column, not a callsign.</summary>
    public static bool LooksLikeEmail(string value) => value.Contains('@');

    private static bool IsLatin1(char c) => c <= 'ÿ';

    /// <summary>
    /// A storable stand-in for a callsign Tracking would reject: strip the diacritics to ASCII, drop what is
    /// left over, and uppercase. "ŻUBR" becomes "ZUBR", which is what R04 shows the leader.
    /// Returns null when nothing usable survives.
    /// </summary>
    public static string? Suggest(string? callsign)
    {
        if (string.IsNullOrWhiteSpace(callsign)) return null;

        var value = callsign.Trim();
        if (LooksLikeEmail(value))
        {
            // Keep the part before the @, which is usually the name they meant.
            value = value[..value.IndexOf('@')];
        }

        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c <= '\u007F') builder.Append(c);
        }

        var folded = builder.ToString().Normalize(NormalizationForm.FormC).Trim().ToUpperInvariant();
        if (folded.Length > MaxLength) folded = folded[..MaxLength].Trim();
        return string.IsNullOrWhiteSpace(folded) ? null : folded;
    }

    /// <summary>
    /// Callsigns are compared without case or surrounding space, so GHOST and ghost are the same callsign.
    /// </summary>
    public static string NormalizeForComparison(string callsign) => callsign.Trim().ToUpperInvariant();
}
