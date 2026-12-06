using System.Collections.Concurrent;
using MilsimPlanning.Api.Auth;

namespace MilsimPlanning.Api.Tests.Fixtures;

/// <summary>
/// Stands in for BLUFOR Tracking's <c>GET /me</c>. Tests issue tokens for made-up users; a token that is
/// not registered (or was revoked, or whose user was deleted) is refused exactly as Tracking refuses it.
/// </summary>
public sealed class FakeTracking : ITrackingClient
{
    private readonly ConcurrentDictionary<string, TrackingMe> _tokens = new();
    public int Calls;
    public bool Down;

    public string Session(Guid userId, string email)
    {
        string token = "sess-" + Guid.NewGuid().ToString("N");
        _tokens[token] = new TrackingMe(userId, email, "session", null);
        return token;
    }

    public string ApiToken(Guid userId, string email, string name = "Claude on my laptop", string scope = "write")
    {
        string token = "bft_" + Guid.NewGuid().ToString("N");
        _tokens[token] = new TrackingMe(userId, email, "apiToken", new TrackingApiToken(Guid.NewGuid(), name, scope));
        return token;
    }

    public void Revoke(string token) => _tokens.TryRemove(token, out _);

    /// <summary>Deleting the account in Tracking turns all its tokens into 401s.</summary>
    public void DeleteUser(Guid userId)
    {
        foreach (var kv in _tokens.Where(kv => kv.Value.UserId == userId).ToList()) _tokens.TryRemove(kv.Key, out _);
    }

    public void ChangeEmail(Guid userId, string email)
    {
        foreach (var kv in _tokens.Where(kv => kv.Value.UserId == userId).ToList())
            _tokens[kv.Key] = kv.Value with { Email = email };
    }

    public Task<TrackingMe?> GetMeAsync(string bearer, CancellationToken ct)
    {
        Interlocked.Increment(ref Calls);
        if (Down) throw new TrackingUnavailableException("down for the test");
        return Task.FromResult(_tokens.TryGetValue(bearer, out TrackingMe? me) ? me : null);
    }
}
