using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Announcements;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Authorization;
using MilsimPlanning.Api.Briefing;
using MilsimPlanning.Api.ChangeRequests;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Email;
using MilsimPlanning.Api.Files;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Maps;
using MilsimPlanning.Api.Mcp;
using MilsimPlanning.Api.Notifications;
using MilsimPlanning.Api.Plans;
using MilsimPlanning.Api.Roster;
using MilsimPlanning.Api.Units;
using Resend;

// BLUFOR Planning API (BUILD-PLAN option A): its own process and database; BLUFOR Tracking is the
// identity provider. Served at the path /plan on blufor.hexception.com, the same origin as Tracking web,
// so one localStorage session covers both products (BUILD-PLAN section 3).
//
//   /plan/               the web app (wwwroot, SPA fallback)
//   /plan/api/...        the REST API
//   /plan/mcp            the MCP server for AI assistants (PlanningMcpTools)
//   /plan/api/health     health check

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache();

// ── Database ─────────────────────────────────────────────────────────────────
builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

// ── Auth: BLUFOR Tracking tokens, validated through Tracking's GET /me ──────
builder.Services.AddSingleton<TrackingMeta>();
builder.Services.AddHttpClient<ITrackingClient, TrackingClient>(c =>
{
    c.BaseAddress = new Uri((builder.Configuration["Tracking:BaseUrl"] ?? "http://127.0.0.1:5199").TrimEnd('/') + "/");
    c.Timeout = TimeSpan.FromSeconds(5);
});
builder.Services.AddHttpClient("tracking-health");
// The send to Tracking (#1048): Planning's typed client for Tracking's game API, on loopback. 30 s: a
// roster import of a few hundred rows is slower than a /me. The caller's token is per call, never here.
builder.Services.AddSingleton<MilsimPlanning.Api.Send.TrackingApiOptions>();

