using MilsimPlanning.Api.Auth;

namespace MilsimPlanning.Api.Infrastructure;

/// <summary>
/// The refusals the plan's child routes share. A child id that is not in the plan named by the route is
/// answered exactly like one that does not exist, so ids from another plan cannot be probed (IDOR).
/// </summary>
public static class Problems
{
    public static ApiProblemException NotFound(string what) =>
        new(404, "notFound", $"That {what} is not in this plan.");

    public static ApiProblemException NotOnRoster() =>
        new(404, "notOnRoster", "You are not on this side's roster.");

    public static ApiProblemException Invalid(string reason, string message) => new(400, reason, message);

    /// <summary>Trims <paramref name="value"/> and checks it is present and at most <paramref name="max"/> characters.</summary>
    public static string Required(string? value, string field, string label, int max)
    {
        string v = (value ?? "").Trim();
        if (v.Length == 0) throw new ApiProblemException(400, field + "Blank", $"Enter {label}.");
        if (v.Length > max) throw new ApiProblemException(400, field + "TooLong", $"At most {max} characters.");
        return v;
    }

    /// <summary>Trims <paramref name="value"/>; blank becomes null.</summary>
    public static string? Optional(string? value, string field, int max)
    {
        string v = (value ?? "").Trim();
        if (v.Length == 0) return null;
        if (v.Length > max) throw new ApiProblemException(400, field + "TooLong", $"At most {max} characters.");
        return v;
    }
}
