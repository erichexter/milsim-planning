using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>One request the fake saw.</summary>
public sealed record SeenRequest(string Method, string PathAndQuery, string? Authorization, string? Body, string? ContentType);

/// <summary>
/// BLUFOR Tracking's game API, replayed from fixtures (#1048). It stands in as the HTTP handler under
/// the real <see cref="TrackingApiClient"/>, so the client's real request building and answer parsing
/// are what the tests exercise; only the network is replaced.
///
/// <para>Answers are queued per "METHOD path": each call takes the next one, and the last repeats. A
/// route with nothing queued answers 599 and is listed in <see cref="Unexpected"/>, which the tests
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

        string key = $"{request.Method.Method} {path.TrimStart('/')}";
        if (_routes.TryGetValue(key, out var queue))
        {
            if (queue.TryDequeue(out var next)) { _last[key] = next; return next(); }
            if (_last.TryGetValue(key, out var repeat)) return repeat();
        }
        Unexpected.Enqueue(key);
        return Response(599, """{"error":"no fixture for this route"}""");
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
