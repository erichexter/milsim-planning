using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Notifications;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Announcements;

/// <param name="Audience">Who it is for (CM1): <c>everyone</c> (the default), <c>leaders</c>, <c>coLeaders</c> or <c>notInSquad</c>.</param>
public sealed record SendAnnouncementRequest(string? Subject, string? Body, string? Audience = null);
public sealed record AnnouncementQueued(Guid BlastId, int RecipientCount);

/// <summary>
/// One sent announcement, for the Sent list (CM1). <paramref name="Delivered"/> and
/// <paramref name="Failed"/> come from the per-recipient rows (#975); <paramref name="Sending"/> is
/// true until the worker has written them. The three counts are for staff only and are null for
/// anybody else: how many people a leaders-only note reached is not a player's business.
/// </summary>
public sealed record AnnouncementDto(
    Guid Id, string Subject, string Body, DateTime SentAt, int? RecipientCount,
    string Audience, int? Delivered, int? Failed, bool Sending);

/// <summary>One "To" chip on CM1, with how many addresses it would email now.</summary>
public sealed record AudienceOption(string Key, string Label, int EmailCount);

/// <summary>The draft CM1 offers after the event's dates or times moved (#1034).</summary>
public sealed record FactsDraft(string Subject, string Body, DateTimeOffset ChangedAt);

/// <summary>
/// What the leader needs to write one (CM1). <paramref name="NoAccountYet"/> counts people on the
/// side whom no email can reach, because they have not claimed their row with a BLUFOR account.
/// </summary>
public sealed record ComposeView(string SideName, string ShortName, IReadOnlyList<AudienceOption> Audiences, int NoAccountYet, FactsDraft? FactsDraft);

/// <summary>What happened to one address (#975), for the leader chasing a failure.</summary>
public sealed record DeliveryDto(string Address, string Status, string? Error, DateTimeOffset At);

