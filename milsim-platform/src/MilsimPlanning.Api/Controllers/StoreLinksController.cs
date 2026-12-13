using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// <c>GET /plan/api/store-links</c>: the App Store and Google Play links for "Get BLUFOR Tracking" (P04, #1385).
/// Anonymous, because the join page is open to somebody who is not signed in. Both null when the server has none:
/// the page then shows no card, and the log says why with a code.
/// </summary>
[ApiController]
[Route("api/store-links")]
[AllowAnonymous]
public sealed class StoreLinksController(IConfiguration config, ILogger<StoreLinksController> log) : ControllerBase
{
    [HttpGet]
    public StoreLinksView Get()
    {
        StoreLinks.Links? links = StoreLinks.Read(config);
        if (links is null) log.LogWarning("storeLinks.notConfigured: Send__AppStoreUrl or Send__PlayStoreUrl is missing or not https");
        Response.Headers.CacheControl = "public, max-age=300";
        return new StoreLinksView(links?.AppStore, links?.PlayStore);
    }
}

public sealed record StoreLinksView(string? AppStore, string? PlayStore);
