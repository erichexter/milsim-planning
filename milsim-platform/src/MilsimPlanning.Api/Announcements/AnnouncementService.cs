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
public sealed class AnnouncementService(AppDbContext db, IPlanAccess access, IActivityLog activity, INotificationQueue queue, TimeProvider clock)
{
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

        var blast = new NotificationBlast
        {
            Id = Guid.NewGuid(),
            FactionPlanId = planId,
            Subject = subject,
            Body = body,
            SentAt = clock.GetUtcNow().UtcDateTime,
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