/// <summary>
/// Announcements to the side by email (CM1; the old NotificationBlastsController, whose database work sat
/// in the controller). Staff send; anyone on the side sees the log. An announcement goes only to rows
/// bound to an account, that is people who proved the address with Planning, never to every pasted email.
/// The text is stored as typed and HTML-encoded when the email is built (<see cref="NotificationWorker"/>).
/// </summary>
public sealed class AnnouncementService(
    AppDbContext db,
    IPlanAccess access,
    ICurrentUser me,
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

        string audience = AudienceKey(request.Audience);

        string side = await db.FactionPlans.Where(p => p.Id == planId).Select(p => p.SideName).FirstAsync(ct);
        /* An audience nobody in it can be emailed is still sent, and logged with no recipients: a
         * leader who posts it in their group by hand still wants it on the side's list. */
        List<string> recipients = await RecipientsAsync(planId, audience, ct);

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
            Audience = audience,
        };
        db.NotificationBlasts.Add(blast);
        activity.Record(planId, "announcement.sent", $"{subject} ({recipients.Count} recipients)");
        await db.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        await queue.EnqueueAsync(new BlastNotificationJob(planId, blast.Id, side, subject, body, recipients), ct);
        return new AnnouncementQueued(blast.Id, recipients.Count);
    }

    /// <summary>
    /// The announcements this caller may read, newest first.
    ///
    /// <para><b>A PLAYER READS ONLY WHAT WAS SENT TO THEM.</b> Staff read every one. Anybody else reads
    /// an announcement to everyone on the side, one to the leaders when they lead a platoon or a squad,
    /// and one to the people not in a squad when they are not in one now. A leaders-only or
    /// co-leaders-only note is exactly the thing the rest of the side must not read (Wolf, review of
    /// #1157). The rule matches who <see cref="RecipientsAsync"/> would email today.</para>
    /// </summary>
    public async Task<List<AnnouncementDto>> ListAsync(Guid planId, CancellationToken ct = default)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.Player, ct);
        IQueryable<NotificationBlast> blasts = db.NotificationBlasts.Where(b => b.FactionPlanId == planId);

        if (PlanAccess.IsStaff(role))
            return await blasts
                .OrderByDescending(b => b.SentAt)
                .Select(b => new AnnouncementDto(
                    b.Id, b.Subject, b.Body, b.SentAt, b.RecipientCount, b.Audience,
                    db.EmailDeliveries.Count(d => d.NotificationBlastId == b.Id && d.Status == EmailDeliveryStatus.Sent),
                    db.EmailDeliveries.Count(d => d.NotificationBlastId == b.Id && d.Status == EmailDeliveryStatus.Failed),
                    !db.EmailDeliveries.Any(d => d.NotificationBlastId == b.Id) && b.RecipientCount > 0))
                .ToListAsync(ct);

        var mine = new List<string> { Everyone };
        if (role is PlanRole.PlatoonLeader or PlanRole.SquadLeader) mine.Add(Leaders);
        Guid accountId = me.AccountId;
        bool unassigned = await db.EventPlayers.AnyAsync(p =>
            p.FactionPlanId == planId && p.AccountId == accountId && p.Status == RosterStatus.OnTheSide && p.SquadId == null, ct);
        if (unassigned) mine.Add(NotInSquad);

        return await blasts
            .Where(b => mine.Contains(b.Audience))
            .OrderByDescending(b => b.SentAt)
            .Select(b => new AnnouncementDto(b.Id, b.Subject, b.Body, b.SentAt, null, b.Audience, null, null, false))
            .ToListAsync(ct);
    }

    // ── CM1 (#1034): audiences, the facts-change draft, delivery results ─────────────────────────

    public const string Everyone = "everyone";
    public const string Leaders = "leaders";
    public const string CoLeaders = "coLeaders";
    public const string NotInSquad = "notInSquad";
    private static readonly string[] AudienceKeys = [Everyone, Leaders, CoLeaders, NotInSquad];

    /// <summary>The machine name of an audience; blank is everyone, anything unknown is refused.</summary>
    public static string AudienceKey(string? audience)
    {
        if (string.IsNullOrWhiteSpace(audience)) return Everyone;
        string key = AudienceKeys.FirstOrDefault(k => string.Equals(k, audience.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ApiProblemException(400, "badAudience", "Choose who it is for: everyone, leaders, co-leaders, or not in a squad yet.");
        return key;
    }

    /// <summary>
    /// The addresses an audience emails, as of now.
    ///
    /// <para><b>ONLY ROWS SOMEBODY HOLDS.</b> A roster row counts when a BLUFOR account claimed it
    /// (<c>AccountId</c> set) and its place is on the side. A pasted address nobody claimed is never
    /// emailed: otherwise anyone could paste a list of scraped addresses into a roster and mail them
    /// from our domain. A place to claim has no address at all (#1000). Waitlisted and waiting
    /// people are not on the side yet, so "everyone on Raven" does not include them.</para>
    ///
    /// <para>Leaders are the platoon and squad leaders on the roster plus the faction leader and
    /// co-leaders, who need not be on the roster at all. Co-leaders is the staff alone.</para>
    /// </summary>
    private async Task<List<string>> RecipientsAsync(Guid planId, string audience, CancellationToken ct)
    {
        IQueryable<EventPlayer> held = db.EventPlayers.Where(p =>
            p.FactionPlanId == planId && p.AccountId != null && p.Email != null && p.Status == RosterStatus.OnTheSide);
        IQueryable<string> staff = db.FactionStaff.Where(s => s.FactionPlanId == planId).Select(s => s.Account.Email);

        List<string> emails = audience switch
        {
            Leaders => (await held.Where(p => p.UnitRole == UnitRole.PlatoonLeader || p.UnitRole == UnitRole.SquadLeader)
                    .Select(p => p.Email!).ToListAsync(ct))
                .Concat(await staff.ToListAsync(ct)).ToList(),
            CoLeaders => await staff.ToListAsync(ct),
            NotInSquad => await held.Where(p => p.SquadId == null).Select(p => p.Email!).ToListAsync(ct),
            _ => await held.Select(p => p.Email!).ToListAsync(ct),
        };
        return emails.Select(e => e.Trim().ToLowerInvariant()).Where(e => e.Length > 0).Distinct().ToList();
    }

    /// <summary>
    /// CM1's left card: the audiences with their counts, who cannot be emailed, and the draft that a
    /// moved date offers. Staff only.
    /// </summary>
    public async Task<ComposeView> ComposeAsync(Guid planId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        var plan = await db.FactionPlans.AsNoTracking().Where(p => p.Id == planId)
            .Select(p => new { p.SideName, Short = p.ShortName ?? p.SideName }).FirstAsync(ct);

        var audiences = new List<AudienceOption>();
        foreach ((string key, string label) in new[]
                 {
                     (Everyone, $"Everyone on {plan.Short}"),
                     (Leaders, "Leaders only"),
                     (CoLeaders, "Co-leaders"),
                     (NotInSquad, "Not in a squad yet"),
                 })
            audiences.Add(new AudienceOption(key, label, (await RecipientsAsync(planId, key, ct)).Count));

        int noAccount = await db.EventPlayers.CountAsync(p =>
            p.FactionPlanId == planId && p.Status == RosterStatus.OnTheSide && p.AccountId == null, ct);

        return new ComposeView(plan.SideName, plan.Short, audiences, noAccount, await FactsDraftAsync(planId, ct));
    }

    /// <summary>
    /// A draft, when the event's dates or times moved after the last announcement (#1034). The
    /// change itself wrote the text (<see cref="FactionPlanService"/> records <c>plan.datesMoved</c>),
    /// so the draft says exactly what moved. Sending any announcement afterwards retires it.
    /// </summary>
    private async Task<FactsDraft?> FactsDraftAsync(Guid planId, CancellationToken ct)
    {
        var moved = await db.PlanActivities.AsNoTracking()
            .Where(a => a.FactionPlanId == planId && a.Action == FactionPlanService.DatesMovedAction)
            .OrderByDescending(a => a.At)
            .Select(a => new { a.At, a.Detail })
            .FirstOrDefaultAsync(ct);
        if (moved is null) return null;

        DateTime? lastSent = await db.NotificationBlasts.Where(b => b.FactionPlanId == planId)
            .MaxAsync(b => (DateTime?)b.SentAt, ct);
        if (lastSent is { } sent && sent >= moved.At.UtcDateTime) return null;

        return new FactsDraft("The event times changed", moved.Detail ?? "The event moved.", moved.At);
    }

    /// <summary>Per-recipient results for one announcement (#975). Staff only: it lists addresses.</summary>
    public async Task<List<DeliveryDto>> DeliveriesAsync(Guid planId, Guid blastId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        bool ours = await db.NotificationBlasts.AnyAsync(b => b.Id == blastId && b.FactionPlanId == planId, ct);
        if (!ours) throw Problems.NotFound("announcement");

        List<EmailDelivery> rows = await db.EmailDeliveries.AsNoTracking()
            .Where(d => d.NotificationBlastId == blastId)
            .ToListAsync(ct);
        // Failures first: they are the ones a leader opens this list to find.
        return rows
            .OrderBy(d => d.Status == EmailDeliveryStatus.Failed ? 0 : 1).ThenBy(d => d.ToAddress)
            .Select(d => new DeliveryDto(d.ToAddress, d.Status == EmailDeliveryStatus.Sent ? "sent" : "failed", d.Error, d.At))
            .ToList();
    }
}
