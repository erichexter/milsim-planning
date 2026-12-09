using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Email;
using MilsimPlanning.Api.Files;
using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Plans;

/// <summary>
/// THE RETENTION RULE (#1128). Hex decided on 2026-12-08: "Delete an ended plan 12 months after its end date.
/// Email the owner a warning first. The owner can choose Keep, which resets the clock."
///
/// <para><b>THE END DATE.</b> <see cref="FactionPlan.EndsOn"/>, or <see cref="FactionPlan.StartsOn"/> for a one-day
/// event that has only a start. A plan with neither date has not ended, so this rule never deletes it. The 12 months
/// count from the day AFTER the end date, so the whole last day of the event is inside them.</para>
///
/// <para><b>KEEP.</b> Keep counts the 12 months again from the moment the owner chose it, when that is later than the
/// end date. It also clears the warning, so the owner gets a new one before the new date.</para>
///
/// <para><b>THE WARNING.</b> No plan is deleted less than <see cref="WarningDays"/> days after its owner was warned.
/// The deletion date is therefore the later of the due date and the warning plus 30 days. A warning that could not
/// be sent is not recorded, so a mail outage delays a delete instead of skipping the warning.</para>
/// </summary>
public static class PlanRetention
{
    public const int Months = 12;
    public const int WarningDays = 30;