// ── Data Protection: the key ring that seals the sender's Tracking token (#1049) ─────────────────
// The keys go to DataProtection:KeysPath, a folder OUTSIDE the repo and outside the container's own
// layer (a mounted volume). Without a path the ring is the framework default, which is not kept across
// a container's life; where RequirePersistentKeys is on (Production), the token service then refuses to
// seal anything, so no token is stored that a restart would lose.
builder.Services.AddDataProtection().SetApplicationName("BLUFOR.Planning");
// Read when the key ring is first used, not while the host is being built: the settings are then final
// (the test host adds its own after this point), and the same code runs in every environment.
builder.Services.AddOptions<KeyManagementOptions>().Configure<IConfiguration, ILoggerFactory>((o, cfg, logs) =>
{
    string? path = cfg["DataProtection:KeysPath"];
    if (!string.IsNullOrWhiteSpace(path)) o.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(path), logs);
});
builder.Services.AddSingleton(sp =>
{
    var cfg = sp.GetRequiredService<IConfiguration>();
    return new MilsimPlanning.Api.Send.SenderTokenKeys(
        Persistent: !string.IsNullOrWhiteSpace(cfg["DataProtection:KeysPath"]),
        RequirePersistent: cfg.GetValue("DataProtection:RequirePersistentKeys", false),
        Path: cfg["DataProtection:KeysPath"]);
});
builder.Services.AddSingleton<MilsimPlanning.Api.Send.SenderTokenProtector>();
builder.Services.AddScoped<MilsimPlanning.Api.Send.SenderTokenService>();
builder.Services.AddHttpClient<MilsimPlanning.Api.Send.ITrackingApi, MilsimPlanning.Api.Send.TrackingApiClient>(c =>
{
    c.BaseAddress = new Uri((builder.Configuration["Tracking:BaseUrl"] ?? "http://127.0.0.1:5199").TrimEnd('/') + "/");
    c.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddAuthentication(TrackingAuthHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, TrackingAuthHandler>(TrackingAuthHandler.SchemeName, _ => { });
builder.Services.AddAuthorization();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<IPlanAccess, PlanAccess>();
builder.Services.AddScoped<AccessTokenService>();

// ── Email: Resend, or the dev outbox in Development ─────────────────────────
if (builder.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(builder.Configuration["Resend:ApiKey"]))
{
    builder.Services.AddSingleton<IEmailService, DevOutboxEmailService>();
}
else
{
    builder.Services.AddOptions();
    builder.Services.AddHttpClient<ResendClient>();
    builder.Services.Configure<ResendClientOptions>(o => o.ApiToken = builder.Configuration["Resend:ApiKey"] ?? "");
    builder.Services.AddTransient<IResend, ResendClient>();
    builder.Services.AddScoped<IEmailService, ResendEmailService>();
}
builder.Services.AddScoped<ConfirmedEmailGate>();
builder.Services.AddScoped<EmailConfirmationService>();
builder.Services.AddScoped<MilsimPlanning.Api.Accounts.AccountDeletionService>();
builder.Services.AddScoped<MilsimPlanning.Api.Accounts.AccountBillingService>();

// ── Plans ────────────────────────────────────────────────────────────────────
builder.Services.AddScoped<IActivityLog, ActivityLog>();
builder.Services.AddScoped<ActivityService>();
builder.Services.AddScoped<McpConfirm>();
builder.Services.AddScoped<FactionPlanService>();
builder.Services.AddScoped<OverviewService>();
builder.Services.AddScoped<PlanCopyService>();
builder.Services.AddScoped<PlanCreation>();
builder.Services.AddScoped<RosterService>();
builder.Services.AddScoped<MilsimPlanning.Api.Import.ImportService>();
builder.Services.AddScoped<MilsimPlanning.Api.Import.ImportCommitService>();
builder.Services.AddScoped<MilsimPlanning.Api.Import.ClaimService>();
builder.Services.AddScoped<MilsimPlanning.Api.Staff.StaffService>();
builder.Services.AddScoped<MilsimPlanning.Api.Fields.FieldService>();
builder.Services.AddScoped<MilsimPlanning.Api.Fields.FieldEventService>();
builder.Services.AddScoped<MilsimPlanning.Api.Fields.FieldEventPageService>();
builder.Services.AddScoped<MilsimPlanning.Api.Fields.SignUpService>();
builder.Services.AddScoped<MilsimPlanning.Api.Roster.RosterListService>();
builder.Services.AddScoped<MilsimPlanning.Api.Roster.PlayerHomeService>();
builder.Services.AddScoped<MilsimPlanning.Api.Share.ShareService>();
builder.Services.AddScoped<MilsimPlanning.Api.Share.SharePictureService>();
builder.Services.AddScoped<MilsimPlanning.Api.Recruiting.RecruitingService>();
builder.Services.AddScoped<HierarchyService>();
builder.Services.AddScoped<MilsimPlanning.Api.Radio.RadioService>();
builder.Services.AddScoped<ContentService>();
builder.Services.AddScoped<MapResourceService>();
builder.Services.AddScoped<MapService>();
builder.Services.AddScoped<MapCheckService>();
builder.Services.AddScoped<MilsimPlanning.Api.Send.SendCheckService>();
// The send job (#1051): the request starts it, the runner does it, and Send:Enabled (off by default) opens it.
builder.Services.AddScoped<MilsimPlanning.Api.Send.PlayerEmailService>();
builder.Services.AddScoped<MilsimPlanning.Api.Send.SendJobService>();
builder.Services.AddScoped<MilsimPlanning.Api.Send.TrackingStatusService>();
builder.Services.AddScoped<MilsimPlanning.Api.Send.TrackingRunnersService>();
builder.Services.AddScoped<MilsimPlanning.Api.Send.GameDayService>();
builder.Services.AddScoped<MilsimPlanning.Api.Send.SendChangesService>();
builder.Services.AddScoped<MilsimPlanning.Api.Send.SendJobExecutor>();
builder.Services.AddScoped<MilsimPlanning.Api.Send.SendUpdateService>();
builder.Services.AddSingleton<MilsimPlanning.Api.Send.SendJobQueue>();
builder.Services.AddHostedService<MilsimPlanning.Api.Send.SendJobRunner>();
builder.Services.AddScoped<MilsimPlanning.Api.Send.SendScheduler>();
builder.Services.AddHostedService<MilsimPlanning.Api.Send.SendSchedulerRunner>();
// The PDF trace layer (#1029): the request stores, the worker renders and cuts tiles.
builder.Services.AddScoped<TraceLayerService>();
builder.Services.AddSingleton<TraceQueue>();
builder.Services.AddSingleton<ITraceRasterizer, TraceRasterizer>();
builder.Services.AddSingleton<TraceRenderGate>();
builder.Services.AddHostedService<TraceWorker>();
// The tile test fetches a leader-supplied URL from the server, so the client refuses private and
// loopback addresses and does not follow redirects (MP1, #1027).
builder.Services.AddHttpClient(HttpTileFetcher.ClientName, c => c.Timeout = TimeSpan.FromSeconds(8))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, ConnectCallback = PublicOnlyConnect.ConnectAsync });
builder.Services.AddScoped<ITileFetcher, HttpTileFetcher>();
builder.Services.AddScoped<MapPackService>();
builder.Services.AddScoped<PlayerMapService>();
builder.Services.AddScoped<AnnouncementService>();
builder.Services.AddScoped<MilsimPlanning.Api.Plans.WithdrawService>();
builder.Services.AddScoped<RosterChangeRequestService>();

// ── Files (wolf-prime disk under Files:Root) and the email queue ────────────
builder.Services.AddSingleton<LocalFileService>();
builder.Services.AddScoped<FileUploadService>();
builder.Services.AddSingleton<INotificationQueue, NotificationQueue>();
builder.Services.AddHostedService<NotificationWorker>();

// Upload slots, their byte quotas, and the sweeper that keeps an abandoned slot from holding a plan's
// quota hostage (M0 review B2).
builder.Services.Configure<UploadQuotaOptions>(builder.Configuration.GetSection(UploadQuotaOptions.Section));

// How much mail one plan may send in a day (M0 review M2).
builder.Services.Configure<MilsimPlanning.Api.Announcements.AnnouncementLimits>(
    builder.Configuration.GetSection(MilsimPlanning.Api.Announcements.AnnouncementLimits.Section));
builder.Services.AddScoped<UploadSlotService>();
builder.Services.AddHostedService<OrphanUploadSweeper>();
// Deletes an ended plan 12 months after its end date, after a warning to the owner (#1128).
builder.Services.AddHostedService<MilsimPlanning.Api.Plans.PlanRetentionSweeper>();
// Erases the Planning half of an account deleted in BLUFOR Tracking (#1127). Off until
// Tracking:AccountFeedKey is set, on both servers, to the same secret.
builder.Services.AddHttpClient<MilsimPlanning.Api.Accounts.ITrackingDeletionFeed, MilsimPlanning.Api.Accounts.TrackingDeletionFeed>(c =>
{
    c.BaseAddress = new Uri((builder.Configuration["Tracking:BaseUrl"] ?? "http://127.0.0.1:5199").TrimEnd('/') + "/");
    c.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddHostedService<MilsimPlanning.Api.Accounts.AccountDeletionPoller>();

// ── MCP, rate limits, MVC ────────────────────────────────────────────────────
PlanningMcpTools.AddPlanningMcp(builder.Services);
builder.Services.AddPlanningRateLimits();
builder.Services.AddControllers();

// cloudflared and the dev edge proxy connect from loopback; only their X-Forwarded-For is trusted.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);

var app = builder.Build();
StartupChecks.Validate(app.Configuration, app.Environment);

// ── Migrations ───────────────────────────────────────────────────────────────
// Applied at startup only where configured (dev, tests). Production applies them from the publish
// script after a pg_dump (BUILD-PLAN 2.1), by running the new image once with --migrate-only.
if (args.Contains("--migrate-only"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
    Console.WriteLine(pending.Count == 0 ? "No pending migrations." : "Applying: " + string.Join(", ", pending));
    await db.Database.MigrateAsync();
    return;
}
if (app.Configuration.GetValue("Database:MigrateOnStartup", app.Environment.IsDevelopment()))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Dev:Seed"))
        await DevSeed.SeedAsync(scope.ServiceProvider);
}

// ── Pipeline ─────────────────────────────────────────────────────────────────
app.UsePathBase("/plan");
app.UseForwardedHeaders();
app.UseSecurityHeaders();
app.UseProblemAnswers();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        // Hashed build assets never change; index.html must always be revalidated.
        bool hashed = ctx.Context.Request.Path.StartsWithSegments("/assets");
        ctx.Context.Response.Headers.CacheControl = hashed ? "public, max-age=31536000, immutable" : "no-cache";
    },
});
app.UseRouting();
app.UseAuthentication();
app.UseApiTokenScopeGate();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllers();
app.MapProtectedResourceMetadata();
app.MapMcp("/mcp").RequireAuthorization().RequireRateLimiting(RateLimits.Mcp);

