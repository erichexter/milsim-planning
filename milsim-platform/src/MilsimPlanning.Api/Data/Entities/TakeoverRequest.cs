namespace MilsimPlanning.Api.Data.Entities;

/// <summary>
/// A co-leader asking to take a side over, because the owner has gone quiet (#1011, Q21).
///
/// <para>S03 states the rule: "A co-leader can ask to take over Raven. BARON is emailed; with no
/// answer in 72 hours, the co-leader becomes owner."</para>
///
/// <para>The owner keeps control of their own side for three days. Silence is what hands it over,
/// not the asking, and a single "no" from the owner ends it.</para>
/// </summary>
public sealed class TakeoverRequest
{
    public Guid Id { get; set; }
    public Guid FactionPlanId { get; set; }

    /// <summary>The co-leader asking.</summary>
    public Guid RequestedByAccountId { get; set; }

    /// <summary>Who owned the side when the request was made.</summary>
    public Guid OwnerAccountId { get; set; }

    public DateTimeOffset RequestedAt { get; set; }

    /// <summary>
    /// When silence becomes a transfer. Stored rather than computed, so moving the window later
    /// cannot silently shorten a request that is already running.
    /// </summary>
    public DateTimeOffset AutoApproveAt { get; set; }

    /// <summary>Set when the owner says no. That ends it; the side does not move.</summary>
    public DateTimeOffset? DeclinedAt { get; set; }

    /// <summary>Set when the side actually moved, by the owner agreeing or by silence.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Set when the co-leader changes their mind before it is decided.</summary>
    public DateTimeOffset? WithdrawnAt { get; set; }

    public FactionPlan FactionPlan { get; set; } = null!;

    /// <summary>Still running: nobody has answered and it has not completed.</summary>
    public bool IsOpen => DeclinedAt is null && CompletedAt is null && WithdrawnAt is null;

    /// <summary>Silence has run its course.</summary>
    public bool IsDue(DateTimeOffset now) => IsOpen && AutoApproveAt <= now;

    /// <summary>S03: "with no answer in 72 hours".</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(72);
}
