using System.Security.Claims;

namespace MilsimPlanning.Api.Auth;

/// <summary>The caller of the current request, as Tracking vouched for them (<see cref="TrackingAuthHandler"/>).</summary>
public interface ICurrentUser
{
    /// <summary>Tracking's user id, which is also the Planning <c>Account.Id</c>.</summary>
    Guid AccountId { get; }
    string Email { get; }
    /// <summary>True for a personal API token (<c>bft_…</c>): a script or an AI assistant acting for the person.</summary>
    bool IsApiToken { get; }
    string? TokenName { get; }
    /// <summary>"read" or "write" for an API token; null for a session.</summary>
    string? TokenScope { get; }
    /// <summary>How the activity log names this caller: <c>web</c> or <c>AI assistant (token name)</c>.</summary>
    string Via { get; }
}

public sealed class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal User => accessor.HttpContext?.User
        ?? throw new InvalidOperationException("No HTTP request.");

    private string Claim(string type) => User.FindFirstValue(type)
        ?? throw new InvalidOperationException("The request is not authenticated.");

    public Guid AccountId => Guid.Parse(Claim(ClaimTypes.NameIdentifier));
    public string Email => Claim(PlanningClaims.Email);
    public bool IsApiToken => User.FindFirstValue(PlanningClaims.Via) == PlanningClaims.ViaApiToken;
    public string? TokenName => User.FindFirstValue(PlanningClaims.TokenName);
    public string? TokenScope => User.FindFirstValue(PlanningClaims.TokenScope);
    public string Via => IsApiToken ? $"AI assistant ({TokenName ?? "API token"})" : "web";
}
