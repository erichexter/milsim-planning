extern alias tracking;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using TrackingProgram = tracking::Program;

namespace MilsimPlanning.TrackingContract.Tests;

/// <summary>
/// The real FieldCoord.Api, built from the pinned airsoft-app source and hosted in this process
/// (WebApplicationFactory, as Tracking's own tests do), over its own Testcontainers Postgres.
///
/// SAFETY. Nothing here names a port or the live Tracking database. Testcontainers picks a free port for
/// the database, and the server runs on an in-memory test host with no socket. The live Tracking service
/// on this box is never contacted.
/// </summary>
public sealed class RealTracking : WebApplicationFactory<TrackingProgram>
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder().WithImage("postgres:17-alpine").Build();

    public const string Password = "Field-Kit-1234";

    public async Task StartAsync()
    {
        await _pg.StartAsync();
        using IServiceScope scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<tracking::FieldCoord.Api.FieldCoordDb>().Database.MigrateAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:fieldcoord", _pg.GetConnectionString());
        builder.UseEnvironment("Testing");
        // One test "IP" makes a few accounts; the limits are not what this test is about.
        builder.UseSetting("RateLimit:LoginPerMinute", "1000000");
        builder.UseSetting("RateLimit:AccountPer15Minutes", "1000000");
        builder.UseSetting("RateLimit:RegisterPerHour", "1000000");
        builder.UseSetting("RateLimit:JoinPerHour", "1000000");
        // The deleted-account feed (#1127) is off without a key. The contract test turns it on.
        builder.UseSetting("Planning:AccountFeedKey", FeedKey);
        // Briefing files go to a temp folder of this run, not into the Tracking checkout.
        builder.UseSetting("BRIEFING_FILES_DIR", _briefingDir);
    }

    private readonly string _briefingDir = Path.Combine(Path.GetTempPath(), $"contract-briefing-{Guid.NewGuid():N}");

    /// <summary>The shared key for the deleted-account feed. A test value, at least 32 characters as Tracking requires.</summary>
    public const string FeedKey = "contract-test-feed-key-0123456789abcdef";

    /// <summary>A registered, email-confirmed account and its session token: the sender Planning acts as.</summary>
    public async Task<(string Email, string Token)> SenderAsync()
    {
        using HttpClient c = CreateClient();
        string email = $"sender-{Guid.NewGuid():N}@example.com";
        (await c.PostAsJsonAsync("/auth/register", new { email, password = Password })).EnsureSuccessStatusCode();
        await using var conn = new NpgsqlConnection(_pg.GetConnectionString());
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("UPDATE \"AspNetUsers\" SET \"EmailConfirmed\" = true WHERE \"NormalizedEmail\" = upper(@e)", conn);
        cmd.Parameters.AddWithValue("e", email);
        await cmd.ExecuteNonQueryAsync();
        HttpResponseMessage login = await c.PostAsJsonAsync("/auth/login", new { email, password = Password });
        login.EnsureSuccessStatusCode();
        using JsonDocument doc = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        return (email, doc.RootElement.GetProperty("accessToken").GetString()!);
    }

    public async Task StopAsync()
    {
        await DisposeAsync();
        await _pg.DisposeAsync();
        if (Directory.Exists(_briefingDir)) Directory.Delete(_briefingDir, recursive: true);
    }
}
