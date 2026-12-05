namespace MilsimPlanning.Api.Auth;

/// <summary>The plan does not exist, or the caller has no access to it. Answered 404 so plans cannot be probed.</summary>
public sealed class PlanNotFoundException(Guid planId) : Exception($"Plan {planId} not found.");

/// <summary>
/// Only the person, in an interactive session, may do this: confirming an email, changing who has access,
/// or creating credentials. An API token (a script or an AI assistant) gets 403 with reason
/// <c>interactiveOnly</c>, so an assistant cannot approve its own email confirmation or grant itself rights.
/// </summary>
public sealed class InteractiveSessionRequiredException()
    : Exception("Sign in to BLUFOR Planning in a browser to do this. An AI assistant or API token cannot.");

/// <summary>A refusal with a machine reason, answered as <c>{ error, reason }</c> with the given status.</summary>
public sealed class ApiProblemException(int status, string reason, string message, TimeSpan? retryAfter = null)
    : Exception(message)
{
    public int Status { get; } = status;
    public string Reason { get; } = reason;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
