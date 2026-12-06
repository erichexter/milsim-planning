using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Notifications;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Announcements;

public sealed record SendAnnouncementRequest(string? Subject, string? Body);
public sealed record AnnouncementQueued(Guid BlastId, int RecipientCount);
public sealed record AnnouncementDto(Guid Id, string Subject, DateTime SentAt, int RecipientCount);

/// <summary>
/// Announcements to the side by email (CM1; the old NotificationBlastsController, whose database work sat
/// in the controller). Staff send; anyone on the side sees the log. An announcement goes only to rows
/// bound to an account, that is people who proved the address with Planning, never to every pasted email.
/// The text is stored as typed and HTML-encoded when the email is built (<see cref="NotificationWorker"/>).
/// </summary>
public sealed class AnnouncementService(
    AppDbContext db,
    IPlanAccess access,
    IActivityLog activity,
    INotificationQueue queue,
    TimeProvider clock,
    Microsoft.Extensions.Options.IOptions<AnnouncementLimits> limits)
{
    private AnnouncementLimits Limits => limits.Value;

    /// <summary>
    /// Advisory lock namespace for a plan's outgoing mail. Distinct from the upload namespaces, so a
    /// send and an upload on the same plan do not wait on each other.
    /// </summary>
    private const int LockClassPlanMail = 4;

    /// <summary>A stable 32-bit key for a plan id.</summary>
    internal static int PlanKey(Guid id)
    {
        Span<byte> bytes = stackalloc byte[16];
        id.TryWriteBytes(bytes);
        return BitConverter.ToInt32(bytes[..4]);
    }

    public async Task<AnnouncementQueued> SendAsync(Guid planId, SendAnnouncementRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        string subject = Problems.Required(request.Subject, "subject", "a subject", 200);
        string body = Problems.Required(request.Body, "body", "a message", 20_000);

        string side = await db.FactionPlans.Where(p => p.Id == planId).Select(p => p.SideName).FirstAsync(ct);
        /* A PLACE TO CLAIM HAS NO ADDRESS, so it cannot receive an announcement (#1000).
         *
         * `AccountId != null` already excludes it, because nobody has claimed it. The email filter
         * is here as well so the invariant is in the query rather than implied by another column:
         * if the AccountId rule ever changes, this does not silently start sending to nowhere. */
        List<string> recipients = await db.EventPlayers
            .Where(p => p.FactionPlanId == planId && p.AccountId != null && p.Email != null)
            .Select(p => p.Email!)
            .Distinct()
            .ToListAsync(ct);

        // Volume limits, per plan per day (M0 review M2). Checked after the recipient list is known, so
        // the recipient count can be checked too: ten announcements to a 200-player side is 2,000 emails,
        // and the count is what actually matters to the sending domain's reputation.
        //
        // Under the plan's advisory lock, and in one transaction with the row that records the send, for
        // the same reason the upload quota needs one: counting and then inserting lets two callers both
        // read "there is room" (pre-release review, minor).
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({LockClassPlanMail}, {PlanKey(planId)})", ct);

        DateTimeOffset now = clock.GetUtcNow();
        DateTime since = (now - TimeSpan.FromHours(Math.Max(1, Limits.WindowHours))).UtcDateTime;

        int sentToday = await db.NotificationBlasts
            .CountAsync(b => b.FactionPlanId == planId && b.SentAt > since, ct);
        if (sentToday >= Limits.MaxPerPlanPerDay)
        {
            throw new ApiProblemException(429, "tooManyAnnouncements",
                $"This plan has sent its {Limits.MaxPerPlanPerDay} announcements for today. "
                + "Try again tomorrow, or put the rest in the briefing.");
        }

        if (!Limits.UnlimitedRecipientPlanIds.Contains(planId))
        {
            // A side with more players than the daily cap could never send anything at all, and telling a
            // leader "too many recipients today" when the real answer is "your side is bigger than the
            // limit" sends them to try again tomorrow, forever.
            if (recipients.Count > Limits.MaxRecipientsPerPlanPerDay)
            {
                throw new ApiProblemException(429, "sideLargerThanDailyLimit",
                    $"This side has {recipients.Count} people, which is more than the "
                    + $"{Limits.MaxRecipientsPerPlanPerDay} emails a plan may send in a day. Ask the "
                    + "organizer to raise the limit for this plan; waiting will not help.");
            }

            // Counted from the RESERVED recipient count, not the delivered one. RecipientCount used to be
            // stored as 0 and filled in later by the worker, so several announcements sent in quick
            // succession all read "nothing sent yet" and sailed past the cap -- the same mistake as the
            // decision-email counter, measuring something that had not been written yet.
            int mailedToday = await db.NotificationBlasts
                .Where(b => b.FactionPlanId == planId && b.SentAt > since)
                .SumAsync(b => b.RecipientCount, ct);

            if (mailedToday + recipients.Count > Limits.MaxRecipientsPerPlanPerDay)
            {
                throw new ApiProblemException(429, "tooManyRecipientsToday",
                    $"This plan has emailed {mailedToday} of its {Limits.MaxRecipientsPerPlanPerDay} "
                    + "people for today, and this announcement would go to "
                    + $"{recipients.Count} more. Try again tomorrow.");
            }
        }

        var blast = new NotificationBlast
        {
            Id = Guid.NewGuid(),
            FactionPlanId = planId,
            Subject = subject,
            Body = body,
            SentAt = now.UtcDateTime,
            // RESERVED here, not left at zero for the worker to fill in. The cap above counts this
            // column, so leaving it at zero meant the next announcement a second later saw no usage at
            // all. The worker still overwrites it with the number actually delivered.
            RecipientCount = recipients.Count,
        };
        db.NotificationBlasts.Add(blast);
        activity.Record(planId, "announcement.sent", $"{subject} ({recipients.Count} recipients)");
        await db.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        await queue.EnqueueAsync(new BlastNotificationJob(planId, blast.Id, side, subject, body, recipients), ct);
        return new AnnouncementQueued(blast.Id, recipients.Count);
    }

    public async Task<List<AnnouncementDto>> ListAsync(Guid planId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.Player, ct);
        return await db.NotificationBlasts
            .Where(b => b.FactionPlanId == planId)
            .OrderByDescending(b => b.SentAt)
            .Select(b => new AnnouncementDto(b.Id, b.Subject, b.SentAt, b.RecipientCount))
            .ToListAsync(ct);
    }
}
