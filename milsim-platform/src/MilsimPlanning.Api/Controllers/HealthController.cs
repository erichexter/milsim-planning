using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;

using MilsimPlanning.Api.Auth;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// <c>GET /plan/api/health</c>: for the publish script, the heartbeat and the tunnel check. Anonymous and
/// says nothing secret: 200 when the database answers, 503 when it does not. Tracking's state is
/// reported but does not fail the check (Planning can still serve its pages while Tracking restarts).
/// </summary>
[ApiController]
[Route("api/health")]
[AllowAnonymous]
public sealed class HealthController(
    AppDbContext db,
    IHttpClientFactory httpFactory,
    IConfiguration config,
    Files.LocalFileService files,
    Auth.TrackingMeta meta,
    Send.SenderTokenKeys tokenKeys,
    TimeProvider clock) : ControllerBase
{
    public static string Version => typeof(HealthController).Assembly.GetName().Version?.ToString() ?? "0";

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        bool database;
        try { database = await db.Database.CanConnectAsync(ct); }
        catch { database = false; }

        string tracking = "unknown";
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            HttpClient http = httpFactory.CreateClient("tracking-health");
            http.BaseAddress = new Uri(config["Tracking:BaseUrl"] ?? "http://127.0.0.1:5199/");
            using HttpResponseMessage res = await http.GetAsync("meta", cts.Token);
            tracking = res.IsSuccessStatusCode ? "ok" : "error";
        }
        catch { tracking = "unreachable"; }

        /* Name the missing feature here (#972), because this is where somebody looks when Planning
         * is refusing every sign-in. "tracking: ok" was true in the narrow sense -- /meta answered --
         * while Planning could not verify a single person, which is the least useful kind of true. */
        if (tracking == "ok" && await meta.IsMissingAsync(TrackingMeta.FeatureMe, ct))
            tracking = $"missing: {TrackingMeta.FeatureMe}";

        // The files folder is WRITTEN to, not just looked at. In production it is a volume owned by the
        // host user while the container runs as uid 1654, so it can be mounted, present and unwritable --
        // and every upload then fails with a 500 while this check reports a healthy release
        // (M0 review M4). A release that cannot store a briefing attachment is not healthy.
        string filesState = files.ProbeWritableCached(clock.GetUtcNow());

        // The sender-token key ring (#1267). Where the deployment requires persistent keys, a release with no
        // key folder, or one it cannot write, cannot seal a sender's token: every send then stops. That is
        // not healthy, so publish.sh rolls it back. With keys not required (development) "memory" is fine.
        string keysState = tokenKeys.Probe();
        bool keysOk = keysState == "ok" || (keysState == "memory" && !tokenKeys.RequirePersistent);

        // The deleted-account feed (#1127). Without its key, an account deleted in Tracking keeps its
        // Planning data, and nothing else shows it. Reported here; publish.sh refuses a release without the
        // key, so this does not fail the check (a dev server has no feed). Never shows the key itself.
        string accountFeed = string.IsNullOrWhiteSpace(config[Accounts.TrackingDeletionFeed.KeyConfig]) ? "off" : "on";

        /* A release that cannot check a single sign-in is not healthy, whatever else works. */
        bool ok = database && filesState == "ok" && keysOk && !tracking.StartsWith("missing:", StringComparison.Ordinal);
        var body = new
        {
            status = ok ? "ok" : "error",
            database = database ? "ok" : "error",
            files = filesState,
            keys = keysState,
            tracking,
            account_feed = accountFeed,
            version = Version,
        };
        return ok ? Ok(body) : StatusCode(StatusCodes.Status503ServiceUnavailable, body);
    }
}
