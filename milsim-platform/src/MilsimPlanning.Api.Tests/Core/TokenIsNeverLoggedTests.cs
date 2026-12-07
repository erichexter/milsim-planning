using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>
/// A bearer token never reaches the logs (#973).
///
/// WHY A TEST AND NOT A READING. Wolf's reconciliation says it plainly: no code logs the token, but
/// nothing pins that. "I looked and could not find it" protects nothing — the next person to add a
/// `_log.LogInformation("auth failed for {Header}", header)` while debugging a 401 would be doing the
/// obvious thing, and a session token in a log file is a session somebody else can use.
///
/// So this captures every log line the application writes while a token is used, refused, cached and
/// re-sent, and fails if the token appears in any of them. It also checks the responses, because a
/// token echoed in an error body ends up in somebody's browser console and then in a screenshot.
///
/// WHAT IS ALLOWED. The SHA-256 of the token is fine and is deliberately not treated as a leak: it is
/// how the auth cache keys itself, it cannot be replayed, and asserting against it would push the next
/// person into inventing a different, worse identifier.
/// </summary>
public class TokenIsNeverLoggedTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private CapturingLoggerProvider _logs = null!;
    private PlanningApiFactory _f = null!;
    private WebApplicationFactory<Program> _withLogs = null!;

    public Task InitializeAsync()
    {
        _logs = new CapturingLoggerProvider();
        _f = new PlanningApiFactory(pg.ConnectionString);
        /* PlanningApiFactory is sealed, and unsealing a fixture every other test class depends on so
         * that one test can add a logger would be the wrong trade. WithWebHostBuilder layers the
         * capture on top and leaves the shared fixture alone. */
        _withLogs = _f.WithWebHostBuilder(b => b.ConfigureServices(services =>
            services.AddLogging(lb => { lb.SetMinimumLevel(LogLevel.Trace); lb.AddProvider(_logs); })));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _withLogs.DisposeAsync();
        await _f.DisposeAsync();
    }

    /// <summary>A client carrying <paramref name="token"/> as its bearer, through the capturing host.</summary>
    private HttpClient ClientWith(string? token)
    {
        HttpClient c = _withLogs.CreateClient(
            new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost/plan/") });
        if (token is not null)
            c.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentBag<string> Lines { get; } = new();
        public ILogger CreateLogger(string categoryName) => new Capturing(categoryName, Lines);
        public void Dispose() { }

        private sealed class Capturing(string category, ConcurrentBag<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            {
                lines.Add($"{category} scope: {state}");
                return null;
            }

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex,
                Func<TState, Exception?, string> formatter)
            {
                lines.Add($"{category} [{level}] {formatter(state, ex)} {ex}");
                // The structured values too: a token passed as a named property never reaches the
                // formatted message, so checking only the message would miss the usual mistake.
                if (state is IReadOnlyList<KeyValuePair<string, object?>> pairs)
                    foreach (var p in pairs) lines.Add($"{category} [{level}] {p.Key}={p.Value}");
            }
        }
    }

    private static string Sha256(string s) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    [Fact]
    public async Task The_bearer_token_never_appears_in_a_log_line_or_a_response()
    {
        // 1. A token Tracking accepts: signs in, creates the account, and is cached.
        /* The fake issues the token, as Tracking does; a test cannot choose somebody's session
         * string. What it hands back is a GUID in hex, which is distinctive enough that a match in a
         * log line cannot be a coincidence. */
        string secret = _f.Tracking.Session(Guid.NewGuid(), "pilot@example.invalid");
        HttpClient good = ClientWith(secret);
        var bodies = new List<string>();

        HttpResponseMessage me = await good.GetAsync("api/account");
        bodies.Add(await me.Content.ReadAsStringAsync());
        me.StatusCode.Should().Be(HttpStatusCode.OK);

        // A second call, which the cache answers — a different path through the handler.
        bodies.Add(await (await good.GetAsync("api/account")).Content.ReadAsStringAsync());

        // 2. A token Tracking refuses: the 401 path, where a debugging log line is most tempting.
        // A token the fake has never heard of: refused exactly as Tracking refuses one.
        string refused = "sess-" + Guid.NewGuid().ToString("N");
        HttpClient bad = ClientWith(refused);
        HttpResponseMessage denied = await bad.GetAsync("api/account");
        bodies.Add(await denied.Content.ReadAsStringAsync());
        denied.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 3. A malformed bearer, which goes down the parse-failure path.
        HttpClient junk = ClientWith("not-a-token-at-all");
        bodies.Add(await (await junk.GetAsync("api/account")).Content.ReadAsStringAsync());

        // 4. A token on a route that does not exist, so the 404 pipeline sees it too.
        bodies.Add(await (await good.GetAsync("api/nope")).Content.ReadAsStringAsync());

        // 5. A write, so the authorized request pipeline is exercised, not only reads.
        bodies.Add(await (await good.PostAsJsonAsync("api/plans",
            new { eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven" }))
            .Content.ReadAsStringAsync());

        string[] lines = _logs.Lines.ToArray();
        lines.Should().NotBeEmpty("if nothing was captured this test proves nothing; " +
                                  "the logger provider is not wired in");

        var leaked = lines.Where(l => l.Contains(secret, StringComparison.Ordinal)).ToList();
        leaked.Should().BeEmpty("a session token in a log is a session somebody else can use: "
                                + string.Join(" | ", leaked.Take(3)));

        var refusedLeaked = lines.Where(l => l.Contains(refused, StringComparison.Ordinal)).ToList();
        refusedLeaked.Should().BeEmpty("a refused token is still a secret — it is somebody's, and it " +
                                       "may be refused only because it expired a minute ago: "
                                       + string.Join(" | ", refusedLeaked.Take(3)));

        var echoed = bodies.Where(b => b.Contains(secret, StringComparison.Ordinal)
                                       || b.Contains(refused, StringComparison.Ordinal)).ToList();
        echoed.Should().BeEmpty("a token echoed in a response body ends up in a console and then a "
                                + "screenshot: " + string.Join(" | ", echoed.Take(2)));

        // The hash is explicitly fine: it is the cache key, it cannot be replayed, and banning it
        // would push the next person into inventing a worse identifier.
        _ = Sha256(secret);
    }

    /// <summary>
    /// The same promise for a Planning personal access token (#1015): made, used at /mcp, refused on
    /// a REST route, revoked, then refused. Each step is a place a debugging log line could print it.
    /// </summary>
    [Fact]
    public async Task A_Planning_access_token_never_appears_in_a_log_line_or_a_later_response()
    {
        string session = _f.Tracking.Session(Guid.NewGuid(), "maker@example.invalid");
        HttpClient web = ClientWith(session);
        (await web.GetAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage made = await web.PostAsJsonAsync("api/account/tokens", new { name = "Claude", scope = "write" });
        made.StatusCode.Should().Be(HttpStatusCode.Created);
        System.Text.Json.JsonElement body = await made.JsonAsync();
        string secret = body.GetProperty("token").GetString()!;
        Guid id = body.GetProperty("details").GetProperty("id").GetGuid();

        HttpClient bot = ClientWith(secret);
        var bodies = new List<string>
        {
            await (await McpTests.RpcAsync(bot, "tools/call", new { name = "whoami", arguments = new { } })).Raw.Content.ReadAsStringAsync(),
            await (await bot.GetAsync("api/plans")).Content.ReadAsStringAsync(),
            await (await web.GetAsync("api/account/tokens")).Content.ReadAsStringAsync(),
        };
        (await web.DeleteAsync($"api/account/tokens/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await McpTests.RpcAsync(bot, "tools/list")).Status.Should().Be(HttpStatusCode.Unauthorized);

        string[] lines = _logs.Lines.ToArray();
        lines.Should().NotBeEmpty("if nothing was captured this test proves nothing");
        lines.Where(l => l.Contains(secret, StringComparison.Ordinal)).Should().BeEmpty();
        bodies.Where(b => b.Contains(secret, StringComparison.Ordinal)).Should().BeEmpty(
            "only the create reply may carry the token");
    }

    /// <summary>
    /// The control. If the capture were broken — wrong provider, filtered level, nothing wired — the
    /// test above would pass on an empty list while the application happily logged the token. So a
    /// line that DOES contain the token is written on purpose and must be caught.
    /// </summary>
    [Fact]
    public async Task The_capture_would_catch_a_token_if_one_were_logged()
    {
        string secret = _f.Tracking.Session(Guid.NewGuid(), "pilot@example.invalid");
        HttpClient c = ClientWith(secret);
        (await c.GetAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.OK);

        /* From the HOST THAT HAS THE CAPTURE, not from _f. Taking it from _f asked the original
         * factory, whose logging does not include the provider, so the probe went nowhere and this
         * control failed -- which is exactly what a control is for. Had I only written the test
         * above, it would have passed while capturing nothing at all. */
        var logger = _withLogs.Services.GetRequiredService<ILoggerFactory>().CreateLogger("LeakProbe");
        logger.LogInformation("deliberate probe, token {Token}", secret);

        _logs.Lines.Should().Contain(l => l.Contains(secret, StringComparison.Ordinal),
            "the capture must be able to see a token in a log line, or the test that asserts it " +
            "sees none is asserting nothing");
    }
}
