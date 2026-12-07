using System.Text.RegularExpressions;

namespace MilsimPlanning.Api.Briefing;

/// <summary>
/// "Markdown without raw HTML" (B01, #1023; "Raw HTML stripped", #1026). A briefing is Markdown, and the
/// same text is read by the web page, by a printed copy and by BLUFOR Tracking's own renderers. Not every
/// one of those is as careful about a pasted <c>&lt;script&gt;</c> as ours, so the tags are removed once,
/// when the text is WRITTEN, whichever door it came in by: the web editor, an assistant, or a copied plan.
///
/// <para>Stripped means the tag goes and its text stays: <c>&lt;b&gt;Hold&lt;/b&gt;</c> becomes <c>Hold</c>.
/// A Markdown autolink such as <c>&lt;https://example.com&gt;</c> is not HTML and is kept. A bare "&lt;" in
/// prose ("&lt;3", "5 &lt; 10") is kept too, because it does not open a tag.</para>
/// </summary>
public static partial class MarkdownText
{
    // A comment, a doctype or processing instruction, or an opening or closing tag.
    [GeneratedRegex(@"<!--.*?-->|<[!?][^>]*>|</?[A-Za-z][^>]*>", RegexOptions.Singleline)]
    private static partial Regex Html();

    // <scheme:rest> or <someone@host>: CommonMark's two autolink forms.
    [GeneratedRegex(@"^<(?:[A-Za-z][A-Za-z0-9+.\-]{1,31}:[^\s<>]*|[^\s@<>]+@[^\s@<>]+)>$")]
    private static partial Regex Autolink();

    /// <summary>The text with raw HTML removed. Null stays null.</summary>
    public static string? StripHtml(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        /* Repeat until nothing changes. One pass over "<scr<b>ipt>" removes "<b>" and leaves "<script>",
         * which is exactly the tag the first pass was meant to remove. The bound only stops a hostile
         * input from looping for long; each pass shortens the text, so it ends on its own. */
        string current = text;
        for (int i = 0; i < 8; i++)
        {
            string next = Html().Replace(current, m => Autolink().IsMatch(m.Value) ? m.Value : "");
            if (next == current) break;
            current = next;
        }
        return current;
    }
}
