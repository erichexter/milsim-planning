using System.Globalization;
using System.Text.RegularExpressions;
using MilsimPlanning.Import.Rules;

namespace MilsimPlanning.Import.Readers;

/// <summary>One line kept from a paste.</summary>
internal sealed record PastedPerson
{
    public required string Name { get; init; }
    public string? Email { get; init; }
    public string? DiscordName { get; init; }

    /// <summary>
    /// The club shown under the person's name. Settable because it arrives on the NEXT line: Facebook
    /// writes "Going · Bravo-6 Airsoft" beneath the name it belongs to.
    /// </summary>
    public string? Team { get; set; }

    public required int SourceLine { get; init; }
}

/// <summary>
/// Pulls names out of a paste that was never meant to be a file: a Facebook event's "Going" list, a group
/// post's comments, or a group chat. The acceptance test is exact — 222 lines of a Going list give 64 names
/// (BUILD-PLAN) — so the rule is: drop what is certainly chrome, keep what still looks like a person.
///
/// The engine errs toward keeping a line. A wrong name is visible on the Check screen and a leader can remove
/// it; a dropped friend is invisible, and that is the failure that hurts (ADVERSARIAL-REVIEW-2 M1).
/// </summary>
internal static partial class PasteReader
{
    // ---------------------------------------------------------------------------------------------
    // Noise vocabulary.
    //
    // Each category is its own named list so a real, redacted paste can be matched against it and a
    // missing phrase is a one-line change (Wolf, 2026-12-05 answer 7). 222 -> 64 on the Facebook
    // fixture is a DESIGN figure, not a contract: it proves the categories work together, and it is
    // expected to move when a genuine sample arrives.
    // ---------------------------------------------------------------------------------------------

    /// <summary>Where the person sits in the event list.</summary>
    internal static readonly string[] ListState =
        ["going", "interested", "invited", "maybe", "went", "can't go", "cant go", "going to", "attending"];

    /// <summary>Buttons that sit beside a name.</summary>
    internal static readonly string[] ActionButtons =
    [
        "message", "add friend", "friends", "follow", "following", "respond", "invite", "remove",
        "confirm", "like", "reply", "share", "comment", "write a comment", "add to story", "hide",
    ];

    /// <summary>Badges a group or page hangs on a member.</summary>
    internal static readonly string[] Badges =
    [
        "admin", "moderator", "top fan", "top contributor", "group expert", "author", "admin · author",
        "verified", "owner", "bot",
    ];

    /// <summary>Chrome that belongs to the page, not to any person.</summary>
    internal static readonly string[] Navigation =
    [
        "see more", "see less", "see all", "show more", "load more", "view more comments",
        "view previous comments", "more", "search", "guests", "event", "details", "discussion",
        "about", "all", "suggested", "suggested for you", "most relevant", "newest", "edited",
    ];

    /// <summary>Status words a chat puts under a message.</summary>
    internal static readonly string[] ChatStatus =
    [
        "delivered", "read", "sent", "seen", "you", "today", "yesterday", "typing",
        "unsent a message", "you sent", "reacted to your message", "joined the group",
        "left the group", "added to the group", "changed the group photo", "all reactions",
    ];

    /// <summary>Presence words from a Discord member list.</summary>
    internal static readonly string[] DiscordPresence =
        ["online", "offline", "idle", "do not disturb", "members", "streaming", "in a voice channel"];

    /// <summary>Every category at once. Add a phrase to the category it belongs to, not here.</summary>
    private static readonly HashSet<string> ChromeLines =
        new(ListState.Concat(ActionButtons).Concat(Badges).Concat(Navigation)
                     .Concat(ChatStatus).Concat(DiscordPresence), StringComparer.OrdinalIgnoreCase);

