using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;

namespace MilsimPlanning.Api.Share;

/// <summary>
/// What Facebook, Messenger and iMessage read when a leader pastes the join link (#1004).
///
/// <para>A SCRAPER NEVER RUNS JAVASCRIPT. The app is a single page app served from one
/// index.html, so a scraper fetching the join URL sees an empty shell and draws a bare link.
/// These tags are put into that HTML on the server, before it is sent.</para>
/// </summary>
public sealed class ShareService(AppDbContext db)
{
    /// <summary>
    /// The public facts about a side, and nothing else.
    ///
    /// <para>EVERY FIELD HERE GOES TO ANYBODY WHO HAS THE LINK, and to Facebook. The roster,
    /// the counts, the leader's address and the opposing side's leader are NOT here, and must
    /// never be added. A link preview is the least private surface the product has.</para>
    /// </summary>
    public async Task<ShareCard?> CardAsync(string slug, CancellationToken ct)
    {
        var plan = await db.FactionPlans.AsNoTracking()
            .Where(p => p.JoinSlug == slug)
            .Select(p => new { p.SideName, p.SideColor, p.EventName, p.StartsOn, p.FieldName })
            .FirstOrDefaultAsync(ct);

        if (plan is null) return null;

        /* "BLUFOR" is the product's own name for the side a leader plans. The opposing side is
         * OPFOR, and it is not named here at all: a preview is public, and who the other side is
         * can be a thing a leader has not announced. */
        // The C04 board's exact format. Parentheses, not a middle dot.
        string title = $"Join {plan.SideName} (BLUFOR)";

        /* The date a player needs in order to decide, and the field so they know how far it is.
         *
         * NO COUNT, and the C04 board shows one ("36 places left"). A scraper caches the card,
         * so the number is wrong by the time most people read the post. A stale count under a
         * Facebook post is worse than no number: somebody drives to a field believing there is
         * a place for them. Wolf agreed on 2026-12-06 and the board carries a note now. */
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(plan.EventName)) parts.Add(plan.EventName);
        if (plan.StartsOn is DateOnly on) parts.Add(on.ToString("d MMMM yyyy"));
        if (!string.IsNullOrWhiteSpace(plan.FieldName)) parts.Add(plan.FieldName!);

        return new ShareCard(title, string.Join(" · ", parts), plan.SideColor ?? "#2EC4B6");
    }

    /// <summary>
    /// Put the tags into the app's own index.html, in the head, and leave everything else alone.
    ///
    /// <para>The page still boots and renders normally for a person. Only the head grows, so
    /// there is no second copy of the page to keep in step, and no sniffing of who is asking.
    /// Serving a scraper something different from a person is cloaking, and Facebook treats it
    /// as such.</para>
    /// </summary>
    public static string Inject(string indexHtml, ShareCard card, string pageUrl, string imageUrl)
    {
        string tags = string.Join("\n    ",
        [
            $"<meta property=\"og:type\" content=\"website\">",
            $"<meta property=\"og:title\" content=\"{E(card.Title)}\">",
            $"<meta property=\"og:description\" content=\"{E(card.Description)}\">",
            $"<meta property=\"og:url\" content=\"{E(pageUrl)}\">",
            $"<meta property=\"og:image\" content=\"{E(imageUrl)}\">",
            $"<meta property=\"og:image:width\" content=\"{PreviewImage.Width}\">",
            $"<meta property=\"og:image:height\" content=\"{PreviewImage.Height}\">",
            $"<meta name=\"twitter:card\" content=\"summary_large_image\">",
            $"<meta name=\"twitter:title\" content=\"{E(card.Title)}\">",
            $"<meta name=\"twitter:description\" content=\"{E(card.Description)}\">",
            $"<meta name=\"twitter:image\" content=\"{E(imageUrl)}\">",
        ]);

        int head = indexHtml.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        /* No head means a build that changed shape. Returning the page unchanged loses the
         * preview; throwing loses the page. A leader would rather have a plain link than a
         * white screen. */
        if (head < 0) return indexHtml;

        return indexHtml[..head] + "    " + tags + "\n  " + indexHtml[head..];
    }

    /// <summary>
    /// A side name is whatever the leader typed, and it lands inside an HTML attribute.
    /// </summary>
    private static string E(string? value) => WebUtility.HtmlEncode(value ?? "");
}

public sealed record ShareCard(string Title, string Description, string SideColor);
