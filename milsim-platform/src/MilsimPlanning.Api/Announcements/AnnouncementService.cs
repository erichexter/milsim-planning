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

    public async Task<AnnouncementQueued> SendAsync(Guid planId, SendAnnouncementRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        string subject = Problems.Required(request.Subject, "subject", "a subject", 200);
        string body = Problems.Required(request.Body, "body", "a message", 20_000);

        string side = await db.FactionPlans.Where(p => p.Id == planId).Select(p => p.SideName).FirstAsync(ct);
        List<string> recipients = await db.EventPlayers
            .Where(p => p.FactionPlanId == planId && p.AccountId != null)
            .Select(p => p.Email)
            .Distinct()
            .ToListAsync(ct);

        // Volume limits, per plan per day (M0 review M2). Checked after the recipient list is known, so
        // the recipient count can be checked too: ten announcements to a 200-player side is 2,000 emails,
        // and the count is what actually matters to the sending domain's reputation.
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

        int mailedToday = await db.NotificationBlasts
            .Where(b => b.FactionPlanId == planId && b.SentAt > since)
            .SumAsync(b => b.RecipientCount, ct);
        if (mailedToday + recipients.Count > Limits.MaxRecipientsPerPlanPerDay)
        {
            throw new ApiProblemException(429, "tooManyRecipientsToday",
                $"This plan has emailed its {Limits.MaxRecipientsPerPlanPerDay} people for today. "
                + "Try again tomorrow.");
        }

        var blast = new NotificationBlast
        {
            Id = Guid.NewGuid(),
            FactionPlanId = planId,
            Subject = subject,
            Body = body,
            SentAt = now.UtcDateTime,
            RecipientCount = 0,   // set by the worker to the number actually sent
        };
        db.NotificationBlasts.Add(blast);
        activity.Record(planId, "announcement.sent", $"{subject} ({recipients.Count} recipients)");
        await db.SaveChangesAsync(ct);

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
