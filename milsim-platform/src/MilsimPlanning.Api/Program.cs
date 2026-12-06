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

// ── Plans ────────────────────────────────────────────────────────────────────
builder.Services.AddScoped<IActivityLog, ActivityLog>();
builder.Services.AddScoped<ActivityService>();
builder.Services.AddScoped<McpConfirm>();
builder.Services.AddScoped<FactionPlanService>();
builder.Services.AddScoped<PlanCreation>();
builder.Services.AddScoped<RosterService>();
builder.Services.AddScoped<MilsimPlanning.Api.Import.ImportService>();
builder.Services.AddScoped<MilsimPlanning.Api.Import.ImportCommitService>();
builder.Services.AddScoped<MilsimPlanning.Api.Import.ClaimService>();
builder.Services.AddScoped<MilsimPlanning.Api.Staff.StaffService>();
builder.Services.AddScoped<MilsimPlanning.Api.Roster.RosterListService>();
builder.Services.AddScoped<MilsimPlanning.Api.Recruiting.RecruitingService>();
builder.Services.AddScoped<HierarchyService>();
builder.Services.AddScoped<ContentService>();
builder.Services.AddScoped<MapResourceService>();
builder.Services.AddScoped<AnnouncementService>();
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

// Unknown API paths answer JSON 404; everything else under /plan is the single-page app.
app.MapFallback("/api/{**rest}", () => Results.Json(new { error = "Not found.", reason = "notFound" }, statusCode: 404));
app.MapFallbackToFile("index.html", new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache",
});

app.Run();

public partial class Program;