    /// <summary>A line that is only a count of something, for example "2 mutual friends" or "14 comments".</summary>
    [GeneratedRegex(@"^\s*\d+[\d,.]*\s*(k|m)?\s+(mutual friend|mutual|friend|comment|repl|reaction|like|member|"
        + @"other|going|interested|attending|people|person|guest|invited|share|view)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CountLine();

    /// <summary>"3h", "2 d", "15m", "Just now", "3 hours ago", "December 4 at 7:12 PM".</summary>
    [GeneratedRegex(@"^\s*(just now|\d+\s*[smhdwy]|\d+\s+(second|minute|hour|day|week|month|year)s?\s+ago|"
        + @"(mon|tue|wed|thu|fri|sat|sun)[a-z]*\s*\d*|"
        + @"(jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\s+\d{1,2}.*)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TimestampLine();

    /// <summary>"View 3 more replies", "View all 12 comments", "Hide 4 replies".</summary>
    [GeneratedRegex(@"^\s*(view|hide|show|see)\s+(all\s+)?\d*\s*(more\s+)?(repl|comment|answer)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ViewMoreLine();

    /// <summary>A separator line of dots, bullets or dashes.</summary>
    [GeneratedRegex(@"^[\s\p{P}\p{S}]+$", RegexOptions.CultureInvariant)]
    private static partial Regex PunctuationOnly();

    /// <summary>Facebook joins chrome with a middle dot: "Like · Reply · 3h".</summary>
    private static readonly char[] ChromeSeparators = ['·', '•', '|'];

    /// <summary>
    /// A Discord member line: "Sam Patel (duke)" or "Sam Patel — duke#2231".
    ///
    /// A bare hyphen only counts when it has space around it. Without that rule a hyphenated surname is
    /// torn in half: "Ana Ruiz-Lopez" became the name "Ana Ruiz" with the Discord handle "Lopez", which
    /// changes the person's name, feeds the name-plus-Discord identity rule, and counts toward the vote
    /// that decides whether the paste is a Discord list at all (ADVERSARIAL REVIEW M5).
    /// </summary>
    [GeneratedRegex(@"^(?<name>.+?)\s*(?:[\(\[]\s*(?<handle>[A-Za-z0-9._#]{2,32})\s*[\)\]]?"
        + @"|\s[—–-]\s*(?<handle>[A-Za-z0-9._#]{2,32}))\s*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex NameWithHandle();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex EmailAnywhere();

    internal static List<PastedPerson> Read(string text, int maxRows)
    {
        var people = new List<PastedPerson>();
        if (string.IsNullOrWhiteSpace(text)) return people;

        var lines = DelimitedReader.StripBom(text).Split('\n');
        for (var i = 0; i < lines.Length && people.Count < maxRows; i++)
        {
            var line = Clean(lines[i]);
            if (line.Length == 0) continue;
            if (IsChrome(line)) continue;

            // "Going · Bravo-6 Airsoft" is the previous person's club, not a person. C03c shows exactly
            // this line kept as the team. Without the rule it became a player named after the whole line,
            // and the fixture never caught it because its only such line is "Going · 2 mutual friends",
            // whose remainder is itself chrome (ADVERSARIAL REVIEW M6).
            var attached = StateWithRemainder(line);
            if (attached is not null)
            {
                if (people.Count > 0) people[^1].Team ??= attached;
                continue;
            }

            var email = EmailAnywhere().Match(line);
            if (email.Success)
            {
                // "Sam Patel <sam.p@example.com>" or a bare address on its own line. The brackets and
                // separators that held the address are dropped with it, or they end up inside the name.
                var withoutEmail = Clean(line.Replace(email.Value, " ", StringComparison.OrdinalIgnoreCase))
                    .Trim(' ', '<', '>', '(', ')', '[', ']', ',', ';', ':', '-', '–', '—', '|', '"', '\'')
                    .Trim();
                var name = IsPersonName(withoutEmail) ? withoutEmail : NameFromEmail(email.Value);
                people.Add(new PastedPerson { Name = name, Email = email.Value, SourceLine = i + 1 });
                continue;
            }

            // A chat line is "Sam Patel: what time do we meet?" — keep the speaker, drop the message.
            var colon = line.IndexOf(':');
            if (colon > 1 && colon <= 40)
            {
                var speaker = Clean(line[..colon]);
                if (IsPersonName(speaker) && line.Length > colon + 1)
                {
                    people.Add(new PastedPerson { Name = speaker, SourceLine = i + 1 });
                    continue;
                }
            }

            var handled = NameWithHandle().Match(line);
            if (handled.Success)
            {
                var name = Clean(handled.Groups["name"].Value);
                if (IsPersonName(name))
                {
                    people.Add(new PastedPerson
                    {
                        Name = name,
                        DiscordName = handled.Groups["handle"].Value.Trim(),
                        SourceLine = i + 1,
                    });
                    continue;
                }
            }

            if (IsPersonName(line)) people.Add(new PastedPerson { Name = line, SourceLine = i + 1 });
        }

        return people;
    }

    /// <summary>Strips emoji, zero-width marks and repeated spaces, and trims list bullets.</summary>
    internal static string Clean(string line)
    {
        var chars = new List<char>(line.Length);
        foreach (var c in line)
        {
            if (c is '\r' or '﻿' or '​' or '‌' or '‍' or '⁠') continue;
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category is UnicodeCategory.OtherSymbol or UnicodeCategory.PrivateUse
                or UnicodeCategory.Surrogate or UnicodeCategory.Format) continue;
            chars.Add(c);
        }

        var cleaned = new string(chars.ToArray())
            .Replace('\t', ' ')
            .Trim()
            .TrimStart('-', '*', '•', '·', '–', '—', ' ')
            .Trim();

        return string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// For a line like "Going · Bravo-6 Airsoft", returns the part after the list-state word. Returns null
    /// when the line is not of that shape, or when the remainder is itself chrome (so "Going · 2 mutual
    /// friends" is dropped rather than becoming a club).
    /// </summary>
    private static string? StateWithRemainder(string line)
    {
        if (line.IndexOfAny(ChromeSeparators) < 0) return null;

        var parts = line.Split(ChromeSeparators,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2) return null;
        if (!ListState.Contains(parts[0], StringComparer.OrdinalIgnoreCase)) return null;

        var rest = parts.Skip(1).Where(p => !IsChrome(p)).ToList();
        if (rest.Count == 0) return null;

        var team = string.Join(" ", rest).Trim();
        return team.Length is >= 2 and <= 60 ? team : null;
    }

    private static bool IsChrome(string line)
    {
        if (ChromeLines.Contains(line)) return true;
        if (CountLine().IsMatch(line)) return true;
        if (TimestampLine().IsMatch(line)) return true;
        if (ViewMoreLine().IsMatch(line)) return true;
        if (PunctuationOnly().IsMatch(line)) return true;

        // "Like · Reply · 3h" and friends: chrome once the separators are split away.
        if (line.IndexOfAny(ChromeSeparators) >= 0)
        {
            var parts = line.Split(ChromeSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length > 1 && parts.All(p => ChromeLines.Contains(p) || CountLine().IsMatch(p) || TimestampLine().IsMatch(p)))
                return true;
        }

        return false;
    }

    /// <summary>
    /// A line is taken for a person's name when it is short, mostly letters, and has one to five words.
    /// It is a shape test, not a dictionary: names from anywhere must pass.
    /// </summary>
    internal static bool IsPersonName(string line)
    {
        if (line.Length is < 2 or > 60) return false;
        if (line.EndsWith('?') || line.EndsWith('!')) return false;        // a question is not a name

        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is < 1 or > 5) return false;

        var letters = line.Count(char.IsLetter);
        if (letters < 2) return false;
        if (letters < line.Length / 2) return false;                        // mostly punctuation or digits
        if (line.Count(char.IsDigit) > 4) return false;                     // phone numbers, counts

        if (ChromeLines.Contains(line)) return false;

        // At least one word must start with a letter.
        return words.Any(w => w.Length > 0 && char.IsLetter(w[0]));
    }

    private static string NameFromEmail(string email)
    {
        var local = email[..email.IndexOf('@')];
        var parts = local.Split(['.', '_', '-', '+'], StringSplitOptions.RemoveEmptyEntries);
        var titled = parts
            .Where(p => p.Any(char.IsLetter))
            .Select(p => char.ToUpperInvariant(p[0]) + p[1..].ToLowerInvariant());
        var name = string.Join(' ', titled).Trim();
        return name.Length == 0 ? local : name;
    }

    /// <summary>True when the text looks like a paste rather than a file with a header row.</summary>
    internal static bool LooksLikePaste(string text)
    {
        // Raw lines, because Clean turns tabs into spaces and a tab is the delimiter of a spreadsheet paste.
        var raw = text.Split('\n').Where(l => l.Trim().Length > 0).Take(50).ToList();
        if (raw.Count == 0) return false;

        var lines = raw.Select(Clean).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0) return false;

        // Interface lines are the one signal a file never produces.
        if (lines.Count(IsChrome) >= 3) return true;

        // A delimited file carries its separator on nearly every line. One ragged or trailing line is allowed.
        var delimiter = DelimitedReader.SniffDelimiter(text);
        var withDelimiter = raw.Count(l => l.Contains(delimiter));
        if (raw.Count >= 2 && withDelimiter >= raw.Count - 1) return false;

        // Otherwise the lines stand alone, which is what a paste looks like.
        return true;
    }
}
