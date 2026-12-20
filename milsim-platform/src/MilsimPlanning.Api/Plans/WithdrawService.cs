using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Announcements;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Files;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Plans;

/// <summary>What the Danger zone (S04) shows before anyone confirms: the facts, and what each button would do.</summary>
public sealed record WithdrawView(
    string Side, string EventName, string State, int Players, int Emails, bool CanWithdraw, bool IsOwner,
    bool CanDelete, string? DeleteBlockedReason, string Subject, string Message, DateTimeOffset? DeletesAt = null, bool KeepOffered = false);

/// <summary>The new date after Keep (#1128). Null for a plan with no dates, which the retention rule never deletes.</summary>
public sealed record KeepResult(DateTimeOffset? DeletesAt);

/// <summary><c>ConfirmName</c> is the side's name, typed by the person. <c>Message</c> replaces the default email text.</summary>
public sealed record WithdrawRequest(string? ConfirmName, string? Message, bool? EmailPlayers);

public sealed record WithdrawResult(bool GameEnded, bool OrderPosted, bool LinkClosed, int Emailed, string? EmailProblem, int TokensQueued);

/// <summary>
/// Withdraw a side (#1068, board S04): end its game in Tracking, and delete a plan that has nothing in it.
///
/// <para><b>ENDING A GAME CANNOT BE UNDONE.</b> Tracking has no "reopen". So three things hold: the person
/// types the side's name (the web) or brings a confirm token for the preview they read (an assistant); the
/// calls to Tracking come BEFORE any change here, so a Tracking refusal leaves the plan exactly as it was;
/// and a second try after a partial failure finishes the job (a game already ended is not ended again).</para>
///
/// <para><b>WHO.</b> The owner and every co-leader may withdraw (BUILD-PLAN 3.2: any FactionLeader can end the
/// game in Tracking). Only the owner may delete. The end runs with the CALLER'S OWN session, so Tracking
/// decides whether that person may end the game; a co-leader whose email is not confirmed is refused there,
/// and we say so in words.</para>
///
/// <para><b>TOKENS.</b> Every sender token of the plan is queued for revocation in the same save as the status
/// change (<see cref="SenderTokenService.QueueRevokeAsync(AppDbContext, Guid, Guid?, string, DateTimeOffset, CancellationToken)"/>),
/// so a game that has ended never leaves a live write token behind. Each is revoked at its owner's next sign-in.</para>
/// </summary>
public sealed class WithdrawService(
    AppDbContext db, IPlanAccess access, ICurrentUser me, ITrackingApi tracking, SenderTokenService tokens,
    AnnouncementService announcements, IActivityLog activity, TimeProvider clock, UploadSlotService slots)
{
    public async Task<WithdrawView> ViewAsync(Guid planId, CancellationToken ct)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        string side = SideOf(plan);
        int players = await db.EventPlayers.CountAsync(p => p.FactionPlanId == planId && (p.Status == RosterStatus.OnTheSide || p.Status == RosterStatus.Offered), ct);
        int emails = (await announcements.ComposeAsync(planId, ct)).Audiences.First(a => a.Key == AnnouncementService.Everyone).EmailCount;
        (bool canDelete, string? why) = await DeleteStateAsync(plan, ct);
        bool hasGame = plan.Status == PlanStatus.InTracking || (plan.Status != PlanStatus.Ended && await GameOfAsync(planId, ct) is not null);
        if (role < PlanRole.Owner) (canDelete, why) = (false, "Only the faction leader can delete the plan.");
        return new WithdrawView(side, plan.EventName, hasGame ? "inTracking" : StateOf(plan), players, emails, hasGame, role == PlanRole.Owner,
            canDelete, why, DefaultSubject(plan), DefaultMessage(plan), PlanRetention.DeletesAt(plan, clock.GetUtcNow()),
            PlanRetention.KeepOffered(plan, clock.GetUtcNow()));
    }

    /// <summary>
    /// Keep (#1128): the owner starts the 12 months again from now, and the warning is cleared so a new one goes before
    /// the new date. Owner only, as for Delete: the owner is the person the warning went to. It deletes nothing, so an
    /// assistant may call it too.
    /// </summary>
    public async Task<KeepResult> KeepAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.Owner, ct);
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == planId, ct);
        DateTimeOffset now = clock.GetUtcNow();
        plan.RetentionKeptAt = now;
        plan.RetentionWarnedAt = null;
        await db.SaveChangesAsync(ct);
        return new KeepResult(PlanRetention.DeletesAt(plan, now));
    }

    public static string SideOf(FactionPlan p) => p.ShortName ?? p.SideName;
    public static string DefaultSubject(FactionPlan p) => $"{SideOf(p)} is withdrawn from {p.EventName}";
    public static string DefaultMessage(FactionPlan p) =>
        $"{SideOf(p)} is withdrawn from {p.EventName}. The game in BLUFOR Tracking has ended. Your leaders will tell you if this changes.";

    /// <summary>
    /// The Tracking game this side made, if any: the latest job that has one. A send that stopped after its first
    /// step still made the game.
    /// </summary>
    private async Task<Guid?> GameOfAsync(Guid planId, CancellationToken ct) =>
        await db.SendJobs.AsNoTracking()
            .Where(j => j.FactionPlanId == planId && j.TrackingEventId != null)
            .OrderByDescending(j => j.FinishedAt ?? j.CreatedAt).Select(j => j.TrackingEventId).FirstOrDefaultAsync(ct);

    private static string StateOf(FactionPlan p) => p.Status switch
    {
        PlanStatus.InTracking => "inTracking",
        PlanStatus.Ended => "ended",
        _ => "notSent",
    };

    public async Task<WithdrawResult> WithdrawAsync(Guid planId, WithdrawRequest req, CancellationToken ct, bool viaAssistant = false)
    {
        // An assistant may withdraw only after the MCP tool's confirm step, and only with the caller's own stored Tracking token.
        if (me.IsApiToken && !viaAssistant) throw new InteractiveSessionRequiredException();
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == planId, ct);
        string side = SideOf(plan);

        if (!viaAssistant && !string.Equals((req.ConfirmName ?? "").Trim(), side, StringComparison.OrdinalIgnoreCase))
            throw new ApiProblemException(400, "confirmName", $"Type the side's name, {side}, to confirm. Nothing was changed.");
        if (plan.Status == PlanStatus.Ended)
            throw new ApiProblemException(409, "alreadyWithdrawn", $"{side} is already withdrawn.");
        /* A GAME MAY EXIST BEFORE THE PLAN IS "InTracking" (review M1d M4, #1289). A first send makes the game in its
         * first step; the plan becomes InTracking only when the whole send is done. A send that stopped later leaves a
         * live game with units and players. So the test is "is there a game", not "what is the plan's status". */
        Guid? known = await GameOfAsync(planId, ct);
        if (plan.Status != PlanStatus.InTracking && known is null)
            throw new ApiProblemException(409, "notInTracking", $"{side} is not in BLUFOR Tracking, so there is no game to end. Delete the plan instead if it is empty.");
        if (await db.SendJobs.AnyAsync(j => j.FactionPlanId == planId && (j.State == SendJobState.Running || j.State == SendJobState.Queued), ct))
            throw new ApiProblemException(409, "sendInProgress", "A send is running. Wait until it is done, then withdraw.");

        Guid gameId = known ?? Guid.Empty;
        if (gameId == Guid.Empty)
            throw new ApiProblemException(409, "noGame", "Planning does not know this side's Tracking game. Nothing was changed.");

        TrackingToken token = viaAssistant
            ? await tokens.OpenAsync(planId, me.AccountId, ct) ?? throw new ApiProblemException(409, "senderAccessNeeded",
                "Tracking access is made in the web app, not by an assistant. Ask the person to open Send to Tracking for this side in the web app and allow it once, then call this again.")
            : tokens.RequireSession();

        // 1. End the game FIRST. If the end fails, nothing was posted, so no order sits in a game that goes on (review M1d M3, #1289).
        try
        {
            TrackingEventDetail game = await tracking.GetEventAsync(token, gameId, ct);
            if (!string.Equals(game.State, "Ended", StringComparison.OrdinalIgnoreCase))
                await tracking.EndEventAsync(token, gameId, ct);
        }
        catch (TrackingApiException ex) when (ex.Status == 404)
        {
            // The game is gone from Tracking. There is nothing left to end, and the side must still be marked withdrawn.
        }
        catch (TrackingApiException ex) when (ex.Status == 401)
        {
            throw new ApiProblemException(401, "trackingSessionExpired", "Your BLUFOR sign-in has run out. Sign in again, then try again. Nothing was changed.");
        }
        catch (TrackingApiException ex) when (ex.Status == 403)
        {
            throw new ApiProblemException(403, "notGameLeader", "BLUFOR Tracking does not let you end this game. Ask the faction leader to withdraw the side. Nothing was changed.");
        }

        // The order comes after the end and is best effort. An ended game may refuse it: the result then says so.
        bool ordered = await PostOrderAsync(token, gameId, plan, ct);

        // 2. The side, in ONE save: ended, link closed, every sender token queued for revoke.
        DateTimeOffset now = clock.GetUtcNow();
        plan.Status = PlanStatus.Ended;
        plan.UpdatedAt = now;
        plan.JoinLinkClosedAt ??= now;
        // A withdrawn side sends no map reminder (review M1d M2, #1289). The scheduler also skips an Ended plan.
        await db.SendJobs.Where(j => j.FactionPlanId == planId && j.RemindPlayers && j.ReminderSentAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.RemindPlayers, false), ct);
        int before = await db.SenderTokens.CountAsync(t => t.FactionPlanId == planId && t.RevokedAt == null && t.RevokeRequestedAt == null, ct);
        await SenderTokenService.QueueRevokeAsync(db, planId, null, SenderTokenService.ReasonGameEnded, now, ct);
        activity.Record(planId, "plan.withdrawn", viaAssistant ? "via AI assistant" : null);
        await db.SaveChangesAsync(ct);

        // 3. The email. The game has ended, so a refusal here (a daily limit) must not undo it: say so, and the leader sends it by hand.
        int emailed = 0;
        string? problem = null;
        if (req.EmailPlayers == true)
        {
            try
            {
                string message = string.IsNullOrWhiteSpace(req.Message) ? DefaultMessage(plan) : req.Message.Trim();
                emailed = (await announcements.SendAsync(planId, new SendAnnouncementRequest(DefaultSubject(plan), message, AnnouncementService.Everyone), ct)).RecipientCount;
            }
            catch (ApiProblemException ex)
            {
                problem = ex.Message;
            }
        }
        return new WithdrawResult(true, ordered, true, emailed, problem, before);
    }

    /// <summary>"X is withdrawn" in the game's orders. Best effort: a refusal here must not stop the end, which is the point.</summary>
    private async Task<bool> PostOrderAsync(TrackingToken token, Guid gameId, FactionPlan plan, CancellationToken ct)
    {
        try
        {
            TrackingMine? mine = (await tracking.GetMineAsync(token, false, ct)).FirstOrDefault(g => g.Id == gameId);
            if (mine is null) return false;
            string text = $"{SideOf(plan)} is withdrawn";
            // The client id is Tracking's idempotency key for orders: a second try answers with the order it has.
            await tracking.CreateOrderAsync(token, gameId, new CreateTrackingOrder(text, "Faction", null, mine.MyWireId, null, 0, $"withdraw-{plan.Id:N}"), ct);
            return true;
        }
        catch (Exception ex) when (ex is TrackingCapException || ex is TrackingApiException { Status: not 401 })
        {
            return false;
        }
    }

    // ── Delete ───────────────────────────────────────────────────────────────────────────────────

    private Task<(bool Can, string? Why)> DeleteStateAsync(FactionPlan plan, CancellationToken ct) => PlanErasure.DeleteStateAsync(db, plan, ct);

    /// <summary>
    /// Owner only, session only, and the side's name typed. Removes the plan and everything in it: roster (people
    /// with no account too), units, briefing, maps, radio, announcements and their delivery records, activity,
    /// sender tokens, MCP call records, and the files on disk. The owner's own Tracking token is revoked first,
    /// because the delete takes the row that tracks it.
    /// </summary>
    public async Task DeleteAsync(Guid planId, string? confirmName, CancellationToken ct)
    {
        if (me.IsApiToken) throw new InteractiveSessionRequiredException();
        await access.RequireAsync(planId, PlanRole.Owner, ct);
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == planId, ct);
        string side = SideOf(plan);
        if (!string.Equals((confirmName ?? "").Trim(), side, StringComparison.OrdinalIgnoreCase))
            throw new ApiProblemException(400, "confirmName", $"Type the side's name, {side}, to confirm. Nothing was deleted.");
        (bool can, string? why) = await DeleteStateAsync(plan, ct);
        if (!can) throw new ApiProblemException(409, "cannotDelete", why!);

        // A token that is already queued for revoke belongs to a game that has ended: its sealed copy goes with the row.
        await tokens.RevokeMineAsync(planId, ct);
        if (await db.SenderTokens.AnyAsync(t => t.FactionPlanId == planId && t.RevokedAt == null && t.RevokeRequestedAt == null, ct))
            throw new ApiProblemException(409, "coLeaderAccessLive", "A co-leader still has Tracking access for this side. Ask them to remove it, then delete the plan.");

        await PlanErasure.EraseAsync(db, slots, plan, ct);
    }
}

