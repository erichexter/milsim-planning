using System.Text;
using System.Text.RegularExpressions;

namespace MilsimPlanning.Api.Recruiting;

/// <summary>
/// The readable part of a join link: <c>raven-kestrel-ridge</c> (#1003).
/// </summary>
public static partial class JoinSlug
{
    public const int MaxLength = 80;

    [GeneratedRegex(@"[^a-z0-9]+")] private static partial Regex NotSlug();
    [GeneratedRegex(@"-{2,}")] private static partial Regex Runs();

    /// <summary>
    /// A slug from the side name and the event name, as the board shows: Task Force Raven at
    /// OP: KESTREL RIDGE becomes <c>raven-kestrel-ridge</c>.
    ///
    /// <para>Readable on purpose. It is pasted into a Facebook group and a group text, where a
    /// random string looks like spam and nobody clicks it.</para>
    /// </summary>
    public static string From(string sideName, string eventName)
    {
        string side = Simplify(sideName);
        string op = Simplify(eventName);

        /* Words that say nothing about WHICH side this is. "Task Force Raven" and "Task Force
         * Viper" would otherwise share a prefix and differ only at the end, which is exactly where
         * a reader stops looking. */
        foreach (string noise in new[] { "task-force-", "operation-", "op-", "the-" })
        {
            if (side.StartsWith(noise, StringComparison.Ordinal)) side = side[noise.Length..];
            if (op.StartsWith(noise, StringComparison.Ordinal)) op = op[noise.Length..];
        }

        string slug = string.Join('-', new[] { side, op }.Where(s => s.Length > 0));
        if (slug.Length == 0) slug = "join";
        return Trim(slug);
    }

    /// <summary>Length of the random tail. 6 of 31 letters and digits is about 30 bits.</summary>
    public const int SuffixLength = 6;

    /* No 0/o, 1/l/i. The leader reads this out loud and people type it by hand. */
    private const string Alphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    /// <summary>
    /// The link to hand out: <c>raven-kestrel-ridge-k7m2xq</c> (M7, review of #1019).
    ///
    /// <para>The readable part is public words: anybody who knows the event and the side name can
    /// guess it. A guessable link reads as an invitation, and it also opens the open-places list,
    /// so the tail is random. It comes from the OS random generator, not <c>Random</c>, because
    /// the tail is the only secret in the link. The old "-2, -3" numbering is gone: a random tail
    /// is already unique, and a number on the end is easy to guess.</para>
    /// </summary>
    public static string NextFree(string wanted, IReadOnlySet<string> taken)
    {
        // Cut the readable part, not the tail, so the tail always fits.
        string stem = Trim(wanted.Length > MaxLength - SuffixLength - 1
            ? wanted[..(MaxLength - SuffixLength - 1)] : wanted);

        // A clash on 30 random bits is a one-in-a-billion event. Loop anyway; the column is unique.
        while (true)
        {
            string candidate = $"{stem}-{RandomTail()}";
            if (!taken.Contains(candidate)) return candidate;
        }
    }

    private static string RandomTail() =>
        System.Security.Cryptography.RandomNumberGenerator.GetString(Alphabet, SuffixLength);

    private static string Simplify(string s)
    {
        string lower = s.Trim().ToLowerInvariant();
        StringBuilder sb = new(lower.Length);
        foreach (char c in lower.Normalize(NormalizationForm.FormD))
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c)
                != System.Globalization.UnicodeCategory.NonSpacingMark) sb.Append(c);
        return Trim(NotSlug().Replace(sb.ToString(), "-"));
    }

    private static string Trim(string s)
    {
        s = Runs().Replace(s, "-").Trim('-');
        if (s.Length > MaxLength) s = s[..MaxLength].TrimEnd('-');
        return s;
    }
}
