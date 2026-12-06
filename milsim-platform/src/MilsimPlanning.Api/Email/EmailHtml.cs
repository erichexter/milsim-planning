using System.Net;
using System.Text;

namespace MilsimPlanning.Api.Email;

/// <summary>
/// Builds email bodies with every piece of user text HTML-encoded. Leader-written subjects and bodies
/// (announcements) must never reach an inbox as raw HTML.
/// </summary>
public static class EmailHtml
{
    public static string Encode(string text) => WebUtility.HtmlEncode(text);

    /// <summary>Plain paragraphs: each input is encoded; line breaks become &lt;br&gt;.</summary>
    public static string Paragraphs(string heading, params string[] paragraphs)
    {
        var sb = new StringBuilder();
        sb.Append("<div style=\"font-family:Inter,Arial,sans-serif;font-size:15px;line-height:1.5;color:#151922\">");
        sb.Append("<h1 style=\"font-size:20px\">").Append(Encode(heading)).Append("</h1>");
        foreach (string p in paragraphs)
            sb.Append("<p>").Append(Encode(p).Replace("\r\n", "\n").Replace("\n", "<br>")).Append("</p>");
        sb.Append("</div>");
        return sb.ToString();
    }
}
