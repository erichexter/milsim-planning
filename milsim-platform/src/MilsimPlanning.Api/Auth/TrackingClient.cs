using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;

namespace MilsimPlanning.Api.Auth;

/// <summary>What BLUFOR Tracking's <c>GET /me</c> (T0) says about a bearer or API token.</summary>
public sealed record TrackingMe(
    [property: JsonPropertyName("userId")] Guid UserId,
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("via")] string? Via,
    [property: JsonPropertyName("token")] TrackingApiToken? Token);

/// <summary>Present when the caller used a personal API token (<c>bft_…</c>), e.g. an AI assistant.</summary>
public sealed record TrackingApiToken(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("scope")] string Scope);

/// <summary>Tracking could not be asked (down, restarting, or answered 5xx). Planning answers 503, never 401.</summary>
public sealed class TrackingUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

public interface ITrackingClient
{
    /// <summary>
    /// Asks Tracking who owns <paramref name="bearer"/>. Null when Tracking refuses the token (401/403):
    /// expired, revoked, or the account was deleted. Throws <see cref="TrackingUnavailableException"/>
    /// when Tracking cannot answer.
    /// </summary>
    Task<TrackingMe?> GetMeAsync(string bearer, CancellationToken ct);
}

/// <summary>
/// Server-to-server calls to Tracking on loopback (<c>Tracking:BaseUrl</c>, http://127.0.0.1:5199 on
/// wolf-prime). Loopback calls to <c>GET /me</c> are exempt from Tracking's per-IP limiter (T0), so one
/// shared bucket never limits every Planning user at once.
/// </summary>
public sealed class TrackingClient(HttpClient http, TrackingMeta meta) : ITrackingClient
{
    public async Task<TrackingMe?> GetMeAsync(string bearer, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "me");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        HttpResponseMessage res;
        try
        {
            res = await http.SendAsync(req, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new TrackingUnavailableException("BLUFOR Tracking did not answer.", ex);
        }

        using (res)
        {
            if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;

            /* A 404 here is not an outage, and saying it is sends everyone to retry forever (#972).
             * It means this Tracking predates T0 and has no GET /me, so Planning cannot verify a
             * single sign-in until it is updated. Ask /meta to be sure before saying so: the check
             * costs nothing on the happy path, and claiming a server is too old because one request
             * 404'd for some other reason would be worse than the message it replaces. */
            if (res.StatusCode == HttpStatusCode.NotFound
                && await meta.IsMissingAsync(TrackingMeta.FeatureMe, ct))
                throw new TrackingFeatureMissingException(TrackingMeta.FeatureMe);

            if (!res.IsSuccessStatusCode)
                throw new TrackingUnavailableException($"BLUFOR Tracking answered {(int)res.StatusCode}.");
            TrackingMe? me = await res.Content.ReadFromJsonAsync<TrackingMe>(ct);
            if (me is null || me.UserId == Guid.Empty || string.IsNullOrWhiteSpace(me.Email))
                throw new TrackingUnavailableException("BLUFOR Tracking sent an unreadable answer.");
            return me;
        }
    }
}
