using System.Security.Cryptography;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Authorization;
using MilsimPlanning.Api.Email;

namespace MilsimPlanning.Api.Infrastructure;

public static class Middleware
{
    /// <summary>
    /// The CSP that BUILD-PLAN risk 3 makes an M0 gate. Planning and Tracking web share one origin and one
    /// localStorage session, so an injected script on either page could read the token. Nothing inline may
    /// run: no inline scripts, no eval, no inline style elements, no third-party origins, no framing.
    ///
    /// <para><b>ONE EXCEPTION: THE MAP TILE HOST</b> (#1028, option C agreed by Wolf). The map editor draws
    /// satellite and street tiles from <see cref="MapTileHost"/>, so that one host may serve images and
    /// answer fetches. It may run nothing. MapLibre's worker comes from Planning's own origin (its CSP
    /// build), so no blob: script or worker is allowed either. A leader's own "Event map" URL could be any
    /// host, so Planning saves it and never loads it; Tracking shows it.</para>
    /// </summary>
    public const string MapTileHost = "https://tiles.hexception.com";

    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob: " + MapTileHost + "; font-src 'self'; " +
        "connect-src 'self' " + MapTileHost + "; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (ctx, next) =>
        {
            ctx.Response.OnStarting(() =>
            {
                var h = ctx.Response.Headers;
                h.ContentSecurityPolicy = ContentSecurityPolicy;
                h.XContentTypeOptions = "nosniff";
                h.XFrameOptions = "DENY";
                h["Referrer-Policy"] = "same-origin";
                h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
                h["Cross-Origin-Opener-Policy"] = "same-origin";
                if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/mcp"))
                    h.CacheControl = "no-store";
                /* NO-TRANSFORM ON EVERY PAGE (#1109). Cloudflare puts its Web Analytics script into
                 * the HTML it passes to a browser. The CSP above blocks that script, so each page
                 * load logged one violation. Allowing the script would add a third-party origin
                 * that runs, which this CSP exists to refuse. "no-transform" tells the proxy to
                 * pass the page unchanged, so nothing is injected and the CSP stays strict.
                 *
                 * This runs when the response starts, after the static files, the fallback and
                 * the join page have each set their own Cache-Control. So one rule covers all
                 * HTML, and keeps the value each of them chose ("no-cache"). */
                if (ctx.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
                    h.CacheControl = WithNoTransform(h.CacheControl.ToString());
                return Task.CompletedTask;
            });
            await next();
        });

    /// <summary>Adds "no-transform" to a Cache-Control value, once, and keeps what was there.</summary>
    public static string WithNoTransform(string cacheControl)
    {
        if (string.IsNullOrWhiteSpace(cacheControl)) return "no-transform";
        bool present = cacheControl.Split(',', StringSplitOptions.TrimEntries)
            .Any(d => d.Equals("no-transform", StringComparison.OrdinalIgnoreCase));
        return present ? cacheControl : cacheControl + ", no-transform";
    }

    /// <summary>A refusal the caller can act on, as the REST API and the MCP tools both answer it.</summary>
    public sealed record RefusalAnswer(int Status, string Reason, string Error, TimeSpan? RetryAfter);

    /// <summary>
    /// The service exceptions that are answers, not faults. ONE MAPPING for the REST API and the MCP
    /// tools, so an assistant and the browser get the same reason for the same refusal (BUILD-PLAN 3.3).
    /// Null for anything else, which stays a 500.
    /// </summary>
    public static RefusalAnswer? Refusal(Exception ex) => ex switch
    {
        PlanNotFoundException => new(404, "notFound", "That plan does not exist, or you do not have access to it.", null),
        InteractiveSessionRequiredException => new(403, "interactiveOnly", ex.Message, null),
        ForbiddenException => new(403, "forbidden", ex.Message, null),
        ApiProblemException p => new(p.Status, p.Reason, p.Message, p.RetryAfter),
        _ => null,
    };

