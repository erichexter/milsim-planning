namespace MilsimPlanning.Api.Infrastructure;

/// <summary>
/// THE ONE MEANING OF <c>Planning:PublicBaseUrl</c> (#1270, REVIEW-M1B m15).
///
/// <para>It is the address of Planning's own pages, <b>including</b> the "/plan" prefix:
/// <c>https://blufor.hexception.com/plan</c> in <c>deploy/wolf-prime/compose.yml</c>. The web app's router
/// uses basename "/plan", the MCP resource is built from it, and Tracking's accepted prefix ends in "/plan/".
/// Code that added "/plan" again gave "/plan/plan/…", a link that returns 404. Build every link from this
/// helper so there is one place to get it right.</para>
///
/// <para>Tracking's pages (the help page) live beside Planning at the site root, not under "/plan", so
/// <see cref="SiteRoot"/> strips the prefix instead of each caller guessing.</para>
/// </summary>
public static class PublicUrls
{
    private const string Prefix = "/plan";

    /// <summary>
    /// Planning's base: ends in "/plan" exactly one time, no trailing slash. The configured value, else
    /// <paramref name="fallback"/> (the request's origin), else empty.
    ///
    /// <para>#1381: a base with or without "/plan", and with or without a trailing slash, gives the same
    /// value. The web app's router has basename "/plan" on every host, so the prefix is always needed and
    /// always needed once. A caller adds only the page path after it, never "/plan" again.</para>
    /// </summary>
    public static string PlanBase(IConfiguration config, string? fallback = null)
    {
        string? configured = config["Planning:PublicBaseUrl"];
        string b = (string.IsNullOrWhiteSpace(configured) ? fallback ?? string.Empty : configured).Trim().TrimEnd('/');
        if (b.Length == 0) return b;
        return b.EndsWith(Prefix, StringComparison.Ordinal) ? b : b + Prefix;
    }

    /// <summary>The site root, where Tracking's pages live: <see cref="PlanBase"/> without its "/plan" suffix.</summary>
    public static string SiteRoot(IConfiguration config, string? fallback = null)
    {
        string b = PlanBase(config, fallback);
        return b.EndsWith(Prefix, StringComparison.Ordinal) ? b[..^Prefix.Length] : b;
    }

    /// <summary>
    /// Tracking's help page "Download the map before you go" (T7, airsoft-app #45). One builder for the reminder
    /// email and the first order, so the two cannot drift. Empty when no base is configured: a relative link in
    /// a phone's order list leads nowhere, so a caller leaves the link out instead.
    /// </summary>
    public static string HelpDownloadMap(IConfiguration config)
    {
        string root = SiteRoot(config);
        return root.Length == 0 ? string.Empty : $"{root}/airsoft/help/download-map";
    }

    public static string PlanPage(string planBase, Guid planId) => $"{planBase}/plans/{planId:D}";
    public static string JoinPage(string planBase, string slug) => $"{planBase}/join/{slug}";
    /// <summary>A field event's public sign-up page, K03 (#1090).</summary>
    public static string SignUpPage(string planBase, Guid eventId) => $"{planBase}/events/{eventId:D}/sign-up";
    /// <summary>A co-leader invitation's accept page, A05 (#1010). The token is the whole secret.</summary>
    public static string StaffInvitePage(string planBase, string token) => $"{planBase}/staff-invite/{token}";
}