/* THE LINK PREVIEW (#1004). A scraper never runs JavaScript, so the join URL has to carry its
 * tags in the HTML that is sent. These two routes come BEFORE the single page app fallback,
 * because that fallback answers everything.
 *
 * The page a person gets is the same page, with a bigger head. Serving a scraper something
 * different from a person is cloaking, and Facebook treats it as such. */
app.MapGet("/join/{slug}", async (
    string slug,
    MilsimPlanning.Api.Share.ShareService share,
    IWebHostEnvironment env,
    IConfiguration cfg,
    HttpContext http,
    CancellationToken ct) =>
{
    string indexPath = Path.Combine(env.WebRootPath ?? "wwwroot", "index.html");
    if (!File.Exists(indexPath)) return Results.NotFound();
    string html = await File.ReadAllTextAsync(indexPath, ct);

    MilsimPlanning.Api.Share.ShareCard? card = await share.CardAsync(slug, ct);
    /* AN UNKNOWN SLUG STILL SERVES THE APP. The page itself says the link is closed or wrong,
     * in the product's own words. A 404 here would show the browser's error page instead. */
    if (card is not null)
    {
        /* THE CONFIGURED PUBLIC URL, not the request's own host.
         *
         * Facebook fetches og:image from whatever this says, from its own servers. Behind the
         * edge proxy the request Host arrives without its port and the scheme can arrive as
         * http, so building the URL from the request gave "http://127.0.0.1/..." and the card
         * would never load. The rest of the app already reads this setting. */
        string origin = MilsimPlanning.Api.Infrastructure.PublicUrls.PlanBase(cfg,
            $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}");
        html = MilsimPlanning.Api.Share.ShareService.Inject(
            html, card, MilsimPlanning.Api.Infrastructure.PublicUrls.JoinPage(origin, slug), MilsimPlanning.Api.Infrastructure.PublicUrls.JoinPage(origin, slug) + "/card.jpg");
    }

    http.Response.Headers.CacheControl = "no-cache";
    return Results.Content(html, "text/html; charset=utf-8");
}).AllowAnonymous();

