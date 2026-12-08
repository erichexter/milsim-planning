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
            case CoLeaderInviteJob invite:
                await email.SendAsync(BuildCoLeaderInvite(invite), ct);
                break;
            case JoinDecisionJob decision:
                await email.SendAsync(BuildJoinDecision(decision), ct);
                break;
            case SendOnHoldJob hold:
                await email.SendAsync(BuildSendOnHold(hold), ct);
                break;
            case SendReminderJob reminder:
            {
                EmailBatchResult result = await email.SendBatchAsync([.. reminder.RecipientEmails.Select(to => BuildSendReminder(to, reminder))], ct);
                if (result.Failed > 0)
                    sp.GetRequiredService<ILogger<NotificationWorker>>().LogWarning(
                        "Map reminder for {Side}: {Failed} of {Total} recipients failed", reminder.SideName, result.Failed, result.Outcomes.Count);
                break;
            }
            case SignUpOpenJob signUp:
            {
                EmailBatchResult result = await email.SendBatchAsync([.. signUp.RecipientEmails.Select(to => BuildSignUpOpen(to, signUp))], ct);
                if (result.Failed > 0)
                    sp.GetRequiredService<ILogger<NotificationWorker>>().LogWarning(
                        "Sign-up email for {Event}: {Failed} of {Total} recipients failed", signUp.EventName, result.Failed, result.Outcomes.Count);
                break;
            }
            case ImportInviteJob invite:
            {
                EmailBatchResult result = await email.SendBatchAsync(
                    [.. invite.RecipientEmails.Select(to => BuildImportInvite(to, invite))], ct);

                /* SAY WHO MISSED OUT. A batch that half failed is the case a leader has to know
                 * about: the people who did not get the link are waiting for one, and nothing else
                 * in the product would ever mention them. */
                if (result.Failed > 0)
                    sp.GetRequiredService<ILogger<NotificationWorker>>().LogWarning(
                        "Import invite for {Side}: {Failed} of {Total} recipients failed",
                        invite.SideName, result.Failed, result.Outcomes.Count);
                break;
            }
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

    /// <summary>
    /// The co-leader invitation (#1225). It says which side, who asks, and when the link stops working,
    /// because the reader may not know the sender's account name. The name is encoded by EmailHtml.
    /// </summary>
    internal static OutgoingEmail BuildCoLeaderInvite(CoLeaderInviteJob job)
    {
        string when = job.ExpiresAt.UtcDateTime.ToString("d MMMM yyyy, HH:mm 'UTC'");
        string subject = $"{job.InvitedBy} invited you to co-lead {job.SideName}";
        string line1 = $"{job.InvitedBy} asked you to co-lead {job.SideName} on BLUFOR Planning.";
        string line2 = $"Open the link to accept or decline. The link works until {when}.";
        return new OutgoingEmail(job.RecipientEmail, HeaderSafe(subject),
            EmailHtml.Paragraphs(subject, $"{line1}\n\n{line2}", job.AcceptUrl, "BLUFOR Planning."),
            $"{line1}\n\n{line2}\n\n{job.AcceptUrl}\n\nBLUFOR Planning.");
    }

    /// <summary>
    /// The email behind "we email you" on the join screens (#1232). Each kind says what happened and
    /// what to do next. An offer also says when it ends, because it lapses and the next person moves up.
    /// </summary>
    internal static OutgoingEmail BuildJoinDecision(JoinDecisionJob job)
    {
        string subject;
        string line1;
        string line2;
        switch (job.Kind)
        {
            case "approved":
                subject = $"You are on {job.SideName}";
                line1 = $"A leader approved you for {job.SideName} at {job.EventName}.";
                line2 = "You are on the side. Open the link to see your squad and the briefing.";
                break;
            case "offered":
                string until = job.OfferExpiresAt is { } t ? t.UtcDateTime.ToString("dddd d MMMM, HH:mm 'UTC'") : "soon";
                subject = $"A place opened on {job.SideName}";
                line1 = $"A place opened on {job.SideName} at {job.EventName}, and it is held for you.";
                line2 = $"Open the link and accept it before {until}. After that the place goes to the next person.";
                break;
            case "waitlisted":
                subject = $"{job.SideName} is full: you are on the waitlist";
                line1 = $"A leader approved you for {job.SideName} at {job.EventName}, but the side filled up first.";
                line2 = "You are on the waitlist. We email you again if a place opens.";
                break;
            default:
                subject = $"Your request to join {job.SideName}";
                line1 = $"A leader did not accept your request to join {job.SideName} at {job.EventName}.";
                line2 = "Your event ticket is not affected. Ask the leader if you have a question.";
                break;
        }

        string greeting = $"Hello {job.RecipientName},";
        string text = $"{greeting}\n\n{line1}\n\n{line2}" + (job.JoinUrl is null ? "" : $"\n\n{job.JoinUrl}") + "\n\nBLUFOR Planning.";
        string[] html = job.JoinUrl is null
            ? [greeting, line1, line2, "BLUFOR Planning."]
            : [greeting, line1, line2, job.JoinUrl, "BLUFOR Planning."];
        return new OutgoingEmail(job.RecipientEmail, HeaderSafe(subject), EmailHtml.Paragraphs(subject, html), text);
    }

    /// <summary>G02b: a scheduled send is on hold. It names the row, the time it must pass by, and where to fix it.</summary>
    internal static OutgoingEmail BuildSendOnHold(SendOnHoldJob job)
    {
        string subject = $"{job.SideName}: the send to Tracking is on hold";
        string line1 = $"Your scheduled send of {job.SideName} to BLUFOR Tracking is on hold. {job.Reason}";
        string line2 = $"It must pass again before {job.DueLabel}. Then the send goes on by itself.";
        string line3 = "Open Send to Tracking to fix it, change the time, or cancel.";
        return new OutgoingEmail(job.SenderEmail, HeaderSafe(subject),
            EmailHtml.Paragraphs(subject, $"{line1}\n\n{line2}\n\n{line3}", "BLUFOR Planning."),
            $"{line1}\n\n{line2}\n\n{line3}\n\nBLUFOR Planning.");
    }

    /// <summary>The 20:00 reminder: download the map while you still have signal.</summary>
    internal static OutgoingEmail BuildSendReminder(string to, SendReminderJob job)
    {
        string subject = $"{job.SideName}: download the map tonight";
        string line1 = $"The game for {job.SideName} starts tomorrow. There is little signal at the field.";
        string line2 = "Open BLUFOR Tracking now and download the event map, so you have it offline.";
        return new OutgoingEmail(to, HeaderSafe(subject),
            EmailHtml.Paragraphs(subject, $"{line1}\n\n{line2}", job.HelpUrl, "BLUFOR Planning."),
            $"{line1}\n\n{line2}\n\n{job.HelpUrl}\n\nBLUFOR Planning.");
    }

    /// <summary>Last year's players hear that this year's sign-up is open. It says nothing about any side.</summary>
    internal static OutgoingEmail BuildSignUpOpen(string to, SignUpOpenJob job)
    {
        string where = job.FieldName is null ? "" : $" at {job.FieldName}";
        string subject = $"Sign-up is open: {job.EventName}";
        string line1 = $"You played last year. Sign-up for {job.EventName}{where} on {job.StartsOn:ddd MMM d, yyyy} is open.";
        string line2 = "Open the link to sign up. The field puts players on sides, and you can name who you play with.";
        string line3 = job.SignUpUrl;

        return new OutgoingEmail(
            to,
            HeaderSafe(subject),
            EmailHtml.Paragraphs(subject, $"{line1}\n\n{line2}", line3, "BLUFOR Planning."),
            $"{line1}\n\n{line2}\n\n{line3}\n\nBLUFOR Planning.");
    }

    /// <summary>
    /// The link email an import sends (C03, R04).
    ///
    /// <para>It says who is asking and for which game before it asks for anything, because the
    /// person reading it gave their address to a ticket seller, not to us. "Confirm your email,
    /// then you are in" is R04's own sentence for what happens next.</para>
    /// </summary>
    internal static OutgoingEmail BuildImportInvite(string to, ImportInviteJob job)
    {
        string subject = $"{job.SideName} at {job.EventName}";
        string line1 = $"You are on the list for {job.SideName} at {job.EventName}.";
        string line2 = "Open the link to take your place. You confirm your email, pick a callsign, then you are in.";
        string line3 = job.JoinUrl;

        return new OutgoingEmail(
            to,
            HeaderSafe(subject),
            EmailHtml.Paragraphs(subject, $"{line1}\n\n{line2}", line3, "BLUFOR Planning."),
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
