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

    /// <summary>
    /// The next free form of a slug: <c>raven-kestrel-ridge</c>, then <c>-2</c>, <c>-3</c>.
    ///
    /// <para>A number, not a random suffix. Two sides of the same event are a normal case, and the
    /// leader has to read this out loud.</para>
    /// </summary>
    public static string NextFree(string wanted, IReadOnlySet<string> taken)
    {
        if (!taken.Contains(wanted)) return wanted;
        for (int n = 2; n < 1000; n++)
        {
            string candidate = Trim($"{wanted}-{n}");
            if (!taken.Contains(candidate)) return candidate;
        }
        // A thousand sides of one event is not a real case, so a readable name stops mattering.
        string fallback = $"{wanted}-{Guid.NewGuid():N}";
        return Trim(fallback.Length > MaxLength ? fallback[..MaxLength] : fallback);
    }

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