    /// <summary>Turns the service exceptions into <c>{ error, reason }</c> answers. Anything else is a 500 with an error id (O05).</summary>
    public static IApplicationBuilder UseProblemAnswers(this IApplicationBuilder app) =>
        app.Use(async (ctx, next) =>
        {
            try
            {
                await next();
            }
            catch (Exception ex) when (!ctx.Response.HasStarted && ex is not OperationCanceledException)
            {
                (int status, string reason, string error, TimeSpan? retry) = ex switch
                {
                    _ when Refusal(ex) is { } known => (known.Status, known.Reason, known.Error, known.RetryAfter),
                    /* Tracking answered and is simply too old. No Retry-After and no "try again":
                     * retrying cannot fix a missing endpoint, and saying so sent people round the
                     * same loop for as long as that version stayed deployed (#972). */
                    TrackingFeatureMissingException missing => (503, "trackingTooOld", $"BLUFOR Tracking is missing '{missing.Feature}', so sign-ins cannot be checked. Tracking needs updating.", (TimeSpan?)null),
                    TrackingUnavailableException => (503, "trackingUnavailable", "BLUFOR could not be reached. Try again in a moment.", TimeSpan.FromSeconds(5)),
                    EmailSendException => (502, "emailFailed", "The email could not be sent. Try again in a moment.", null),
                    _ => (500, "serverError", "Something went wrong on our side. Nothing was changed.", null),
                };

                string? errorId = null;
                if (status >= 500)
                {
                    errorId = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
                    errorId = $"{errorId[..4]}-{errorId[4..]}";
                    ILogger log = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Planning.Errors");
                    // A bug gets its stack; an outside system being down (Tracking 503, email 502) gets one line.
                    if (status == 500) log.LogError(ex, "Request failed ({ErrorId}) {Method} {Path}", errorId, ctx.Request.Method, ctx.Request.Path);
                    else log.LogWarning("Request failed ({ErrorId}) {Method} {Path}: {Reason}", errorId, ctx.Request.Method, ctx.Request.Path, reason);
                }

                ctx.Response.Clear();
                ctx.Response.StatusCode = status;
                if (retry is { } r) ctx.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(r.TotalSeconds)).ToString();
                await ctx.Response.WriteAsJsonAsync(new { error, reason, errorId });
            }
        });

    /// <summary>
    /// What an API token (a script or an AI assistant) may not do, once for every route: write with a
    /// "read" token (MCP is the exception: every MCP call is a POST, so write tools check the scope
    /// themselves), or touch the interactive-only account routes (email confirmation, tokens, account
    /// deletion). A Planning token (<c>bpt_…</c>) reaches only <c>/mcp</c>.
    /// </summary>
    public static IApplicationBuilder UseApiTokenScopeGate(this IApplicationBuilder app) =>
        app.Use(async (ctx, next) =>
        {
            if (ctx.User.FindFirst(PlanningClaims.Via)?.Value != PlanningClaims.ViaApiToken) { await next(); return; }

            if (ctx.Request.Path.StartsWithSegments("/api/account/email-confirmation"))
                throw new InteractiveSessionRequiredException();

            /* Making and revoking tokens (#1015), and deleting the account (#1012), are a person's
             * decisions. A token that could make tokens could outlive its own revocation. */
            if (ctx.Request.Path.StartsWithSegments("/api/account/tokens")
                || (HttpMethods.IsDelete(ctx.Request.Method) && ctx.Request.Path.Equals("/api/account")))
                throw new InteractiveSessionRequiredException();

            /* LEAST PRIVILEGE (#1015). A Planning token is made for one job, an AI assistant at
             * /plan/mcp, so it reaches only that. The REST API stays the browser's. */
            if (ctx.User.FindFirst(PlanningClaims.TokenKind)?.Value == PlanningClaims.KindPlanning
                && !ctx.Request.Path.StartsWithSegments("/mcp"))
                throw new ApiProblemException(403, "mcpOnly", "This token works only for an AI assistant at /plan/mcp.");

            bool safe = HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method) || HttpMethods.IsOptions(ctx.Request.Method);
            bool write = ctx.User.FindFirst(PlanningClaims.TokenScope)?.Value == "write";
            if (!safe && !write && !ctx.Request.Path.StartsWithSegments("/mcp"))
                throw new ApiProblemException(403, "readOnlyToken", "This API token can only read. Use a token with write access.");
            await next();
        });

    /// <summary>
    /// RFC 9728 metadata for the MCP resource, under /plan (the tunnel routes only /plan to Planning). The
    /// authorization server is BLUFOR Tracking: its OAuth flow issues the same personal API tokens
    /// (<c>bft_…</c>) that Planning accepts, so a connected assistant shows up in, and is revoked from,
    /// the account's token list.
    /// </summary>
    public static void MapProtectedResourceMetadata(this WebApplication app) =>
        app.MapGet("/.well-known/oauth-protected-resource", (HttpContext ctx, IConfiguration cfg) =>
        {
            string planBase = PublicUrls.PlanBase(cfg, $"{ctx.Request.Scheme}://{ctx.Request.Host}{ctx.Request.PathBase}");
            string trackingIssuer = (cfg["Tracking:PublicBaseUrl"] ?? $"{ctx.Request.Scheme}://{ctx.Request.Host}/airsoft-api").TrimEnd('/');
            return Results.Ok(new
            {
                resource = planBase + "/mcp",
                authorization_servers = new[] { trackingIssuer },
                bearer_methods_supported = new[] { "header" },
                scopes_supported = new[] { "read", "write" },
                resource_name = "BLUFOR Planning",
            });
        }).AllowAnonymous();
}

/// <summary>Fails startup when production configuration is missing, instead of failing on the first request.</summary>
public static class StartupChecks
{
    public static void Validate(IConfiguration cfg, IHostEnvironment env)
    {
        if (env.IsDevelopment()) return;
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(cfg.GetConnectionString("DefaultConnection"))) missing.Add("ConnectionStrings:DefaultConnection");
        if (string.IsNullOrWhiteSpace(cfg["Tracking:BaseUrl"])) missing.Add("Tracking:BaseUrl");
        if (string.IsNullOrWhiteSpace(cfg["Resend:ApiKey"])) missing.Add("Resend:ApiKey");
        if (string.IsNullOrWhiteSpace(cfg["Email:From"])) missing.Add("Email:From");
        string? key = cfg["EmailCodes:HmacKey"];
        if (string.IsNullOrWhiteSpace(key)) missing.Add("EmailCodes:HmacKey");
        else
        {
            try { if (Convert.FromBase64String(key).Length < 32) missing.Add("EmailCodes:HmacKey (32+ bytes)"); }
            catch (FormatException) { missing.Add("EmailCodes:HmacKey (base64)"); }
        }
        if (missing.Count > 0)
            throw new InvalidOperationException("Missing configuration: " + string.Join(", ", missing));
    }
}
