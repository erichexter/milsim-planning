using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Email;
using MilsimPlanning.Api.Maps;
using MilsimPlanning.Api.Send;
using MilsimPlanning.Api.Tests.Send;
using Microsoft.Extensions.Logging;

namespace MilsimPlanning.Api.Tests.Fixtures;

/// <summary>
/// The real Planning API (real auth handler, real per-plan policy, real Postgres) with only the two
/// outside systems faked: BLUFOR Tracking's <c>GET /me</c>, the email provider, and the map tile server.
/// </summary>
public sealed class PlanningApiFactory(string connectionString, IDictionary<string, string?>? extraConfig = null,
    Action<IServiceCollection>? extraServices = null)
    : WebApplicationFactory<Program>
{
    public FakeTracking Tracking { get; } = new();
    public FakeEmail Email { get; } = new();
    public FakeTileServer Tiles { get; } = new();

    /// <summary>
    /// BLUFOR Tracking's game API, under the REAL typed client (#1049). A route nobody queued answers 599,
    /// so an unplanned call is "Tracking unavailable", as an unreachable Tracking was before. Its token
    /// routes are on, so a test can make, list and revoke the sender's token.
    /// </summary>
    public FakeTrackingApiServer TrackingApi => _trackingApi ??= new() { Tokens = new FakeTrackingTokens(), Clock = Clock };
    private FakeTrackingApiServer? _trackingApi;

    /// <summary>Everything the host logs, at every level, with each exception: tests read it for secrets (#1049).</summary>
    public CapturingLogs Logs { get; } = new();
    /// <summary>The host's "now", and fake Tracking's too (#1392): <see cref="TrackingApi"/> hands it to the fake game and tokens.</summary>
    public FakeTimeProvider Clock { get; } = new(FakeTrackingApiServer.TestEpoch);

    /// <summary>Uploaded files go to a throwaway folder, never into the source tree (the content root).</summary>
    public string FilesRoot { get; } = Path.Combine(Path.GetTempPath(), "planning-test-files-" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// A web root holding an index.html, because the real one is built into the image and is not
    /// here. The link preview (#1004) reads that file and puts its tags in the head, so without
    /// one the route cannot run at all and the tags would be tested through a different path
    /// from the one that serves a real scraper.
    /// </summary>
    public string WebRoot { get; } = Path.Combine(Path.GetTempPath(), "planning-test-web-" + Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(WebRoot);
        File.WriteAllText(
            Path.Combine(WebRoot, "index.html"),
            "<!doctype html><html><head><title>BLUFOR</title></head><body><div id=\"root\"></div></body></html>");
        builder.UseWebRoot(WebRoot);
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var values = new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connectionString,
                ["Tracking:BaseUrl"] = "http://127.0.0.1:1",
                // The link preview builds absolute URLs from this, as production does.
                ["Planning:PublicBaseUrl"] = "https://blufor.example.invalid/plan",
                ["Resend:ApiKey"] = "re_test_not_used",
                ["Email:From"] = "BLUFOR <test@example.invalid>",
                ["EmailCodes:HmacKey"] = Convert.ToBase64String(new byte[32]),
                ["Database:MigrateOnStartup"] = "true",
                ["Files:Root"] = FilesRoot,
                // The two store links the player email carries (#1055). A test of the missing case overrides them.
                ["Send:AppStoreUrl"] = "https://apps.example.invalid/blufor",
                ["Send:PlayStoreUrl"] = "https://play.example.invalid/blufor",
            };
            if (extraConfig is not null) foreach (var kv in extraConfig) values[kv.Key] = kv.Value;
            config.AddInMemoryCollection(values);
        });
        builder.ConfigureLogging(l => { l.SetMinimumLevel(LogLevel.Debug); l.AddProvider(Logs); });
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<ITrackingClient>();
            services.AddSingleton<ITrackingClient>(Tracking);
            services.RemoveAll<IEmailService>();
            services.AddSingleton<IEmailService>(Email);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddHttpClient(HttpTileFetcher.ClientName).ConfigurePrimaryHttpMessageHandler(() => Tiles);
            services.AddHttpClient<ITrackingApi, TrackingApiClient>().ConfigurePrimaryHttpMessageHandler(() => TrackingApi);
            services.AddHttpClient("tracking-health").ConfigurePrimaryHttpMessageHandler(() => TrackingApi);
            // A test's own stand-ins, last, so they win (the trace layer's slow renderer, #1029).
            extraServices?.Invoke(services);
        });
    }

    /// <summary>A client that sends <paramref name="token"/> as the bearer, like Planning web does with fc_token.</summary>
    public HttpClient ClientWith(string? token)
    {
        HttpClient c = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost/plan/") });
        if (token is not null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    /// <summary>A new person: a Tracking session token, and their Planning account row (made on first call).</summary>
    public async Task<(Guid Id, string Email, HttpClient Client, string Token)> NewUserAsync(string? email = null)
    {
        Guid id = Guid.NewGuid();
        email ??= $"u{id:N}"[..13] + "@example.com";
        string token = Tracking.Session(id, email);
        HttpClient c = ClientWith(token);
        (await c.GetAsync("api/account")).EnsureSuccessStatusCode();
        return (id, email, c, token);
    }

    /// <summary>
    /// Confirms the address. <paramref name="joiningPlanId"/> is the plan the person arrived through, as
    /// the real P02b flow passes it; only that plan's rows are claimed. Without it, confirming claims
    /// nothing, which is what happens from Settings (M0 review M2).
    /// </summary>
    public async Task ConfirmEmailAsync(HttpClient c, string email, Guid? joiningPlanId = null)
    {
        (await c.PostAsync("api/account/email-confirmation", null)).EnsureSuccessStatusCode();
        (await c.PostAsJsonAsync("api/account/email-confirmation/verify",
            new { code = Email.LastCodeFor(email), planId = joiningPlanId })).EnsureSuccessStatusCode();
        Clock.Advance(TimeSpan.FromMinutes(2));   // past the resend cooldown for any later send
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (Directory.Exists(FilesRoot)) Directory.Delete(FilesRoot, recursive: true);
    }

    public async Task<T> DbAsync<T>(Func<AppDbContext, Task<T>> work)
    {
        using IServiceScope scope = Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}
