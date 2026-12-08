using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Notifications;

namespace MilsimPlanning.Api.Send;

/// <summary>
/// Runs scheduled sends when their time comes, and holds them when the check fails (#1054, boards G02
/// and G02b). One <see cref="TickAsync"/> is one look at the clock, so a test drives it with a fake clock
/// and does not wait. <see cref="SendSchedulerRunner"/> calls it once a minute. It has no signed-in
/// person, so it writes the send's own log and not the plan's activity log (which names the person who acted).
///
/// <para><b>EVERY TICK CHECKS BEFORE IT SENDS.</b> A send scheduled on Monday is not the same side on
/// Friday. The tick runs the same required check G01 shows, on the saved results (it calls no tile
/// server). A row that fails puts the send ON HOLD with the reason, and the sender is emailed once. The
/// hold clears by itself when the row passes again; if that is after the send time, the send goes then.
/// A send never starts on a failed check, and it does not wait for a person to press a button when the
/// check recovers.</para>
///
/// <para><b>THE SENDER'S ACCESS IS CHECKED TOO.</b> The send runs with the sender's own Tracking token
/// (#1049). After a takeover the new owner has none until they confirm, and a token that was revoked
/// cannot send. Both hold the send, in words, instead of starting it and stopping on the first part.</para>
/// </summary>
public sealed class SendScheduler(
    AppDbContext db, SendCheckService check, SenderTokenService tokens, SendJobQueue queue, INotificationQueue mail,
    TimeProvider clock, IConfiguration config, ILogger<SendScheduler> log)
{
    public async Task TickAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        // A deployment where sending is off does not hold or send anything: the schedule waits.
        if (config.GetValue("Send:Enabled", false))
        {
            foreach (Guid id in await db.SendJobs.Where(j => j.State == SendJobState.Scheduled).Select(j => j.Id).ToListAsync(ct))
            {
                try { await WorkAsync(id, now, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    db.ChangeTracker.Clear();   // one bad job must not stop the others
                    log.LogWarning(ex, "Scheduled send {JobId} could not be looked at", id);
                }
            }
        }
        await RemindAsync(now, ct);
    }

    private async Task WorkAsync(Guid jobId, DateTimeOffset now, CancellationToken ct)
    {
        SendJob job = await db.SendJobs.FirstAsync(j => j.Id == jobId, ct);
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == job.FactionPlanId, ct);
        DateTimeOffset? due = SendSchedule.Due(job, plan);

        // The event date moved: say so, so the leader can see why the time on the screen changed.
        if (due is not null && due != job.DueAt)
        {
            if (job.DueAt is not null)
                db.SendLog.Add(new SendLogEntry { SendJobId = job.Id, At = now, Text = $"time moved to {SendSchedule.Label(due.Value, plan.TimeZone!)}" });
            job.DueAt = due;
        }

        (string? row, string? reason) = await HoldAsync(job, ct);
        if (reason is not null)
        {
            if (reason.Length > 500) reason = reason[..500];   // the column's width
            bool isNew = job.HoldReason != reason;
            job.HoldRow = row;
            job.HoldReason = reason;
            if (isNew)
            {
                job.HoldAt = now;
                db.SendLog.Add(new SendLogEntry { SendJobId = job.Id, At = now, Text = $"on hold: {reason}" });
                string? to = await db.Accounts.AsNoTracking().Where(a => a.Id == job.SenderAccountId).Select(a => a.Email).FirstOrDefaultAsync(ct);
                if (to is not null)
                    await mail.EnqueueAsync(new SendOnHoldJob(to, plan.ShortName ?? plan.SideName, reason,
                        due is { } d && plan.TimeZone is { Length: > 0 } z ? SendSchedule.Label(d, z) : "the game starts"), ct);
            }
            await db.SaveChangesAsync(ct);
            return;
        }

        if (job.HoldReason is not null)
        {
            job.HoldReason = null; job.HoldRow = null; job.HoldAt = null;
            db.SendLog.Add(new SendLogEntry { SendJobId = job.Id, At = now, Text = "hold cleared" });
        }
        if (due is { } at && at <= now)
        {
            job.State = SendJobState.Queued;
            db.SendLog.Add(new SendLogEntry { SendJobId = job.Id, At = now, Text = "scheduled send started" });
            await db.SaveChangesAsync(ct);
            queue.Enqueue(job.Id);
            return;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The first thing that stops this send now, in words, or null.</summary>
    private async Task<(string? Row, string? Reason)> HoldAsync(SendJob job, CancellationToken ct)
    {
        // A send that changed hands is held until the new sender confirms: keep that reason as it is.
        if (job.HoldRow == "sender" && await tokens.OpenAsync(job.FactionPlanId, job.SenderAccountId, ct) is null)
            return ("sender", job.HoldReason);

        SendCheck verdict = await check.CheckForSchedulerAsync(job.FactionPlanId, ct);
        SendCheckRow? failed = verdict.Required.FirstOrDefault(r => r.State == "fail");
        if (failed is not null) return (failed.Key, $"The check failed: {failed.Title}. {failed.Detail}");

        if (await tokens.OpenAsync(job.FactionPlanId, job.SenderAccountId, ct) is null)
            return ("sender", "The sender's Tracking access is missing. The sender opens Send to Tracking and confirms.");
        return (null, null);
    }

    /// <summary>The 20:00 reminder, once, for a send that is done and whose sender asked for it.</summary>
    private async Task RemindAsync(DateTimeOffset now, CancellationToken ct)
    {
        List<SendJob> jobs = await db.SendJobs.Where(j => j.State == SendJobState.Done && j.RemindPlayers && j.ReminderSentAt == null).ToListAsync(ct);
        foreach (SendJob job in jobs)
        {
            FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == job.FactionPlanId, ct);
            // A withdrawn side's game has ended: "download the event map" after "the game ended" is wrong (review M1d M2, #1289).
            // Withdraw also clears the flag; this check covers a flag set by any other route.
            if (plan.Status == PlanStatus.Ended) continue;
            if (SendSchedule.ReminderAt(plan) is not { } at || SendSchedule.Start(plan) is not { } start || now < at || now >= start) continue;

            var rows = await db.EventPlayers.AsNoTracking()
                .Where(p => p.FactionPlanId == job.FactionPlanId && p.Status == RosterStatus.OnTheSide && p.Email != null && p.AccountId != null)
                .Select(p => new { p.Email, p.AccountId }).ToListAsync(ct);
            List<Guid> ids = rows.Select(r => r.AccountId!.Value).Distinct().ToList();
            HashSet<Guid> confirmed = (await db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id)).ToListAsync(ct))
                .Where(a => a.IsEmailConfirmed).Select(a => a.Id).ToHashSet();   // confirmed is worked out in code, not in the database
            List<string> to = rows.Where(r => confirmed.Contains(r.AccountId!.Value)).Select(r => r.Email!).Distinct().ToList();
            job.ReminderSentAt = now;   // marked first and saved with the queue call: a crash between them loses one reminder, never sends two
            db.SendLog.Add(new SendLogEntry { SendJobId = job.Id, At = now, Text = $"map reminder sent to {to.Count} players" });
            await db.SaveChangesAsync(ct);
            if (to.Count > 0)
            {
                // Tracking's help page sits at the site root, beside "/plan", not under it (#1270).
                string siteRoot = PublicUrls.SiteRoot(config);
                await mail.EnqueueAsync(new SendReminderJob(plan.ShortName ?? plan.SideName, $"{siteRoot}/airsoft/help/download-map", to), ct);
            }
        }
    }
}

/// <summary>Calls <see cref="SendScheduler.TickAsync"/> once a minute. A failed tick is logged and the next one runs.</summary>
public sealed class SendSchedulerRunner(IServiceProvider services, ILogger<SendSchedulerRunner> log, IConfiguration config) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, config.GetValue("Send:SchedulerSeconds", 60))));
        try
        {
            do
            {
                try
                {
                    using IServiceScope scope = services.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<SendScheduler>().TickAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    log.LogWarning(ex, "Send scheduler tick failed");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { }
    }
}
