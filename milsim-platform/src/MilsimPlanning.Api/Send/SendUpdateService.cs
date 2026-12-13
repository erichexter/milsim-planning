using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Plans;
using Npgsql;

namespace MilsimPlanning.Api.Send;

/// <summary>What the update dialog needs from Tracking: whether Tracking could be read, and the moves held for a choice.</summary>
public sealed record UpdateReview(bool Available, string? Reason, IReadOnlyList<RosterConflict> Conflicts);

/// <summary>The body of "Send changes": the ticked keys and, for each conflict, "tracking" or "planning".</summary>
public sealed record StartUpdateRequest(List<string>? Keys, Dictionary<string, string>? Choices);

/// <summary>
/// Reads Tracking's roster for G06's conflict row, and starts an update that sends the ticked roster changes (#1065).
///
/// <para><b>AN UPDATE IS A SEND JOB.</b> It takes the same one-live-job lock as the first send, so two leaders cannot
/// send to one game at once, and it has the same log, parts and retry. It runs as the sender's own Tracking token.
/// It writes into the game the last send made, whoever owns that game now.</para>
///
/// <para><b>THE CONFLICT IS CHECKED TWICE.</b> The review here shows the leader the conflicts so they can choose.
/// The job reads Tracking again when it runs, because a marshal may have moved someone in between, and holds
/// back any move without a choice. So a screen that was open for an hour cannot undo a field move.</para>
/// </summary>
public sealed class SendUpdateService(
    AppDbContext db, IPlanAccess access, ICurrentUser me, ITrackingApi tracking, SenderTokenService tokens, SendJobService sends,
    SendChangesService changeList, SendJobQueue queue, IActivityLog activity, TimeProvider clock, IConfiguration config)
{
    /// <summary>
    /// A withdrawn side's game has ended, so an update would write into a dead game (review M1d M1, #1289). The first
    /// send has the same refusal (<c>SendJobService</c>, #1268). Same word, so the web and the assistant read one answer.
    /// </summary>
    public static void RequireNotEnded(FactionPlan plan)
    {
        if (plan.Status == PlanStatus.Ended)
            throw new ApiProblemException(409, "planEnded", "This side was withdrawn from BLUFOR Tracking. Its game has ended, so changes cannot be sent.");
    }

    private async Task<(SendJob Last, SentState Then, FactionPlan Plan)> BaselineAsync(Guid planId, CancellationToken ct)
    {
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        RequireNotEnded(plan);
        SendJob? last = await db.SendJobs.AsNoTracking()
            .Where(j => j.FactionPlanId == planId && j.State == SendJobState.Done && j.SentSnapshotJson != null && j.TrackingEventId != null)
            .OrderByDescending(j => j.FinishedAt).FirstOrDefaultAsync(ct);
        SentState? then = SentState.FromJson(last?.SentSnapshotJson);
        if (last is null || then is null)
            throw new ApiProblemException(409, "notSentYet", $"{plan.ShortName ?? plan.SideName} has not been sent yet. Send the side first.");
        return (last, then, plan);
    }

    /// <summary>The conflicts, for the dialog. It reads Tracking with the caller's own access, and says so when it cannot.</summary>
    public async Task<UpdateReview> ReviewAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        RequireNotEnded(plan);
        SendJob? last = await db.SendJobs.AsNoTracking()
            .Where(j => j.FactionPlanId == planId && j.State == SendJobState.Done && j.SentSnapshotJson != null && j.TrackingEventId != null)
            .OrderByDescending(j => j.FinishedAt).FirstOrDefaultAsync(ct);
        SentState? then = SentState.FromJson(last?.SentSnapshotJson);
        if (last is null || then is null) return new UpdateReview(false, null, []);

        TrackingToken? token = await tokens.OpenAsync(planId, me.AccountId, ct);
        if (token is null)
            return new UpdateReview(false, "Allow Tracking access once in Send to Tracking. Then we can read the roster in Tracking and show field moves.", []);
        try
        {
            IReadOnlyList<TrackingMember> roster = await TrackingUnitLabels.ReadRosterAsync(tracking, token.Value, last.TrackingEventId!.Value, ct);
            SentState now = await SentState.BuildAsync(db, plan, then.SenderEmail, ct);
            return new UpdateReview(true, null, SendUpdatePlan.FindConflicts(then, now, roster, last.SenderWireId is { } w ? (uint)w : null));
        }
        // A 403 is an answer: Tracking knows the reader and says they are not a leader in the game (#1383). Saying "did not
        // answer" sent the reader to wait for Tracking, when the fix is a "co-leader added" change from the sender.
        catch (TrackingApiException refused) when (refused.Status == 403 && !ct.IsCancellationRequested)
        {
            return new UpdateReview(false, $"You are not a Faction leader in {plan.ShortName ?? plan.SideName}'s game in Tracking yet, so field moves cannot be checked. Ask the leader who sent it to send the \"co-leader added\" change first.", []);
        }
        // A refusal (TrackingApiException) and a 5xx, a timeout or a dropped line (TrackingUnavailableException) both mean
        // Tracking could not be read. Catching only the first left the dialog with every move ticked and no note (#1290, M10).
        catch (Exception ex) when (ex is TrackingApiException or TrackingUnavailableException && !ct.IsCancellationRequested)
        {
            return new UpdateReview(false, "Tracking did not answer, so field moves cannot be checked now. The send checks again before it writes.", []);
        }
    }

    public async Task<SendJobView> StartAsync(Guid planId, StartUpdateRequest req, CancellationToken ct, bool viaAssistant = false)
    {
        // An assistant (#1067) has no session. It may start an update only through the MCP tool's confirm step,
        // and only with the sender's own Tracking token already made in the web app.
        if (me.IsApiToken && !viaAssistant) throw new InteractiveSessionRequiredException();
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        if (!config.GetValue("Send:Enabled", false))
            throw new ApiProblemException(503, "sendNotOpen", "Sending to BLUFOR Tracking is not open yet.");

        // Before the lock check: a stopped job holds the lock for an ended plan too, and "locked" would hide the real reason.
        RequireNotEnded(await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct));
        SendJob? live = await sends.LiveAsync(planId, ct);
        if (live is not null) throw await sends.LockedAsync(live, ct);

        (SendJob last, SentState then, FactionPlan plan) = await BaselineAsync(planId, ct);
        List<string> keys = [.. (req.Keys ?? []).Distinct()];
        if (keys.Count == 0) throw new ApiProblemException(400, "noChanges", "Tick at least one change to send.");

        // Only changes the list shows now can be sent: a key the list does not have is stale or made up.
        SentState now = await SentState.BuildAsync(db, plan, then.SenderEmail, ct);
        // The same gated list the leader saw: a rename or a briefing change Tracking cannot take is not sendable, so it cannot be asked for.
        Dictionary<string, SendChange> current = (await changeList.ListAsync(then, now, plan.ShortName ?? plan.SideName, ct)).ToDictionary(c => c.Key);
        if (keys.Any(k => !current.TryGetValue(k, out SendChange? c) || !c.Sendable))
            throw new ApiProblemException(409, "listChanged", "The list of changes has moved on. Close it and open it again.");

        Dictionary<string, string> choices = req.Choices ?? [];
        if (choices.Any(c => c.Value is not ("tracking" or "planning") || !keys.Contains(c.Key) || !c.Key.StartsWith("move:", StringComparison.Ordinal)))
            throw new ApiProblemException(400, "badChoice", "Choose Keep Tracking or Use Planning for a move you ticked.");

        // The sender's own access: made in this session if there is none (#1049). An assistant cannot make it, so it must exist.
        if (viaAssistant) await sends.SenderTokenForAssistantAsync(planId, ct);
        else await tokens.EnsureAsync(planId, ct);
        await RequireInGameAsync(planId, last.TrackingEventId!.Value, plan.ShortName ?? plan.SideName, ct);
        var job = new SendJob
        {
            FactionPlanId = planId,
            SenderAccountId = me.AccountId,
            Kind = SendJobKinds.Update,
            // Into the game the last send made. The owner is who made it, not necessarily who sends this.
            TrackingEventId = last.TrackingEventId,
            SenderWireId = last.SenderWireId,
            State = SendJobState.Queued,
            UpdateJson = JsonSerializer.Serialize(new UpdateRequest(keys, choices)),
            CreatedAt = clock.GetUtcNow(),
        };
        // One part for each kind of change that was ticked, in the order a game needs them (people, names, map, points, briefing, start).
        HashSet<string> parts = [.. keys.Select(k => SendUpdatePlan.PartOf(current[k]))];
        int order = 0;
        foreach (string part in SendUpdatePlan.PartOrder.Where(parts.Contains))
            job.Steps.Add(new SendStep { Key = part, Order = ++order, State = SendStepState.Pending });
        db.SendJobs.Add(job);
        activity.Record(planId, "send.updateStarted", $"{keys.Count} change(s)" + (viaAssistant ? " (via AI assistant)" : ""));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            throw await sends.LockedAsync((await sends.LiveAsync(planId, ct))!, ct);
        }
        queue.Enqueue(job.Id);
        return await sends.ViewAsync(job.Id, ct);
    }

    /// <summary>
    /// A co-leader added after the send has no member row in Tracking, and the game's roster read hides addresses from them, so
    /// Tracking would answer 403 to every write (#1292, M7). Say so here, in plain words, before a job is made. If Tracking cannot
    /// be asked, the check is skipped: the job reads Tracking again and has its own words for a 403.
    /// </summary>
    private async Task RequireInGameAsync(Guid planId, Guid gameId, string side, CancellationToken ct)
    {
        TrackingToken? token = await tokens.OpenAsync(planId, me.AccountId, ct);
        if (token is null) return;
        IReadOnlyList<TrackingMine> mine;
        try { mine = await tracking.GetMineAsync(token.Value, false, ct); }
        catch (Exception ex) when (ex is TrackingApiException or Auth.TrackingUnavailableException) { return; }
        TrackingMine? game = mine.FirstOrDefault(m => m.Id == gameId);
        bool leads = game is { Revoked: false } && (game.OwnerIsMe || string.Equals(game.Role, "FactionLeader", StringComparison.OrdinalIgnoreCase)
                                                     || string.Equals(game.Role, "Marshal", StringComparison.OrdinalIgnoreCase));
        if (!leads)
            throw new ApiProblemException(409, "notInGame", $"You are not a Faction leader in {side}'s game in Tracking yet. Ask the leader who sent it to send the \"co-leader added\" change first.");
    }
}
