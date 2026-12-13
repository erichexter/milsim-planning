namespace MilsimPlanning.Api.Infrastructure;

/// <summary>
/// THE ONE RULE FOR THE TWO STORE LINKS (#1385). <c>Send:AppStoreUrl</c> and <c>Send:PlayStoreUrl</c>, set in
/// planning.env. The player email (PlayerEmailService) and the join pages (P04, the player page) read them here,
/// so the two cannot disagree. Both must be absolute https addresses; otherwise there are no links at all, because
/// one link and a missing one, or a link that does not open, is worse than none.
/// </summary>
public static class StoreLinks
{
    public sealed record Links(string AppStore, string PlayStore);

    public static Links? Read(IConfiguration config)
    {
        string? apple = config["Send:AppStoreUrl"], google = config["Send:PlayStoreUrl"];
        return Ok(apple) && Ok(google) ? new Links(apple!, google!) : null;
    }

    private static bool Ok(string? u) => Uri.TryCreate(u, UriKind.Absolute, out Uri? x) && x.Scheme == Uri.UriSchemeHttps;
}