/// <summary>
/// The rows of a plan that the database does NOT remove with it (#1126). Most tables cascade from the plan. These
/// two keep a plan id with no foreign key, so a deleted plan would leave a record of what its assistants did.
/// <c>PlanErasureTests</c> lists every table that holds a plan id and fails when a new one is missing here.
/// </summary>
public static class PlanErasure
{
    /// <summary>
    /// May the plan be deleted, with everything in it (#1126)? Two things stop it, and a roster is not one of them.
    /// A side with a live game in Tracking must be withdrawn first: ending a game is a separate act that the leader
    /// takes on purpose, and a delete must never end it as a side effect. A send in progress also stops it.
    /// A withdrawn side (its game has ended) may be deleted. Its game stays in Tracking, which is a separate service.
    /// The owner's Delete and the retention sweeper (#1128) both ask this, so the two cannot disagree.
    /// </summary>
    public static async Task<(bool Can, string? Why)> DeleteStateAsync(AppDbContext db, FactionPlan plan, CancellationToken ct)
    {
        if (plan.Status == PlanStatus.InTracking)
            return (false, "This side is in BLUFOR Tracking. Withdraw it first, then delete the plan.");
        if (await db.SendJobs.AnyAsync(j => j.FactionPlanId == plan.Id && (j.State == SendJobState.Running || j.State == SendJobState.Queued), ct))
            return (false, "A send is running. Wait until it is done.");
        // A send that stopped after it made the game leaves a live game and a plan that is not InTracking (#1289).
        if (plan.Status != PlanStatus.Ended && await db.SendJobs.AnyAsync(j => j.FactionPlanId == plan.Id && j.TrackingEventId != null, ct))
            return (false, "A send made a game for this side in Tracking, and it did not finish. Withdraw the side to end that game, then delete the plan.");
        return (true, null);
    }

    /// <summary>
    /// Removes the plan's rows in one transaction, then its files (#1252). The caller has checked
    /// <see cref="DeleteStateAsync"/> and the sender tokens. The files go after the commit, so a failed delete keeps them.
    /// </summary>
    public static async Task EraseAsync(AppDbContext db, UploadSlotService slots, FactionPlan plan, CancellationToken ct)
    {
        Guid planId = plan.Id;
        IReadOnlyList<string> held = await slots.KeysHeldByAsync(planId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await RemoveLooseRowsAsync(db, planId, ct);
        db.FactionPlans.Remove(plan);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await slots.DeletePlanFilesAsync(planId, held, ct);
    }

    public static async Task RemoveLooseRowsAsync(AppDbContext db, Guid planId, CancellationToken ct)
    {
        await db.McpToolCalls.Where(c => c.FactionPlanId == planId).ExecuteDeleteAsync(ct);
        await db.McpConfirmations.Where(c => c.FactionPlanId == planId).ExecuteDeleteAsync(ct);
    }
}
