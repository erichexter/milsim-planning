using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// A clock that stays at one instant: the fakes' "now" until a host hands them its test clock (#1392). Plain BCL
/// <see cref="TimeProvider"/>, because these files are compiled into the contract test project too, which has no
/// FakeTimeProvider package.
/// </summary>
public sealed class FixedClock(DateTimeOffset at) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => at;
}

/// <summary>One request the fake saw.</summary>
public sealed record SeenRequest(string Method, string PathAndQuery, string? Authorization, string? Body, string? ContentType);

/// <summary>
/// BLUFOR Tracking's game API, replayed from fixtures (#1048). It stands in as the HTTP handler under
/// the real <see cref="TrackingApiClient"/>, so the client's real request building and answer parsing
/// are what the tests exercise; only the network is replaced.
///
/// <para>Answers are queued per "METHOD path": each call takes the next one, and the last repeats. A
/// route with nothing queued fails like a connection nobody answers, and is listed in <see cref="Unexpected"/>, which the tests
/// assert is empty, so a call to a route nobody planned for cannot pass quietly.</para>
/// </summary>
public sealed class FakeTrackingApiServer : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, ConcurrentQueue<Func<HttpResponseMessage>>> _routes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Func<HttpResponseMessage>> _last = new(StringComparer.Ordinal);

    public ConcurrentQueue<SeenRequest> Requests { get; } = new();
    public ConcurrentQueue<string> Unexpected { get; } = new();

    /// <summary>The next request throws, like a dropped connection (<see cref="HttpRequestException"/>).</summary>
    public bool Drop { get; set; }

    /// <summary>The start of every test clock: <c>PlanningApiFactory.Clock</c> and a fake used on its own (#1392).</summary>
    public static readonly DateTimeOffset TestEpoch = new(2026, 12, 5, 18, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The test clock, handed to <see cref="Tokens"/> and <see cref="Game"/> whenever either is set (#1392). Then a test that
    /// moves the host's clock moves Tracking's "now" too, and nothing here reads the real date.
    /// </summary>
    public TimeProvider? Clock
    {
        get => _clock;
        set { _clock = value; Wire(); }
    }

    /// <summary>Tracking's <c>/auth/tokens</c>, with state (#1049). Off until a test turns it on.</summary>
    public FakeTrackingTokens? Tokens
    {
        get => _tokens;
        set { _tokens = value; Wire(); }
    }

    /// <summary>A Tracking game API with state (#1051). When set, it answers every <c>/events</c> route.</summary>
    public FakeTrackingGame? Game
    {
        get => _game;
        set { _game = value; Wire(); }
    }

    private TimeProvider? _clock;
    private FakeTrackingTokens? _tokens;
    private FakeTrackingGame? _game;

    private void Wire()
    {
        if (_clock is null) return;
        if (_tokens is not null) _tokens.Clock = _clock;
        if (_game is not null) _game.Clock = _clock;
    }

    public FakeTrackingApiServer On(string route, int status, string? json = null)
    {
        _routes.GetOrAdd(route, _ => new()).Enqueue(() => Response(status, json));
        return this;
    }

    private static HttpResponseMessage Response(int status, string? json)
    {
        var res = new HttpResponseMessage((HttpStatusCode)status);
        if (json is not null) res.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return res;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        string path = request.RequestUri!.PathAndQuery;
        Requests.Enqueue(new SeenRequest(request.Method.Method, path, request.Headers.Authorization?.ToString(),
            request.Content is null ? null : body, request.Content?.Headers.ContentType?.ToString()));
        if (Drop) throw new HttpRequestException("Connection refused");
        if (Game is not null && Game.Handles(path)) return await Game.HandleAsync(request.Method.Method, path, body, request.Headers.Authorization?.Parameter, ct);
        if (Tokens is not null && path.StartsWith("/auth/tokens", StringComparison.Ordinal))
            return await Tokens.HandleAsync(request.Method.Method, path, request.Headers.Authorization?.Parameter, body);

        string key = $"{request.Method.Method} {path.TrimStart('/')}";
        if (_routes.TryGetValue(key, out var queue))
        {
            if (queue.TryDequeue(out var next)) { _last[key] = next; return next(); }
            if (_last.TryGetValue(key, out var repeat)) return repeat();
        }
        Unexpected.Enqueue(key);
        // As if nothing listened there: the health check says "unreachable", and the client says "unavailable".
        throw new HttpRequestException($"no fixture for {key}");
    }

    protected override void Dispose(bool disposing) { }

    /// <summary>The real client over this fake, with retry delays off.</summary>
    public (TrackingApiClient Client, TrackingMeta Meta) Client(int attempts = 3)
    {
        var http = new HttpClient(this, disposeHandler: false) { BaseAddress = new Uri("http://127.0.0.1:5199/") };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Tracking:BaseUrl"] = "http://127.0.0.1:5199/" }).Build();
        var meta = new TrackingMeta(new FixedFactory(this), config, new MemoryCache(new MemoryCacheOptions()));
        return (new TrackingApiClient(http, meta, new TrackingApiOptions { CreateEventAttempts = attempts, RetryDelay = TimeSpan.Zero }), meta);
    }

    private sealed class FixedFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}


/// <summary>One token the fake Tracking made. <c>Secret</c> is what a leak would look like.</summary>
public sealed class FakeMinted(Guid id, string name, string scope, string secret, DateTimeOffset createdAt)
{
    public Guid Id { get; } = id;
    public string Name { get; } = name;
    public string Scope { get; } = scope;
    public string Secret { get; } = secret;
    public string Hint => Secret[^4..];
    public DateTimeOffset CreatedAt { get; } = createdAt;
    public DateTimeOffset? RevokedAt { get; set; }
}

/// <summary>
/// Tracking's personal API token routes as they really behave (ApiTokens.cs at 10db35a): a token
/// (<c>bft_...</c>) is refused everywhere under /auth with 403, so only a session can make, list or
/// revoke; 50 active tokens for an account, and the refusal at 50 is a 400 with an error text and NO
/// reason; a revoke of a token that is not yours is a 404; the secret is in the create answer once.
/// </summary>
public sealed class FakeTrackingTokens
{
    private readonly object _gate = new();
    private readonly List<FakeMinted> _all = [];

    public int Limit { get; set; } = 50;

    /// <summary>The fake's "now", for the made and revoked times (#1392). The server sets the host's test clock here.</summary>
    public TimeProvider Clock { get; set; } = new FixedClock(FakeTrackingApiServer.TestEpoch);

    /// <summary>Tracking answers 401, as it would for a session that has run out.</summary>
    public bool SessionExpired { get; set; }

    /// <summary>The list answers fewer tokens than exist, so only the create sees the limit.</summary>
    public bool HideTokensFromList { get; set; }

    /// <summary>Runs inside the create, before it answers: a test uses it to make the race happen.</summary>
    public Func<Task>? DuringMint { get; set; }

    public IReadOnlyList<FakeMinted> All { get { lock (_gate) return [.. _all]; } }
    public IReadOnlyList<FakeMinted> Active => All.Where(t => t.RevokedAt is null).ToList();

    /// <summary>Tokens the account already holds, as if made in Tracking's own Settings.</summary>
    public void Seed(int count) { for (int i = 0; i < count; i++) Add($"Old token {i}", "read"); }

    private FakeMinted Add(string name, string scope)
    {
        var t = new FakeMinted(Guid.NewGuid(), name, scope, "bft_" + Guid.NewGuid().ToString("N"), Clock.GetUtcNow());
        lock (_gate) _all.Add(t);
        return t;
    }

    public async Task<HttpResponseMessage> HandleAsync(string method, string path, string? bearer, string body)
    {
        if (bearer is not null && bearer.StartsWith("bft_", StringComparison.Ordinal))
            return Json(403, new { error = "API tokens cannot manage the account or its tokens. Sign in to the BLUFOR web app to do that." });
        if (SessionExpired) return new HttpResponseMessage(HttpStatusCode.Unauthorized);

        if (method == "GET" && path == "/auth/tokens")
            return Json(200, (HideTokensFromList ? [] : All).Select(Shape));

        if (method == "POST" && path == "/auth/tokens")
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            string name = doc.RootElement.GetProperty("name").GetString()!;
            string scope = doc.RootElement.TryGetProperty("scope", out JsonElement sc) ? sc.GetString()! : "read";
            if (Active.Count >= Limit) return Json(400, new { error = $"you already have {Limit} active tokens; revoke one first" });
            if (DuringMint is not null) await DuringMint();
            FakeMinted t = Add(name, scope);
            return Json(201, new { id = t.Id, name = t.Name, scope = t.Scope, hint = t.Hint, createdAt = t.CreatedAt, token = t.Secret });
        }

        if (method == "DELETE" && path.StartsWith("/auth/tokens/", StringComparison.Ordinal))
        {
            FakeMinted? t = All.FirstOrDefault(x => path.EndsWith(x.Id.ToString(), StringComparison.Ordinal));
            if (t is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
            t.RevokedAt ??= Clock.GetUtcNow();
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static object Shape(FakeMinted t) => new { id = t.Id, name = t.Name, scope = t.Scope, hint = t.Hint, createdAt = t.CreatedAt, lastUsedAt = (DateTimeOffset?)null, revokedAt = t.RevokedAt };

    private static HttpResponseMessage Json(int status, object body) =>
        new((HttpStatusCode)status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
}
