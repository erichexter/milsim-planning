using System.Threading.Channels;

namespace MilsimPlanning.Api.Notifications;

/// <summary>An email job for <see cref="NotificationWorker"/>. Jobs carry plain text; the worker encodes it.</summary>
public abstract record NotificationJob;

/// <summary>An announcement to the side (CM1). <see cref="RecipientEmails"/> is fixed when it is queued.</summary>
public sealed record BlastNotificationJob(
    Guid PlanId,
    Guid NotificationBlastId,
    string SideName,
    string Subject,
    string Body,
    IReadOnlyList<string> RecipientEmails) : NotificationJob;

public sealed record SquadChangeJob(
    string RecipientEmail,
    string RecipientName,
    string SideName,
    string OldPlatoonName,
    string OldSquadName,
    string NewPlatoonName,
    string NewSquadName) : NotificationJob;

public sealed record RosterChangeDecisionJob(
    string RecipientEmail,
    string RecipientName,
    string EventName,
    string Decision,
    string RequestedChangeSummary,
    string? CommanderNote) : NotificationJob;

/// <summary>
/// The owner is told that a co-leader asked to take their side over (#1011).
///
/// <para>This email IS the protection. Three days of silence hands the side to somebody else, so
/// if it does not arrive the owner loses their side without ever being asked.</para>
/// </summary>
public sealed record TakeoverRequestedJob(
    string OwnerEmail,
    string RequestedBy,
    string SideName,
    DateTimeOffset AutoApproveAt) : NotificationJob;

/// <summary>
/// The side's link, sent to the people an import just added (boards C03 and R04).
///
/// <para>Queued ONLY when the leader ticked "Email them the link now", which both boards draw
/// unticked. <see cref="RecipientEmails"/> is fixed when the job is made, so a roster that changes
/// while the queue drains cannot widen the mail-out.</para>
/// </summary>
public sealed record ImportInviteJob(
    string SideName,
    string EventName,
    string JoinUrl,
    IReadOnlyList<string> RecipientEmails) : NotificationJob;

/// <summary>
/// A scheduled send is on hold (G02b: "We emailed you"). It goes to the sender, who is the one who can fix
/// the row and who must not find out by seeing nothing arrive in Tracking on the evening.
/// </summary>
public sealed record SendOnHoldJob(string SenderEmail, string SideName, string Reason, string DueLabel) : NotificationJob;

/// <summary>
/// The 20:00 reminder the night before: download the map (G02, README step 7). <see cref="RecipientEmails"/>
/// is fixed when the job is made. Queued only when the sender ticked the box and the send is done.
/// </summary>
public sealed record SendReminderJob(string SideName, string HelpUrl, IReadOnlyList<string> RecipientEmails) : NotificationJob;

/// <summary>
/// The email that asks somebody to co-lead a side (#1225, board A05). It carries the one link that opens
/// the accept page. The token is stored only as a hash, so this email is the only place the link exists.
/// </summary>
public sealed record CoLeaderInviteJob(
    string RecipientEmail,
    string SideName,
    string InvitedBy,
    DateTimeOffset ExpiresAt,
    string AcceptUrl) : NotificationJob;

/// <summary>
/// A leader's answer, or a freed place, reaches somebody who joined through the link (#1232, M9).
///
/// <para>The join screens say "we email you". This is that email. <see cref="Kind"/> is one of
/// <c>approved</c>, <c>waitlisted</c>, <c>offered</c> or <c>declined</c>. <see cref="OfferExpiresAt"/> is set
/// only for an offer, because the offer is the one answer that lapses if nobody reads it.</para>
/// </summary>
/// <summary>
/// Sign-up is open for this year's event (path B, K01 and K03, #1090). Queued once, when the organizer publishes
/// sign-up, and only when K01's "Email last year's players" box was ticked. <see cref="RecipientEmails"/> is fixed
/// when the job is made.
/// </summary>
public sealed record SignUpOpenJob(
    string EventName,
    string? FieldName,
    DateOnly StartsOn,
    string SignUpUrl,
    IReadOnlyList<string> RecipientEmails) : NotificationJob;

public sealed record JoinDecisionJob(
    string RecipientEmail,
    string RecipientName,
    string SideName,
    string EventName,
    string Kind,
    DateTimeOffset? OfferExpiresAt,
    string? JoinUrl) : NotificationJob;

public interface INotificationQueue
{
    ValueTask EnqueueAsync(NotificationJob job, CancellationToken ct = default);
    IAsyncEnumerable<NotificationJob> ReadAllAsync(CancellationToken ct);
}

/// <summary>
/// In-process queue, so a request that triggers email answers at once and the sending happens on
/// <see cref="NotificationWorker"/>. Bounded: when 500 jobs wait, the request waits too instead of
/// growing memory without limit. Jobs still queued when the process stops are lost; M2 may persist them.
/// </summary>
public sealed class NotificationQueue : INotificationQueue
{
    private readonly Channel<NotificationJob> _channel = Channel.CreateBounded<NotificationJob>(
        new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.Wait });

    public ValueTask EnqueueAsync(NotificationJob job, CancellationToken ct = default) => _channel.Writer.WriteAsync(job, ct);

    public IAsyncEnumerable<NotificationJob> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}
