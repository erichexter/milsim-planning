using Microsoft.Extensions.Caching.Memory;

namespace MilsimPlanning.Api.Auth;

/// <summary>What BLUFOR Tracking's <c>GET /meta</c> advertises.</summary>
public sealed record TrackingMetaAnswer(string? ApiVersion, IReadOnlyList<string> Features);

/// <summary>
/// Reads Tracking's <c>GET /meta</c> feature list (#972).
///
/// Planning needs the <c>me</c> feature to verify anybody's sign-in at all. Without it every call to
/// Tracking's <c>GET /me</c> is a 404, which Planning used to report as "BLUFOR could not be reached.
/// Try again in a moment." — telling the person to retry something that will never work, for as long
/// as that version is deployed. Tracking is not unreachable in that case; it is answering perfectly
/// and is simply too old.
///
/// So the feature list is read, and only when it is needed: the happy path never calls <c>/meta</c>,
/// because paying for a second request on every sign-in to guard against a deployment mistake is the
/// wrong trade. It is consulted when <c>/me</c> 404s, and by the health endpoint, which is where
/// somebody looks to find out what is wrong.
/// </summary>
public sealed class TrackingMeta(IHttpClientFactory httpFactory, IConfiguration config, IMemoryCache cache)
{
    public const string FeatureMe = "me";
    private const string CacheKey = "tracking:meta";

    /// <summary>Five minutes: a deployment changes this, nothing else, and an outage must not be cached long.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FailureLifetime = TimeSpan.FromSeconds(10);

    /// <summary>The feature list, or null when Tracking could not be asked.</summary>
    public async Task<TrackingMetaAnswer?> ReadAsync(CancellationToken ct)
    {
        if (cache.TryGetValue(CacheKey, out TrackingMetaAnswer? cached)) return cached;

        TrackingMetaAnswer? answer = null;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            HttpClient http = httpFactory.CreateClient("tracking-health");
            http.BaseAddress = new Uri(config["Tracking:BaseUrl"] ?? "http://127.0.0.1:5199/");
            using HttpResponseMessage res = await http.GetAsync("meta", cts.Token);
            if (res.IsSuccessStatusCode)
            {
                answer = await res.Content.ReadFromJsonAsync<TrackingMetaAnswer>(cts.Token);
                // An answer with no features is not an answer: treat it as "could not be asked" rather
                // than as "Tracking supports nothing", which would take the whole product down.
                if (answer is null || answer.Features.Count == 0) answer = null;
            }
        }
        catch
        {
            answer = null;
        }

        cache.Set(CacheKey, answer, answer is null ? FailureLifetime : Lifetime);
        return answer;
    }

    /// <summary>
    /// True only when Tracking said so. An unreachable Tracking returns false for "supports", so
    /// callers must not use this to decide that a feature is MISSING — see <see cref="IsMissingAsync"/>.
    /// </summary>
    public async Task<bool> SupportsAsync(string feature, CancellationToken ct)
    {
        TrackingMetaAnswer? meta = await ReadAsync(ct);
        return meta?.Features.Contains(feature, StringComparer.OrdinalIgnoreCase) == true;
    }

    /// <summary>
    /// True only when Tracking ANSWERED and the feature was not in the list. An unreachable Tracking
    /// gives false, because "I could not ask" is not "it is not there" — reporting a missing feature
    /// during a restart would turn a ten-second blip into a message telling everyone the server needs
    /// upgrading.
    /// </summary>
    public async Task<bool> IsMissingAsync(string feature, CancellationToken ct)
    {
        TrackingMetaAnswer? meta = await ReadAsync(ct);
        return meta is not null && !meta.Features.Contains(feature, StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Tracking answered, but does not have the feature Planning needs. Distinct from
/// <see cref="TrackingUnavailableException"/> because the remedy is different: nobody should retry
/// this, and the message must not suggest it.
/// </summary>
public sealed class TrackingFeatureMissingException(string feature)
    : Exception($"BLUFOR Tracking does not support '{feature}'.")
{
    public string Feature { get; } = feature;
}
