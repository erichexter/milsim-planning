using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Plans;
using Npgsql;

namespace MilsimPlanning.Api.Send;

/// <summary>Start a send. <c>Into</c> is "new" (or left out) for a new game, or the id of a Tracking game the sender owns.</summary>
/// <summary>
/// Start a send. <c>Into</c> is "new" (or left out) for a new game, or the id of a Tracking game the sender owns.
/// <c>When</c> is "now" (or left out), "evening" (the evening before, moving with the date: G02's default) or a
/// date and time with an offset, which stays where the sender put it. <c>RemindPlayers</c> is G02's unticked
/// "reminder at 20:00 the night before" box.
/// </summary>
public sealed record StartSendRequest(string? Into, string? When, bool? RemindPlayers = null);

/// <summary>Move a scheduled send: "evening" or a date and time with an offset.</summary>
public sealed record ChangeSendTimeRequest(string? When);

/// <summary>A scheduled send as G02b shows it.</summary>
public sealed record SendScheduleView(
    DateTimeOffset? DueAt, string? DueLabel, bool FollowsDate, string? Zone, string? HoldReason, string? HoldRow, DateTimeOffset? HoldAt,
    bool RemindPlayers, string ScheduledBy);

public sealed record SendStepView(string Key, string Title, string State, string? Detail, string? Error);
public sealed record SendLogView(DateTimeOffset At, string Text);

/// <summary>
/// A send as G04 shows it: its parts in order, its log, and whose it is. <c>Emailed</c> is how many players
/// have their email (#1274): the last part can stop after some mails went out, and the screen must say so.
/// </summary>
public sealed record SendJobView(
    Guid Id, string State, bool Mine, bool CanRetry, string SenderName, string? Error,
    IReadOnlyList<SendStepView> Steps, IReadOnlyList<SendLogView> Log, DateTimeOffset CreatedAt, DateTimeOffset? FinishedAt,
    SendScheduleView? Schedule = null, int Emailed = 0, string Kind = SendJobKinds.Send, bool CanDrop = false);

/// <summary>The runner's in-box: ids of jobs to do.</summary>
public sealed class SendJobQueue
{
    private readonly System.Threading.Channels.Channel<Guid> _channel =
        System.Threading.Channels.Channel.CreateUnbounded<Guid>(new System.Threading.Channels.UnboundedChannelOptions { SingleReader = true });
    public void Enqueue(Guid jobId) => _channel.Writer.TryWrite(jobId);
    public System.Threading.Channels.ChannelReader<Guid> Reader => _channel.Reader;
}

