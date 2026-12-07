using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Plans;
using Npgsql;

namespace MilsimPlanning.Api.Send;

/// <summary>Start a send. <c>Into</c> is "new" (or left out) for a new game, or the id of a Tracking game the sender owns.</summary>
public sealed record StartSendRequest(string? Into, string? When);

public sealed record SendStepView(string Key, string Title, string State, string? Detail, string? Error);
public sealed record SendLogView(DateTimeOffset At, string Text);

/// <summary>A send as G04 shows it: its parts in order, its log, and whose it is.</summary>
public sealed record SendJobView(
    Guid Id, string State, bool Mine, bool CanRetry, string SenderName, string? Error,
    IReadOnlyList<SendStepView> Steps, IReadOnlyList<SendLogView> Log, DateTimeOffset CreatedAt, DateTimeOffset? FinishedAt);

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
        if (!string.IsNullOrWhiteSpace(req.When) && !string.Equals(req.When, "now", StringComparison.OrdinalIgnoreCase))
            throw new ApiProblemException(400, "whenNotSupported", "Only sending now is open. Sending later comes in a later update.");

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
            State = SendJobState.Queued,
            CreatedAt = clock.GetUtcNow(),
        };
        int order = 0;
        foreach ((string key, _) in SendJobExecutor.Parts)
            job.Steps.Add(new SendStep { Key = key, Order = ++order, State = SendStepState.Pending });
        db.SendJobs.Add(job);
        activity.Record(planId, "send.started",
            (target is null ? "into a new game" : "into a game the sender owns") + (viaAssistant ? " (via AI assistant)" : ""));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            throw await LockedAsync((await LiveAsync(planId, ct))!, ct);
        }
        queue.Enqueue(job.Id);
        return await ViewAsync(job.Id, ct);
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
            throw new ApiProblemException(403, "notYourSend", $"Only {name} can retry this send, because it runs as {name}.");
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

    private Task<SendJob?> LiveAsync(Guid planId, CancellationToken ct) =>
        db.SendJobs.AsNoTracking().FirstOrDefaultAsync(j => j.FactionPlanId == planId && j.State != SendJobState.Done, ct);

    private async Task<ApiProblemException> LockedAsync(SendJob live, CancellationToken ct)
    {
        string name = await SenderNameAsync(live.FactionPlanId, live.SenderAccountId, ct);
        bool mine = live.SenderAccountId == me.AccountId;
        string message = live.State == SendJobState.Stopped
            ? (mine ? "Your send stopped on a part that did not arrive. Retry the failed part." : $"{name}'s send stopped on a part that did not arrive. {name} can retry it.")
            : (mine ? "Your send is already running." : $"{name} is sending this side right now. Wait until it is done.");
        return new ApiProblemException(409, "sendInProgress", message);
    }

    private async Task<SendJobView> ViewAsync(Guid jobId, CancellationToken ct)
    {
        SendJob job = await db.SendJobs.AsNoTracking().Include(j => j.Steps).Include(j => j.Log).FirstAsync(j => j.Id == jobId, ct);
        return new SendJobView(
            job.Id, job.State.ToString().ToLowerInvariant(), job.SenderAccountId == me.AccountId,
            job.State == SendJobState.Stopped && job.SenderAccountId == me.AccountId,
            await SenderNameAsync(job.FactionPlanId, job.SenderAccountId, ct), job.Error,
            job.Steps.OrderBy(s => s.Order).Select(s => new SendStepView(s.Key, SendJobExecutor.Title(s.Key), s.State.ToString().ToLowerInvariant(), s.Detail, s.Error)).ToList(),
            job.Log.OrderBy(l => l.Id).Select(l => new SendLogView(l.At, l.Text)).ToList(), job.CreatedAt, job.FinishedAt);
    }

    private async Task<string> SenderNameAsync(Guid planId, Guid accountId, CancellationToken ct)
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
