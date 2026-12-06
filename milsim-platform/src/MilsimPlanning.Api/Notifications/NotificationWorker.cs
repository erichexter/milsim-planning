using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Email;

namespace MilsimPlanning.Api.Notifications;

/// <summary>
/// Sends the queued notification emails through <see cref="IEmailService"/> (batches of 100 for an
/// announcement). Kept from the old worker, with one fix: every leader- or player-written piece of text
/// (subject, body, names, notes) is HTML-encoded by <see cref="EmailHtml"/>. The old BuildBlastHtml put
/// the subject and body into the HTML as they were typed, so a leader could put live HTML into every
/// player's inbox.
/// </summary>
public sealed class NotificationWorker(INotificationQueue queue, IServiceProvider services, ILogger<NotificationWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (NotificationJob job in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                await using AsyncServiceScope scope = services.CreateAsyncScope();
                await ProcessAsync(job, scope.ServiceProvider, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                log.LogError(ex, "Notification job {JobType} failed", job.GetType().Name);
            }
        }
    }

    internal static async Task ProcessAsync(NotificationJob job, IServiceProvider sp, CancellationToken ct)
    {
        IEmailService email = sp.GetRequiredService<IEmailService>();
        switch (job)
        {
            case BlastNotificationJob blast:
            {
                AppDbContext db = sp.GetRequiredService<AppDbContext>();
                TimeProvider clock = sp.GetRequiredService<TimeProvider>();
                ILogger<NotificationWorker> jobLog = sp.GetRequiredService<ILogger<NotificationWorker>>();

                OutgoingEmail[] mails = blast.RecipientEmails.Select(to => BuildBlast(to, blast)).ToArray();
                EmailBatchResult result = mails.Length == 0
                    ? new EmailBatchResult([])
                    : await email.SendBatchAsync(mails, ct);

                /* One row per recipient (#975). A count of 94 out of 97 names nobody, and the first
                 * question after a blast is always about a particular person. */
                DateTimeOffset at = clock.GetUtcNow();
                db.EmailDeliveries.AddRange(result.Outcomes.Select(o => new EmailDelivery
                {
                    NotificationBlastId = blast.NotificationBlastId,
                    ToAddress = o.To.Length > 320 ? o.To[..320] : o.To,
                    Status = o.Ok ? EmailDeliveryStatus.Sent : EmailDeliveryStatus.Failed,
                    Error = o.Error is { Length: > 500 } e ? e[..500] : o.Error,
                    At = at,
                }));
                await db.SaveChangesAsync(ct);

                if (result.Failed > 0)
                    jobLog.LogWarning("Blast {Blast}: {Failed} of {Total} recipients failed",
                        blast.NotificationBlastId, result.Failed, result.Outcomes.Count);

                await db.NotificationBlasts
                    .Where(b => b.Id == blast.NotificationBlastId)
                    .ExecuteUpdateAsync(s => s.SetProperty(b => b.RecipientCount, result.Sent), ct);
                break;
            }
            case SquadChangeJob move:
                await email.SendAsync(BuildSquadChange(move), ct);
                break;
            case RosterChangeDecisionJob decision:
                await email.SendAsync(BuildRosterDecision(decision), ct);
                break;
            case TakeoverRequestedJob takeover:
                await email.SendAsync(BuildTakeoverRequested(takeover), ct);
                break;
        }
    }

    /// <summary>
    /// The one email that starts the 72 hour clock (#1011). It says what was asked, by whom, when
    /// it happens, and how to stop it, because the owner may be reading it on a phone between other
    /// things and has three days to act.
    /// </summary>
    internal static OutgoingEmail BuildTakeoverRequested(TakeoverRequestedJob job)
    {
        string when = job.AutoApproveAt.UtcDateTime.ToString("dddd d MMMM, HH:mm 'UTC'");
        string subject = $"{job.RequestedBy} asked to take over {job.SideName}";
        string line1 = $"{job.RequestedBy} asked to become the faction leader of {job.SideName}.";
        string line2 = $"If you do not answer by {when}, they become the leader and you become a co-leader.";
        string line3 = "Open Faction settings to say no, or to hand it over now.";

        return new OutgoingEmail(
            job.OwnerEmail,
            HeaderSafe(subject),
            EmailHtml.Paragraphs(subject, $"{line1}\n\n{line2}\n\n{line3}", "BLUFOR Planning."),
            $"{line1}\n\n{line2}\n\n{line3}\n\nBLUFOR Planning.");
    }

    internal static OutgoingEmail BuildBlast(string to, BlastNotificationJob job) =>
        new(to,
            HeaderSafe($"{job.SideName}: {job.Subject}"),
            EmailHtml.Paragraphs(job.Subject, job.Body, $"Sent to {job.SideName} from BLUFOR Planning."),
            $"{job.Subject}\n\n{job.Body}\n\nSent to {job.SideName} from BLUFOR Planning.");

    internal static OutgoingEmail BuildSquadChange(SquadChangeJob job)
    {
        string from = $"{job.OldSquadName}, {job.OldPlatoonName}";
        string toUnit = $"{job.NewSquadName}, {job.NewPlatoonName}";
        return new(job.RecipientEmail,
            HeaderSafe($"{job.SideName}: your squad assignment changed"),
            EmailHtml.Paragraphs("Squad assignment updated",
                $"Hello {job.RecipientName},",
                $"Your assignment in {job.SideName} has changed.",
                $"From: {from}",
                $"To: {toUnit}"),
            $"Hello {job.RecipientName},\n\nYour assignment in {job.SideName} has changed.\nFrom: {from}\nTo: {toUnit}");
    }

    internal static OutgoingEmail BuildRosterDecision(RosterChangeDecisionJob job)
    {
        bool approved = string.Equals(job.Decision, "approved", StringComparison.OrdinalIgnoreCase);
        string outcome = approved ? "approved" : "denied";
        var paragraphs = new List<string>
        {
            $"Hello {job.RecipientName},",
            $"Your roster change request has been {outcome}.",
            $"Event: {job.EventName}",
            $"Requested change: {job.RequestedChangeSummary}",
        };
        if (!string.IsNullOrWhiteSpace(job.CommanderNote)) paragraphs.Add($"Leader's note: {job.CommanderNote}");
        return new(job.RecipientEmail,
            HeaderSafe($"Roster change request {outcome}"),
            EmailHtml.Paragraphs("Roster change decision", paragraphs.ToArray()),
            string.Join("\n\n", paragraphs));
    }

    /// <summary>A subject is a header, not HTML: no line breaks or control characters, at most 200 characters.</summary>
    internal static string HeaderSafe(string subject)
    {
        string s = new(subject.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
        return s.Length > 200 ? s[..200] : s;
    }
}