    /// <summary>When the 12 months run out, or null for a plan with no dates.</summary>
    public static DateTimeOffset? DueAt(FactionPlan p)
    {
        if ((p.EndsOn ?? p.StartsOn) is not { } end) return null;
        DateTimeOffset fromEnd = new(end.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        DateTimeOffset due = fromEnd.AddMonths(Months);
        if (p.RetentionKeptAt is { } kept && kept.AddMonths(Months) > due) due = kept.AddMonths(Months);
        return due;
    }

    /// <summary>
    /// The date the plan goes, as the owner is told it: never sooner than 30 days after the warning, or after now when
    /// no warning went yet. Null for a plan with no dates.
    /// </summary>
    public static DateTimeOffset? DeletesAt(FactionPlan p, DateTimeOffset now)
    {
        if (DueAt(p) is not { } due) return null;
        DateTimeOffset notice = (p.RetentionWarnedAt ?? now).AddDays(WarningDays);
        return notice > due ? notice : due;
    }

    /// <summary>Is it time to send the warning? Thirty days before the due date, once.</summary>
    public static bool WarnNow(FactionPlan p, DateTimeOffset now) =>
        p.RetentionWarnedAt is null && DueAt(p) is { } due && now >= due.AddDays(-WarningDays);

    /// <summary>
    /// Does the Danger zone offer Keep? From the warning on, or in the last 30 days before the date: a Keep long
    /// before the date changes nothing the owner can see, so the button would only confuse.
    /// </summary>
    public static bool KeepOffered(FactionPlan p, DateTimeOffset now) =>
        p.RetentionWarnedAt is not null || (DeletesAt(p, now) is { } at && at <= now.AddDays(WarningDays));

    /// <summary>Is it time to delete? Only after a warning, and only on or after the date that warning named.</summary>
    public static bool DeleteNow(FactionPlan p, DateTimeOffset now) =>
        p.RetentionWarnedAt is not null && DeletesAt(p, now) is { } at && now >= at;

    /// <summary>
    /// The latest end date that can be due for a warning now. A plan that ends after it cannot be, even with no Keep,
    /// so the sweeper reads only plans at or before it. Keep only moves a date later, so this never misses one.
    /// </summary>
    public static DateOnly LatestEndToConsider(DateTimeOffset now) =>
        DateOnly.FromDateTime(now.AddDays(WarningDays).AddMonths(-Months).UtcDateTime);
}

/// <summary>
/// Applies <see cref="PlanRetention"/> (#1128): warns the owner, then deletes the plan with everything in it, through the
/// same erase the owner's Delete uses (<see cref="PlanErasure.EraseAsync"/>).
///
/// <para><b>WHAT STOPS IT.</b> The same things that stop the owner's Delete (<see cref="PlanErasure.DeleteStateAsync"/>),
/// and a sender token that is still live. The owner's Delete revokes the owner's own token with the owner's session;
/// a background job has no session, so it leaves such a plan alone and logs it. A blocked plan gets no warning either:
/// a warning that names a date the sweeper cannot keep would be false.</para>
/// </summary>
public sealed class PlanRetentionSweeper(IServiceProvider services, TimeProvider clock, ILogger<PlanRetentionSweeper> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Every six hours. A date that is 30 days away does not need a faster pass, and a first pass waits until
        // start-up is over.
        using PeriodicTimer timer = new(TimeSpan.FromHours(6));
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
            do
            {
                await SweepOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    /// <summary>One pass. Internal so a test can run it on the test clock without waiting for the timer.</summary>
    internal async Task SweepOnceAsync(CancellationToken ct)
    {
        try
        {
            DateTimeOffset now = clock.GetUtcNow();
            DateOnly latest = PlanRetention.LatestEndToConsider(now);
            DateTimeOffset keptBefore = now.AddDays(PlanRetention.WarningDays).AddMonths(-PlanRetention.Months);
            List<Guid> ids;
            using (IServiceScope scope = services.CreateScope())
            {
                AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                ids = await db.FactionPlans.AsNoTracking()
                    .Where(p => p.EndsOn <= latest || (p.EndsOn == null && p.StartsOn <= latest))
                    .Where(p => p.RetentionKeptAt == null || p.RetentionKeptAt <= keptBefore)
                    .OrderBy(p => p.EndsOn ?? p.StartsOn).Select(p => p.Id).ToListAsync(ct);
                // No batch limit: a plan that stays blocked (a side left in Tracking) would fill a fixed batch for
                // good, and no plan behind it would ever be warned. The list is only ids, one for each old plan.
            }

            // One scope for each plan, so one plan's failure cannot leave tracked rows in the next plan's save.
            foreach (Guid id in ids)
            {
                try
                {
                    using IServiceScope scope = services.CreateScope();
                    await ApplyAsync(scope.ServiceProvider, id, now, ct);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    log.LogWarning(ex, "Retention pass failed for plan {Plan}", id);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // A failed pass must never take the API down with it; the next pass tries again.
            log.LogWarning(ex, "Plan retention sweep failed");
        }
    }

    private async Task ApplyAsync(IServiceProvider sp, Guid planId, DateTimeOffset now, CancellationToken ct)
    {
        AppDbContext db = sp.GetRequiredService<AppDbContext>();
        FactionPlan? plan = await db.FactionPlans.FirstOrDefaultAsync(p => p.Id == planId, ct);
        if (plan is null) return;

        bool warn = PlanRetention.WarnNow(plan, now);
        bool delete = PlanRetention.DeleteNow(plan, now);
        if (!warn && !delete) return;

        (bool can, string? why) = await PlanErasure.DeleteStateAsync(db, plan, ct);
        if (can && await db.SenderTokens.AnyAsync(t => t.FactionPlanId == planId && t.RevokedAt == null && t.RevokeRequestedAt == null, ct))
            (can, why) = (false, "a sender token is still live");
        if (!can)
        {
            log.LogInformation("Retention keeps plan {Plan} for now: {Why}", planId, why);
            return;
        }

        if (delete)
        {
            await PlanErasure.EraseAsync(db, sp.GetRequiredService<UploadSlotService>(), plan, ct);
            log.LogInformation("Retention deleted plan {Plan}, warned at {Warned:o}", planId, plan.RetentionWarnedAt);
            return;
        }

        string? to = await db.FactionStaff.Where(s => s.FactionPlanId == planId && s.Role == StaffRole.Owner)
            .Select(s => s.Account.Email).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(to))
        {
            log.LogWarning("Retention cannot warn plan {Plan}: it has no owner address", planId);
            return;
        }

        DateTimeOffset at = PlanRetention.DeletesAt(plan, now)!.Value;
        string link = PublicUrls.PlanPage(PublicUrls.PlanBase(sp.GetRequiredService<IConfiguration>()), planId) + "/settings/danger";
        // Send first, record after. A send that throws leaves the warning unrecorded, and the next pass tries again.
        await sp.GetRequiredService<IEmailService>().SendAsync(Warning(to, plan, at, link), ct);
        plan.RetentionWarnedAt = now;
        await db.SaveChangesAsync(ct);
        log.LogInformation("Retention warned the owner of plan {Plan}: deletes on {At:o}", planId, at);
    }

    internal static OutgoingEmail Warning(string to, FactionPlan plan, DateTimeOffset at, string link)
    {
        string side = WithdrawService.SideOf(plan);
        string day = at.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
        string subject = $"{side}'s plan for {plan.EventName} will be deleted on {day}";
        string[] lines =
        [
            $"BLUFOR Planning deletes an ended plan {PlanRetention.Months} months after its end date, or {PlanRetention.Months} months after you last chose Keep.",
            $"On {day}, Planning deletes {side}'s plan and everything in it: the roster, units, briefing, maps, radio, announcements and files.",
            $"To keep the plan for another {PlanRetention.Months} months, open the link and choose Keep: {link}",
            "If you do nothing, the plan is deleted on that date. Its game in BLUFOR Tracking is not changed.",
        ];
        return new OutgoingEmail(to, subject, EmailHtml.Paragraphs(subject, lines), string.Join("\n\n", lines));
    }
}
