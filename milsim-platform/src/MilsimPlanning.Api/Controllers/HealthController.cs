using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// <c>GET /plan/api/health</c>: for the publish script, the heartbeat and the tunnel check. Anonymous and
/// says nothing secret: 200 when the database answers, 503 when it does not. Tracking's state is
/// reported but does not fail the check (Planning can still serve its pages while Tracking restarts).
/// </summary>
[ApiController]
[Route("api/health")]
[AllowAnonymous]
public sealed class HealthController(AppDbContext db, IHttpClientFactory httpFactory, IConfiguration config) : ControllerBase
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

        var body = new { status = database ? "ok" : "error", database = database ? "ok" : "error", tracking, version = Version };
        return database ? Ok(body) : StatusCode(StatusCodes.Status503ServiceUnavailable, body);
    }
}
