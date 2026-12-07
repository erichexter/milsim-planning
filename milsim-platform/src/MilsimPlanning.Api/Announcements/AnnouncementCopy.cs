using System.Text;
using System.Text.RegularExpressions;

namespace MilsimPlanning.Api.Announcements;

/// <summary>How many SMS parts a text costs.</summary>
public sealed record SmsSize(string Encoding, int Units, int Segments);

/// <summary>The group-text copy, with its size and whether it was cut or is still over the limit.</summary>
public sealed record GroupText(string Text, SmsSize Size, bool Shortened, bool Longer);

/// <summary>
/// The two copies of an announcement a leader pastes by hand (#1035), for the MCP tool
/// <c>draft_announcement</c> (#1036). The web page builds the same copies in
/// <c>web/src/lib/announceCopy.ts</c>; the cases in <c>AnnouncementCopyTests</c> are the same cases,
/// so the two cannot quietly disagree about what a leader pastes.
///
/// Nothing private goes in: the subject, the message, the side's name and the plan link.
/// </summary>
public static partial class AnnouncementCopy
{
    public const int MaxSegments = 2;

    // GSM 03.38: 160 septets in one text, 153 a part. One character outside it switches to UCS-2: 70 and 67.
    private const string GsmBasic =
        "@£$¥èéùìòÇ\nØø\rÅåΔ_ΦΓΛΩΠΨΣΘΞÆæßÉ !\"#¤%&'()*+,-./0123456789:;<=>?¡ABCDEFGHIJKLMNOPQRSTUVWXYZÄÖÑÜ§¿abcdefghijklmnopqrstuvwxyzäöñüà";
    private const string GsmExtended = "^{}\\[~]|€\f";

    public static SmsSize Size(string text)
    {
        int septets = 0;
        foreach (char c in text)
        {
            if (GsmBasic.Contains(c)) septets += 1;
            else if (GsmExtended.Contains(c)) septets += 2;
            else
            {
                int units = text.Length;   // UTF-16 code units; an emoji is two
                return new SmsSize("ucs2", units, units <= 70 ? 1 : (units + 66) / 67);
            }
        }
        return new SmsSize("gsm7", septets, septets <= 160 ? 1 : (septets + 152) / 153);
    }

    /// <summary>Curly quotes, dashes, ellipses and odd spaces swapped for plain ones, so one of them does not quadruple the cost.</summary>
    public static string Plain(string text) => new StringBuilder(text)
        .Replace('‘', '\'').Replace('’', '\'').Replace('‚', '\'').Replace('′', '\'')
        .Replace('“', '"').Replace('”', '"').Replace('„', '"').Replace('″', '"')
        .Replace('–', '-').Replace('—', '-').Replace('−', '-')
        .Replace("…", "...")
        .Replace(' ', ' ').Replace(' ', ' ').Replace(' ', ' ')
        .ToString();

    public static string Facebook(string subject, string body, string sideName, string link) =>
        $"{subject.Trim()}\n\n{body.Trim()}\n\n- {sideName}\n{link}";

    public static GroupText GroupTextFor(string subject, string body, string link)
    {
        string s = Plain(subject.Trim());
        string b = NewLines().Replace(Plain(body.Trim()), " ");
        string full = $"{s}: {b}\n{link}";
        SmsSize fullSize = Size(full);
        if (fullSize.Segments <= MaxSegments) return new GroupText(full, fullSize, false, false);

        string tail = $"... More: {link}";
        string[] words = b.Split(' ');
        for (int n = words.Length - 1; n >= 0; n--)
        {
            string text = $"{s}: {string.Join(' ', words.Take(n))}{tail}".Replace(": ...", "...");
            SmsSize size = Size(text);
            if (size.Segments <= MaxSegments) return new GroupText(text, size, true, false);
        }
        string bare = $"{s}{tail}";
        SmsSize bareSize = Size(bare);
        return new GroupText(bare, bareSize, true, bareSize.Segments > MaxSegments);
    }

    [GeneratedRegex(@"\s*\n\s*")]
    private static partial Regex NewLines();
}
