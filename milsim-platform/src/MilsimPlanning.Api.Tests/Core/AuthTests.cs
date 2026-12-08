using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>The shared sign-in: Planning accepts only what BLUFOR Tracking's GET /me vouches for (BUILD-PLAN 3.1).</summary>
public class AuthTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    [Fact]
    public async Task No_token_is_401_with_the_MCP_resource_metadata_challenge()
    {
        HttpResponseMessage res = await _f.ClientWith(null).GetAsync("api/account");
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        res.Headers.WwwAuthenticate.ToString().Should().Contain("resource_metadata=").And.Contain("/plan/.well-known/oauth-protected-resource");
    }

    [Fact]
    public async Task A_token_Tracking_refuses_is_401()
    {
        HttpResponseMessage res = await _f.ClientWith("not-a-real-token").GetAsync("api/account");
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_Tracking_session_token_signs_in_and_creates_the_Planning_account()
    {
        Guid id = Guid.NewGuid();
        string token = _f.Tracking.Session(id, "Dana.Ruiz@Example.com");
        HttpResponseMessage res = await _f.ClientWith(token).GetAsync("api/account");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement body = await res.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetGuid().Should().Be(id);
        body.GetProperty("email").GetString().Should().Be("dana.ruiz@example.com");
        body.GetProperty("emailConfirmed").GetBoolean().Should().BeFalse();
        body.GetProperty("via").GetString().Should().Be("web");

        (await _f.DbAsync(db => db.Accounts.AnyAsync(a => a.Id == id))).Should().BeTrue();
    }

    [Fact]
    public async Task Tracking_down_is_503_not_401_so_nobody_is_signed_out()
    {
        string token = _f.Tracking.Session(Guid.NewGuid(), "down@example.com");
        _f.Tracking.Down = true;
        try
        {
            HttpResponseMessage res = await _f.ClientWith(token).GetAsync("api/account");
            res.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString().Should().Be("trackingUnavailable");
        }
        finally { _f.Tracking.Down = false; }
    }

    [Fact]
    public async Task Answers_are_cached_so_Tracking_is_asked_once_per_token()
    {
        string token = _f.Tracking.Session(Guid.NewGuid(), "cache@example.com");
        HttpClient c = _f.ClientWith(token);
        int before = _f.Tracking.Calls;
        for (int i = 0; i < 5; i++) (await c.GetAsync("api/account")).EnsureSuccessStatusCode();
        (_f.Tracking.Calls - before).Should().Be(1);
    }

    [Fact]
    public async Task A_deleted_Tracking_account_gets_401_once_the_cache_expires()
    {
        await using var f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Auth:MeCacheSeconds"] = "1" });
        Guid id = Guid.NewGuid();
        string token = f.Tracking.Session(id, "gone@example.com");
        HttpClient c = f.ClientWith(token);
        (await c.GetAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.OK);

        f.Tracking.DeleteUser(id);
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        (await c.GetAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_new_email_in_Tracking_unconfirms_the_account()
    {
        await using var f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Auth:MeCacheSeconds"] = "1" });
        (Guid id, string email, HttpClient c, _) = await f.NewUserAsync("first@example.com");
        await f.ConfirmEmailAsync(c, email);
        (await c.GetFromJsonAsync<JsonElement>("api/account")).GetProperty("emailConfirmed").GetBoolean().Should().BeTrue();

        f.Tracking.ChangeEmail(id, "second@example.com");
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        await Task.Delay(TimeSpan.FromSeconds(0.1));
        JsonElement after = await c.GetFromJsonAsync<JsonElement>("api/account");
        after.GetProperty("email").GetString().Should().Be("second@example.com");
        after.GetProperty("emailConfirmed").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task After_60_refused_tokens_from_one_address_Tracking_is_no_longer_asked_and_the_answer_is_429()
    {
        await using var f = new PlanningApiFactory(pg.ConnectionString);
        for (int i = 0; i < 60; i++) (await f.ClientWith($"junk-{i}").GetAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        int calls = f.Tracking.Calls;
        // 429 rather than 401, so browsers sharing the address keep their sessions instead of signing out.
        string good = f.Tracking.Session(Guid.NewGuid(), "shared-wifi@example.com");
        HttpResponseMessage res = await f.ClientWith(good).GetAsync("api/account");
        res.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await f.ClientWith("junk-x").GetAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        f.Tracking.Calls.Should().Be(calls);
    }

    [Fact]
    public async Task A_read_only_API_token_cannot_write()
    {
        Guid id = Guid.NewGuid();
        string read = _f.Tracking.ApiToken(id, "reader@example.com", scope: "read");
        HttpResponseMessage res = await _f.ClientWith(read).PostAsJsonAsync("api/plans", new { eventName = "OP: TEST", sideName = "Raven" });
        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString().Should().Be("readOnlyToken");

        string write = _f.Tracking.ApiToken(id, "reader@example.com", scope: "write");
        (await _f.ClientWith(write).PostAsJsonAsync("api/plans", new { eventName = "OP: TEST", sideName = "Raven" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Every_answer_carries_the_strict_CSP_and_no_cookies()
    {
        string token = _f.Tracking.Session(Guid.NewGuid(), "csp@example.com");
        HttpResponseMessage api = await _f.ClientWith(token).GetAsync("api/account");
        HttpResponseMessage page = await _f.ClientWith(null).GetAsync("some/page");
        foreach (HttpResponseMessage res in new[] { api, page })
        {
            res.Headers.GetValues("Content-Security-Policy").Single().Should().Be(Middleware.ContentSecurityPolicy);
            res.Headers.Contains("Set-Cookie").Should().BeFalse();
            res.Headers.GetValues("X-Frame-Options").Single().Should().Be("DENY");
        }
        Middleware.ContentSecurityPolicy.Should().Contain("script-src 'self';").And.NotContain("unsafe-inline").And.NotContain("unsafe-eval");
    }

    /// <summary>
    /// Cloudflare puts its analytics script into HTML it is allowed to change, and the CSP then
    /// blocks it (#1109). Every way Planning serves a page must say "no-transform", and keep the
    /// "no-cache" it already chose. The API answer is the control: JSON is never changed, so it
    /// keeps its own "no-store" and gets nothing added.
    /// </summary>
    [Fact]
    public async Task Every_page_tells_the_proxy_not_to_change_it()
    {
        HttpClient anon = _f.ClientWith(null);
        // The index (default file), a deep link (the fallback) and a join link (its own route).
        foreach (string path in new[] { "", "some/page", "join/no-such-link" })
        {
            HttpResponseMessage page = await anon.GetAsync(path);
            page.StatusCode.Should().Be(HttpStatusCode.OK, path);
            page.Content.Headers.ContentType!.MediaType.Should().Be("text/html", path);
            page.Headers.CacheControl!.NoTransform.Should().BeTrue(path);
            page.Headers.CacheControl.NoCache.Should().BeTrue(path);
        }

        string token = _f.Tracking.Session(Guid.NewGuid(), "no-transform@example.com");
        HttpResponseMessage api = await _f.ClientWith(token).GetAsync("api/account");
        api.StatusCode.Should().Be(HttpStatusCode.OK);
        api.Headers.CacheControl!.NoStore.Should().BeTrue();
        api.Headers.CacheControl.NoTransform.Should().BeFalse();
    }

    [Theory]
    [InlineData("", "no-transform")]
    [InlineData("no-cache", "no-cache, no-transform")]
    [InlineData("no-cache, No-Transform", "no-cache, No-Transform")]
    public void No_transform_is_added_once(string before, string after) =>
        Middleware.WithNoTransform(before).Should().Be(after);

    /// <summary>
    /// The map's one exception, and nothing more (#1028): the tile host may serve images and answer
    /// fetches, and appears nowhere else. Each directive is compared whole, so a second host, a wildcard
    /// "https:", or a blob: worker would fail here.
    /// </summary>
    [Fact]
    public void The_CSP_adds_exactly_one_host_for_map_tiles_and_nothing_that_runs()
    {
        Dictionary<string, string> d = Middleware.ContentSecurityPolicy.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split(' ', 2))
            .ToDictionary(x => x[0], x => x.Length > 1 ? x[1] : "");

        d["img-src"].Should().Be("'self' data: blob: https://tiles.hexception.com");
        d["connect-src"].Should().Be("'self' https://tiles.hexception.com");
        d["script-src"].Should().Be("'self'");
        d["style-src"].Should().Be("'self'");
        d["default-src"].Should().Be("'self'");
        d.Should().NotContainKey("worker-src", "the worker falls back to script-src 'self': MapLibre's CSP build serves it from Planning");
        d.Should().NotContainKey("child-src");

        // The host appears exactly twice (images, fetches), and no other remote origin appears at all.
        System.Text.RegularExpressions.Regex.Matches(Middleware.ContentSecurityPolicy, "https?://[^ ;]+")
            .Select(m => m.Value).Should().Equal("https://tiles.hexception.com", "https://tiles.hexception.com");
        Middleware.ContentSecurityPolicy.Should().NotContain(" https: ").And.NotContain("*");
    }

    [Fact]
    public async Task Health_is_anonymous_and_reports_the_database()
    {
        HttpResponseMessage res = await _f.ClientWith(null).GetAsync("api/health");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement body = await res.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("database").GetString().Should().Be("ok");
        body.GetProperty("tracking").GetString().Should().Be("unreachable");   // Tracking:BaseUrl points nowhere in tests
    }

    [Fact]
    public async Task Unknown_api_paths_are_JSON_404_not_the_web_app()
    {
        HttpResponseMessage res = await _f.ClientWith(null).GetAsync("api/nope");
        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString().Should().Be("notFound");
    }
}