/// <summary>
/// Starts a send and reports on it (#1051). Staff only, session only (the sender is a person who is
/// here), and one send at a time for each plan.
///
/// <para><b>THE SEND LOCK IS THE DATABASE.</b> The job table has one unique index: one job for each plan
/// that is not Done. This class checks first so the second person gets a message that names who is
/// sending, but it does not RELY on that check: two requests at the same moment both pass it, and the
/// index lets only one insert. The loser gets the same message.</para>
///
/// <para><b>NOTHING SENDS UNTIL THE DEPLOYMENT SAYS SO.</b> <c>Send:Enabled</c> is off by default. A send
/// writes to a LIVE Tracking, so it is switched on on purpose, per environment, not by deploying this.</para>
/// </summary>
public sealed class SendJobService(
    AppDbContext db, IPlanAccess access, ICurrentUser me, SendCheckService check, SenderTokenService tokens, SendJobQueue queue,
    IActivityLog activity, TimeProvider clock, IConfiguration config, PlayerEmailService playerEmails)
{
    public async Task<SendJobView> StartAsync(Guid planId, StartSendRequest req, CancellationToken ct, bool viaAssistant = false)
    {
        // An assistant (#1058) has no session. It may start a send only with the sender's own Tracking
        // token already made in a session, and only after the MCP tool's confirm step.
        if (me.IsApiToken && !viaAssistant) throw new InteractiveSessionRequiredException();
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        if (!config.GetValue("Send:Enabled", false))
            throw new ApiProblemException(503, "sendNotOpen", "Sending to BLUFOR Tracking is not open yet.");
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        (bool later, bool follows, DateTimeOffset? at) = ParseWhen(req.When, plan);

        /* A SIDE IS SENT ONCE (#1268). The lock below counts only a job that is not Done, so after a send
         * finished it let a second one start: a second game, a second walk-up code. A withdrawn side is worse:
         * its old game is Ended and not in the owned list, so a new send adopted that dead game and wrote into
         * it. Changes after the first send go through the update route (SendUpdateService), not through here. */
        if (plan.Status == PlanStatus.Ended)
            throw new ApiProblemException(409, "planEnded", "This side was withdrawn from BLUFOR Tracking. It cannot be sent again.");
        if (plan.Status == PlanStatus.InTracking
            || await db.SendJobs.AsNoTracking().AnyAsync(j => j.FactionPlanId == planId && j.State == SendJobState.Done && j.Kind == SendJobKinds.Send, ct))
            throw new ApiProblemException(409, "alreadySent", "This side is already in BLUFOR Tracking. Send changes instead of sending again.");

        // The lock, said in words. (The unique index below is what holds it.)
        SendJob? live = await LiveAsync(planId, ct);
        if (live is not null) throw await LockedAsync(live, ct);

        SendCheck verdict = await check.CheckAsync(planId, ct);
        if (!verdict.CanSend)
            throw new ApiProblemException(409, "notReady", "Fix the required rows on the check first. Nothing was sent.");

        Guid? target = null;
        string into = (req.Into ?? "new").Trim();
        TrackingToken? senderToken = viaAssistant ? await SenderTokenForAssistantAsync(planId, ct) : null;
        IReadOnlyList<OwnedGame> owned = await check.OwnedGamesAsync(planId, ct, senderToken);   // also the snapshot that makes a retry safe
        if (!string.Equals(into, "new", StringComparison.OrdinalIgnoreCase))
        {
            if (!Guid.TryParse(into, out Guid id) || owned.All(g => g.Id != id))
                throw new ApiProblemException(400, "notYourGame", "That Tracking game is not one you own, or it has ended.");
            target = id;
        }

        // The sender's own Tracking access, made in this session if there is none (#1049).
        if (!viaAssistant) await tokens.EnsureAsync(planId, ct);

        var job = new SendJob
        {
            FactionPlanId = planId,
            SenderAccountId = me.AccountId,
            TargetGameId = target,
            KnownGamesJson = JsonSerializer.Serialize(owned.Select(g => g.Id)),
            State = later ? SendJobState.Scheduled : SendJobState.Queued,
            FollowsDate = later && follows,
            ScheduledFor = later && !follows ? at : null,
            DueAt = later ? at : null,
            RemindPlayers = later && req.RemindPlayers == true,
            CreatedAt = clock.GetUtcNow(),
        };
        int order = 0;
        foreach ((string key, _) in SendJobExecutor.Parts)
            job.Steps.Add(new SendStep { Key = key, Order = ++order, State = SendStepState.Pending });
        db.SendJobs.Add(job);
        activity.Record(planId, later ? "send.scheduled" : "send.started",
            (target is null ? "into a new game" : "into a game the sender owns") + (viaAssistant ? " (via AI assistant)" : ""));
        if (later) job.Log.Add(new SendLogEntry { At = clock.GetUtcNow(), Text = $"scheduled for {SendSchedule.Label(at!.Value, plan.TimeZone!)}" });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            throw await LockedAsync((await LiveAsync(planId, ct))!, ct);
        }
        if (!later) queue.Enqueue(job.Id);
        return await ViewAsync(job.Id, ct);
    }

    /// <summary>
    /// What "when" means for this plan, in words, for an assistant's preview (#1058): "now", or the instant it
    /// goes, on the plan's clock. It uses the SAME rules as <see cref="StartAsync"/>, so a preview never
    /// promises a time the start would refuse. Reads only.
    /// </summary>
    public async Task<string> WhenLabelAsync(Guid planId, string? when, CancellationToken ct)
    {
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        (bool later, _, DateTimeOffset? at) = ParseWhen(when, plan);
        return later ? SendSchedule.Label(at!.Value, plan.TimeZone!) : "now";
    }

    /// <summary>
    /// Reads "when". Sending later needs the plan's start and zone, because the evening before is worked out from
    /// them, and a time in the past or after the start would never help a player.
    /// </summary>
    private (bool Later, bool Follows, DateTimeOffset? At) ParseWhen(string? when, FactionPlan plan)
    {
        string w = (when ?? "now").Trim();
        if (w.Length == 0 || string.Equals(w, "now", StringComparison.OrdinalIgnoreCase)) return (false, false, null);

        DateTimeOffset now = clock.GetUtcNow();
        if (SendSchedule.Start(plan) is not { } start)
            throw new ApiProblemException(400, "noStart", "Set the game start and time zone first. Then you can send later.");
        if (string.Equals(w, "evening", StringComparison.OrdinalIgnoreCase))
        {
            DateTimeOffset evening = SendSchedule.EveningBefore(plan)!.Value;
            if (evening <= now)
                throw new ApiProblemException(409, "eveningPassed", "The evening before has passed. Send now, or pick a later time.");
            return (true, true, evening);
        }
        if (!TryPick(w, plan.TimeZone!, out DateTimeOffset picked))
            throw new ApiProblemException(400, "badWhen", "Send now, send the evening before, or give a date and time.");
        picked = picked.ToUniversalTime();   // the database holds only offset 0
        if (picked <= now) throw new ApiProblemException(400, "whenPast", "That time has passed. Pick a time in the future.");
        if (picked > start) throw new ApiProblemException(400, "whenAfterStart", "That time is after the game starts. Pick an earlier time.");
        return (true, false, picked);
    }

    /// <summary>
    /// A picked time. With an offset ("2026-12-11T15:00:00-06:00") it is that instant. Without one
    /// ("2026-12-11T15:00", what a date picker gives) it is on the PLAN's clock, not the server's or the browser's.
    /// </summary>
    private static bool TryPick(string w, string zone, out DateTimeOffset picked)
    {
        picked = default;
        if (!w.Contains(':')) return false;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (System.Text.RegularExpressions.Regex.IsMatch(w, @"(Z|[+-]\d\d:?\d\d)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return DateTimeOffset.TryParse(w, inv, System.Globalization.DateTimeStyles.None, out picked);
        if (!DateTime.TryParse(w, inv, System.Globalization.DateTimeStyles.None, out DateTime local)) return false;
        picked = SendSchedule.At(DateOnly.FromDateTime(local), TimeOnly.FromDateTime(local), zone);
        return true;
    }

    /// <summary>The scheduled send of this plan, or the refusal in words. Staff only, session only.</summary>
    private async Task<SendJob> ScheduledAsync(Guid planId, CancellationToken ct)
    {
        if (me.IsApiToken) throw new InteractiveSessionRequiredException();
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        return await db.SendJobs.Include(j => j.Steps).Include(j => j.Log)
            .FirstOrDefaultAsync(j => j.FactionPlanId == planId && j.State == SendJobState.Scheduled, ct)
            ?? throw new ApiProblemException(409, "nothingScheduled", "No send is scheduled for this side.");
    }

    /// <summary>G02b "Change time". Any co-leader may: it moves a time and sends nothing.</summary>
    public async Task<SendJobView> ChangeTimeAsync(Guid planId, ChangeSendTimeRequest req, CancellationToken ct)
    {
        SendJob job = await ScheduledAsync(planId, ct);
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        (bool later, bool follows, DateTimeOffset? at) = ParseWhen(string.IsNullOrWhiteSpace(req.When) ? "evening" : req.When, plan);
        if (!later) throw new ApiProblemException(400, "badWhen", "Give the new time. To send now, use Send now.");
        job.FollowsDate = follows;
        job.ScheduledFor = follows ? null : at;
        job.DueAt = at;
        db.SendLog.Add(new SendLogEntry { SendJobId = job.Id, At = clock.GetUtcNow(), Text = $"time changed to {SendSchedule.Label(at!.Value, plan.TimeZone!)}" });
        activity.Record(planId, "send.rescheduled");
        await db.SaveChangesAsync(ct);
        return await ViewAsync(job.Id, ct);
    }

    /// <summary>
    /// G02b "Cancel sending". Any co-leader may cancel a scheduled send. The side can be scheduled or sent again after.
    /// The faction leader may also cancel a STOPPED send whose sender is no longer on the staff (#1268): only the
    /// sender can retry, so without this the side stays locked for good. The game that send made, if any, stays in
    /// Tracking under the old sender's name, and the log of the cancel says so.
    /// </summary>
    public async Task CancelScheduledAsync(Guid planId, CancellationToken ct)
    {
        if (me.IsApiToken) throw new InteractiveSessionRequiredException();
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        SendJob? stranded = await StrandedAsync(planId, ct);
        if (stranded is not null)
        {
            await access.RequireAsync(planId, PlanRole.Owner, ct);
            db.SendJobs.Remove(stranded);
            activity.Record(planId, "send.cancelled", stranded.TrackingEventId is null ? "stopped send, its sender had left" : "stopped send, its sender had left; its game stays in Tracking");
            await db.SaveChangesAsync(ct);
            return;
        }
        SendJob job = await ScheduledAsync(planId, ct);
        db.SendJobs.Remove(job);   // its parts and log go with it (cascade): nothing was sent, so there is nothing to keep
        activity.Record(planId, "send.cancelled");
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Drops a STOPPED UPDATE (#1290, M9). Only the sender can retry an update, and only a stranded send could be cancelled,
    /// so a stopped update whose sender stays on staff had one exit: a retry that may fail the same way, and the send lock
    /// held meanwhile. The sender or the faction leader may drop it. Nothing is lost: the baseline moves only when an update
    /// is Done, so every change still shows in the list, and the next update reads Tracking again before it writes.
    /// A first send is not dropped here: it made the game, and cancelling it has its own rules (<see cref="CancelScheduledAsync"/>).
    /// </summary>
    public async Task DropStoppedUpdateAsync(Guid planId, CancellationToken ct)
    {
        if (me.IsApiToken) throw new InteractiveSessionRequiredException();
        PlanRole role = await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        SendJob job = await db.SendJobs.FirstOrDefaultAsync(j => j.FactionPlanId == planId && j.State == SendJobState.Stopped && j.Kind == SendJobKinds.Update, ct)
            ?? throw new ApiProblemException(409, "nothingToDrop", "No stopped update is waiting on this side.");
        if (job.SenderAccountId != me.AccountId && role < PlanRole.Owner)
        {
            string name = await SenderNameAsync(planId, job.SenderAccountId, ct);
            throw new ApiProblemException(403, "notYourSend", $"Only {name} or the faction leader can drop this update.");
        }
        db.SendJobs.Remove(job);   // its parts and log go with it (cascade)
        activity.Record(planId, "send.updateDropped");
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A stopped send whose sender is no longer on this side's staff, or null.</summary>
    private async Task<SendJob?> StrandedAsync(Guid planId, CancellationToken ct)
    {
        SendJob? job = await db.SendJobs.FirstOrDefaultAsync(j => j.FactionPlanId == planId && j.State == SendJobState.Stopped, ct);
        if (job is null) return null;
        bool stillStaff = await db.FactionStaff.AsNoTracking().AnyAsync(s => s.FactionPlanId == planId && s.AccountId == job.SenderAccountId, ct);
        return stillStaff ? null : job;
    }

    /// <summary>
    /// G02b "Send now". Only the sender: the send runs as them. It is refused while the send is on hold,
    /// because the hold is the check failing, and a send that would stop on the first part helps nobody.
    /// </summary>
    public async Task<SendJobView> SendScheduledNowAsync(Guid planId, CancellationToken ct)
    {
        SendJob job = await ScheduledAsync(planId, ct);
        if (!config.GetValue("Send:Enabled", false))
            throw new ApiProblemException(503, "sendNotOpen", "Sending to BLUFOR Tracking is not open yet.");
        if (job.SenderAccountId != me.AccountId)
        {
            string name = await SenderNameAsync(planId, job.SenderAccountId, ct);
            throw new ApiProblemException(403, "notYourSend", $"Only {name} can send this now, because it runs as {name}.");
        }
        if (job.HoldReason is not null)
            throw new ApiProblemException(409, "onHold", "The send is on hold. " + job.HoldReason);
        if (!(await check.CheckAsync(planId, ct)).CanSend)
            throw new ApiProblemException(409, "notReady", "Fix the required rows on the check first. Nothing was sent.");
        await tokens.EnsureAsync(planId, ct);
        job.State = SendJobState.Queued;
        db.SendLog.Add(new SendLogEntry { SendJobId = job.Id, At = clock.GetUtcNow(), Text = "sent now" });
        activity.Record(planId, "send.started", "from a scheduled send, now");
        await db.SaveChangesAsync(ct);
        queue.Enqueue(job.Id);
        return await ViewAsync(job.Id, ct);
    }

    /// <summary>
    /// "I will send this": the sender's own Tracking access for a send that changed hands. A scheduled send runs
    /// as one person, with that person's token, and Tracking only lets a signed-in session make one. So after a
    /// takeover the new owner opens Send to Tracking and confirms, and the send is theirs from then on. The
    /// current sender or the faction leader may confirm; no other co-leader can take the send over.
    /// </summary>
    public async Task<SendJobView> ConfirmSenderAsync(Guid planId, CancellationToken ct)
    {
        SendJob job = await ScheduledAsync(planId, ct);
        if (job.SenderAccountId != me.AccountId)
            await access.RequireAsync(planId, PlanRole.Owner, ct);
        await tokens.EnsureAsync(planId, ct);
        if (job.SenderAccountId != me.AccountId)
        {
            job.SenderAccountId = me.AccountId;
            db.SendLog.Add(new SendLogEntry { SendJobId = job.Id, At = clock.GetUtcNow(), Text = "the send now runs as its new sender" });
        }
        if (job.HoldRow == "sender") { job.HoldRow = null; job.HoldReason = null; job.HoldAt = null; }
        activity.Record(planId, "send.senderConfirmed");
        await db.SaveChangesAsync(ct);
        return await ViewAsync(job.Id, ct);
    }

    /// <summary>
    /// A takeover or a hand-over moves a scheduled send to the new owner (Q21). The new owner has no Tracking
    /// token yet, and only they can make one, so the send goes ON HOLD for a sender's confirmation. It changes
    /// tracked rows and does not save, like <see cref="SenderTokenService.QueueRevokeAsync(AppDbContext,Guid,Guid?,string,DateTimeOffset,CancellationToken)"/>,
    /// so it is part of the same save as the change that caused it.
    /// </summary>
    public static async Task RebindScheduledAsync(AppDbContext db, Guid planId, Guid fromAccountId, Guid toAccountId, DateTimeOffset now, CancellationToken ct)
    {
        SendJob? job = await db.SendJobs.FirstOrDefaultAsync(j => j.FactionPlanId == planId && j.State == SendJobState.Scheduled && j.SenderAccountId == fromAccountId, ct);
        if (job is null) return;
        job.SenderAccountId = toAccountId;
        job.HoldRow = "sender";
        job.HoldReason = "The leader changed. The new leader opens Send to Tracking and confirms, so the send runs with their Tracking access.";
        job.HoldAt = now;
        db.SendLog.Add(new SendLogEntry { SendJobId = job.Id, At = now, Text = "the send moved to the new leader" });
    }

    /// <summary>
    /// Continues a send that stopped (#1052). ONLY THE SENDER may: the job runs as them, with their token,
    /// and Tracking made that token's owner the game's owner. A co-leader is told whose it is.
    ///
    /// <para>It is the SAME job, so the parts that arrived stay done and the failed part runs again from
    /// its read-back: nothing is made twice. The sender's access is made sure of first (in this session),
    /// because "Tracking no longer accepts the sender's access" is one of the ways a send stops, and a
    /// retry with the same dead token would stop the same way.</para>
    /// </summary>
    public async Task<SendJobView> RetryAsync(Guid planId, CancellationToken ct)
    {
        if (me.IsApiToken) throw new InteractiveSessionRequiredException();
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        if (!config.GetValue("Send:Enabled", false))
            throw new ApiProblemException(503, "sendNotOpen", "Sending to BLUFOR Tracking is not open yet.");

        SendJob job = await db.SendJobs.Include(j => j.Steps).Include(j => j.Log)
            .FirstOrDefaultAsync(j => j.FactionPlanId == planId && j.State != SendJobState.Done, ct)
            ?? throw new ApiProblemException(409, "nothingToRetry", "There is no send to retry.");
        if (job.SenderAccountId != me.AccountId)
        {
            string name = await SenderNameAsync(planId, job.SenderAccountId, ct);
            throw new ApiProblemException(403, "notYourSend", $"Only {name} can retry this send, because it runs as {name}."
                + (await StrandedAsync(planId, ct) is not null ? $" {name} no longer leads this side. The faction leader can cancel the send, then send again." : ""));
        }
        if (job.State != SendJobState.Stopped)
            throw new ApiProblemException(409, "notStopped", "The send is running. Wait for it to stop or finish.");

        await tokens.EnsureAsync(planId, ct);
        foreach (SendStep step in job.Steps.Where(s => s.State is SendStepState.Failed or SendStepState.Running))
        {
            step.State = SendStepState.Pending;
            step.Error = null;
        }
        job.State = SendJobState.Queued;
        job.Error = null;
        db.SendLog.Add(new SendLogEntry { SendJobId = job.Id, At = clock.GetUtcNow(), Text = "retry started" });
        activity.Record(planId, "send.retried");
        await db.SaveChangesAsync(ct);
        queue.Enqueue(job.Id);
        return await ViewAsync(job.Id, ct);
    }

    /// <summary>
    /// Emails one player again (#1055). Co-leaders and above, a session only: an assistant mails people
    /// through the confirm step, and a script must not loop over this. The player must be one the send reached.
    /// </summary>
    public async Task<PlayerEmailView> ResendEmailAsync(Guid planId, Guid playerId, CancellationToken ct)
    {
        if (me.IsApiToken) throw new InteractiveSessionRequiredException();
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        PlayerEmailView view = await playerEmails.ResendAsync(planId, playerId, ct);
        activity.Record(planId, "send.email.resent", "one player");
        await db.SaveChangesAsync(ct);
        return view;
    }

    /// <summary>The live send, else the last one, else none.</summary>
    public async Task<SendJobView?> StatusAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        Guid? id = await db.SendJobs.AsNoTracking().Where(j => j.FactionPlanId == planId)
            .OrderBy(j => j.State == SendJobState.Done ? 1 : 0).ThenByDescending(j => j.CreatedAt).Select(j => (Guid?)j.Id).FirstOrDefaultAsync(ct);
        return id is null ? null : await ViewAsync(id.Value, ct);
    }

    /// <summary>
    /// The sender's stored Tracking token, for an assistant. It is made only in a session (Tracking refuses
    /// token making to a token), so when there is none the answer says where to make it. Never returned.
    /// </summary>
    public async Task<TrackingToken> SenderTokenForAssistantAsync(Guid planId, CancellationToken ct) =>
        await tokens.OpenAsync(planId, me.AccountId, ct)
        ?? throw new ApiProblemException(409, "senderAccessNeeded",
            "Tracking access for sending is made in the web app, not by an assistant. Ask the person to open Send to Tracking " +
            "for this side in the web app and allow it once, then call this again.");

    internal Task<SendJob?> LiveAsync(Guid planId, CancellationToken ct) =>
        db.SendJobs.AsNoTracking().FirstOrDefaultAsync(j => j.FactionPlanId == planId && j.State != SendJobState.Done, ct);

    internal async Task<ApiProblemException> LockedAsync(SendJob live, CancellationToken ct)
    {
        string name = await SenderNameAsync(live.FactionPlanId, live.SenderAccountId, ct);
        bool mine = live.SenderAccountId == me.AccountId;
        bool gone = live.State == SendJobState.Stopped
            && !await db.FactionStaff.AsNoTracking().AnyAsync(s => s.FactionPlanId == live.FactionPlanId && s.AccountId == live.SenderAccountId, ct);
        string message = gone
            ? $"{name}'s send stopped, and {name} no longer leads this side. The faction leader can cancel it, then send again."
            : live.State == SendJobState.Stopped
            ? (mine ? "Your send stopped on a part that did not arrive. Retry the failed part." : $"{name}'s send stopped on a part that did not arrive. {name} can retry it.")
            : (mine ? "Your send is already running." : $"{name} is sending this side right now. Wait until it is done.");
        return new ApiProblemException(409, "sendInProgress", message);
    }

    internal async Task<SendJobView> ViewAsync(Guid jobId, CancellationToken ct)
    {
        SendJob job = await db.SendJobs.AsNoTracking().Include(j => j.Steps).Include(j => j.Log).FirstAsync(j => j.Id == jobId, ct);
        SendScheduleView? schedule = null;
        if (job.State == SendJobState.Scheduled || job.DueAt is not null)
        {
            FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == job.FactionPlanId, ct);
            DateTimeOffset? due = SendSchedule.Due(job, plan);   // worked out now, so a moved date shows at once
            schedule = new SendScheduleView(due, due is { } d && plan.TimeZone is { Length: > 0 } z ? SendSchedule.Label(d, z) : null, job.FollowsDate, plan.TimeZone,
                job.HoldReason, job.HoldRow, job.HoldAt, job.RemindPlayers, await SenderNameAsync(job.FactionPlanId, job.SenderAccountId, ct));
        }
        bool stoppedUpdate = job.State == SendJobState.Stopped && job.Kind == SendJobKinds.Update;
        bool canDrop = stoppedUpdate && (job.SenderAccountId == me.AccountId || await access.RoleAsync(job.FactionPlanId, ct) >= PlanRole.Owner);
        return new SendJobView(
            job.Id, job.State.ToString().ToLowerInvariant(), job.SenderAccountId == me.AccountId,
            job.State == SendJobState.Stopped && job.SenderAccountId == me.AccountId,
            await SenderNameAsync(job.FactionPlanId, job.SenderAccountId, ct), job.Error,
            job.Steps.OrderBy(s => s.Order).Select(s => new SendStepView(s.Key, SendJobExecutor.Title(s.Key), s.State.ToString().ToLowerInvariant(), s.Detail, s.Error)).ToList(),
            job.Log.OrderBy(l => l.Id).Select(l => new SendLogView(l.At, l.Text)).ToList(), job.CreatedAt, job.FinishedAt, schedule,
            await db.SendEmails.AsNoTracking().CountAsync(x => x.FactionPlanId == job.FactionPlanId && x.SentAt != null, ct), job.Kind, canDrop);
    }

    public async Task<string> SenderNameAsync(Guid planId, Guid accountId, CancellationToken ct)
    {
        Account? a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == accountId, ct);
        string? email = a?.Email.ToLowerInvariant();
        // Their callsign, found by account or by the address they are on the roster under: a leader is often on their own roster unclaimed.
        string? callsign = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.Callsign != null && (p.AccountId == accountId || (email != null && p.Email == email)))
            .Select(p => p.Callsign).FirstOrDefaultAsync(ct);
        return callsign ?? a?.DisplayName?.Split(' ')[0] ?? a?.Email.Split('@')[0] ?? "Another leader";
    }
}

/// <summary>
/// Runs send jobs one at a time, off the request thread (#1051), and picks up every job that was queued
/// or running when the server stopped, so a restart does not strand a send. A STOPPED job waits for its
/// sender to retry it; it is not picked up here.
/// </summary>
public sealed class SendJobRunner(IServiceProvider services, SendJobQueue queue, ILogger<SendJobRunner> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using IServiceScope scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (Guid id in await db.SendJobs.Where(j => j.State == SendJobState.Queued || j.State == SendJobState.Running)
                         .OrderBy(j => j.CreatedAt).Select(j => j.Id).ToListAsync(stoppingToken))
                queue.Enqueue(id);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            log.LogWarning(ex, "Send runner: could not pick up unfinished sends at start-up");
        }

        await foreach (Guid jobId in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                using IServiceScope scope = services.CreateScope();
                await scope.ServiceProvider.GetRequiredService<SendJobExecutor>().RunAsync(jobId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                log.LogError(ex, "Send runner failed on job {JobId}", jobId);
            }
        }
    }
}