app.MapGet("/join/{slug}/card.png", async (
    string slug,
    MilsimPlanning.Api.Share.SharePictureService pictures,
    HttpContext http,
    CancellationToken ct) =>
{
    /* The map card when the side has an AO, the flat card otherwise (#1149). */
    byte[]? png = await pictures.PngAsync(slug, ct);
    if (png is null) return Results.NotFound();
    /* Scrapers cache the picture hard, and the side colour rarely changes. An hour is long
     * enough to save the work and short enough that a colour change shows up the same day. */
    http.Response.Headers.CacheControl = "public, max-age=3600";
    return Results.File(png, "image/png");
}).AllowAnonymous();

/* What og:image names since #1149: the same picture as a JPEG, small enough for WhatsApp. */
app.MapGet("/join/{slug}/card.jpg", async (
    string slug,
    MilsimPlanning.Api.Share.SharePictureService pictures,
    HttpContext http,
    CancellationToken ct) =>
{
    byte[]? jpg = await pictures.JpegAsync(slug, ct);
    if (jpg is null) return Results.NotFound();
    http.Response.Headers.CacheControl = "public, max-age=3600";
    return Results.File(jpg, "image/jpeg");
}).AllowAnonymous();

// Unknown API paths answer JSON 404; everything else under /plan is the single-page app.
app.MapFallback("/api/{**rest}", () => Results.Json(new { error = "Not found.", reason = "notFound" }, statusCode: 404));
app.MapFallbackToFile("index.html", new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache",
});

app.Run();

public partial class Program;
