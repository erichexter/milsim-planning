namespace MilsimPlanning.Api.Data.Entities;

/// <summary>
/// One row per recipient of a notification blast: who it was for, and what happened (#975).
///
/// WHY PER RECIPIENT AND NOT A COUNT. <see cref="NotificationBlast.RecipientCount"/> says how many
/// went. It cannot answer the question a leader actually asks after a blast, which is "did Dalton
/// get it" — and it cannot answer the one an admin asks, which is "which addresses failed, so we can
/// fix them". A count of 94 out of 97 names nobody.
///
/// Resend sends in batches of a hundred, so the outcome is known per CHUNK rather than per address;
/// every recipient in a chunk that was accepted is recorded as sent, and every recipient in a chunk
/// that failed is recorded as failed with the reason. That is an honest statement of what the
/// provider told us, and it is the level at which anything can be retried or chased.
/// </summary>
public class EmailDelivery
{
    public Guid Id { get; set; }

    public Guid NotificationBlastId { get; set; }

    /// <summary>
    /// The address it was addressed to. This is the shop's own roster, and an admin chasing a
    /// bounce needs the address rather than a hash of it.
    /// </summary>
    public string ToAddress { get; set; } = null!;

    public EmailDeliveryStatus Status { get; set; }

    /// <summary>Why it failed, when it did. Null on success.</summary>
    public string? Error { get; set; }

    public DateTimeOffset At { get; set; }

    public NotificationBlast NotificationBlast { get; set; } = null!;
}

public enum EmailDeliveryStatus
{
    /// <summary>Resend accepted it. Not the same as "it arrived": a bounce is a later event.</summary>
    Sent = 1,

    /// <summary>The provider refused the chunk this address was in, after any retries.</summary>
    Failed = 2,
}
