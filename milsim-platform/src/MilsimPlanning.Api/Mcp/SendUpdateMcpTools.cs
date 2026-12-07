using ModelContextProtocol.Server;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Plans;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Mcp;

public sealed partial class PlanningMcpTools
{
    /// <summary>What the update's confirm token is bound to. Keys and choices are sorted, so the same ask always has the same shape.</summary>
    private sealed record UpdateArgs(Guid PlanId, string Mode, string[] Keys, string[] Choices);

    /// <summary>
    /// <c>send_to_tracking</c> in update mode (#1067): the same list as the Send changes screen (G06,
    /// <see cref="SendChangesService"/>), the same Tracking roster check (<see cref="SendUpdateService.ReviewAsync"/>)
    /// and the same <see cref="SendUpdateService.StartAsync"/> the screen's button calls, behind the confirm step (#1016).
    ///
    /// <para><b>THE PREVIEW IS THE SCREEN.</b> It is built from the services the screen reads, not a second
    /// reading of the plan, so the assistant and the page cannot disagree about what will be sent.</para>
    ///
    /// <para><b>A FIELD MOVE IS NEVER OVERWRITTEN BY DEFAULT.</b> A player a marshal moved in Tracking after
    /// the last send is listed as a conflict. A move with no choice is held back, here and again in the job,
    /// so an assistant that skips <c>choices</c> cannot undo a field move.</para>
    /// </summary>
    private async Task<object> SendUpdateAsync(Guid planId, string[]? changes, Dictionary<string, string>? choices, string? confirmToken, CancellationToken ct)
    {
        // Staff first, so a player or a stranger learns nothing about the plan from a refusal's wording.
        await Service<IPlanAccess>().RequireAsync(planId, PlanRole.CoLeader, ct);
        if (!Service<IConfiguration>().GetValue("Send:Enabled", false))
            throw new ApiProblemException(503, "sendNotOpen", "Sending to BLUFOR Tracking is not open yet.");

        SendChangesView list = await Service<SendChangesService>().ChangesAsync(planId, ct);
        if (!list.HasBaseline)
            return new { status = "notSentYet", sent = false, message = $"{list.Side} has not been sent yet. Send the side first (send_to_tracking without mode)." };
        if (list.Lock is { } held)
            return new { status = "locked", sent = false, message = held.Mine ? "Your send is already running or stopped. Wait for it, or retry it in the web app." : $"{held.By} is sending this side right now. Wait until it is done." };

        string[] sendable = [.. list.Changes.Where(c => c.Sendable).Select(c => c.Key)];
        string[] keys = [.. (changes is { Length: > 0 } ? changes : sendable).Distinct().Order(StringComparer.Ordinal)];
        string[] picks = [.. (choices ?? []).OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => $"{c.Key}={c.Value}")];
        if (keys.Length == 0)
            return new { status = "nothingToSend", sent = false, since = list.Since, message = "Nothing has changed that Tracking can take since the last send." };
        var args = new UpdateArgs(planId, "update", keys, picks);

        if (!string.IsNullOrWhiteSpace(confirmToken))
        {
            await Service<McpConfirm>().RedeemAsync(confirmToken, SendToTrackingTool, planId, args, ct);
            SendJobView job = await Service<SendUpdateService>().StartAsync(planId, new StartUpdateRequest([.. keys], choices), ct, viaAssistant: true);
            return new { status = "started", sent = true, mode = "update", job };
        }

        // No token for a list that StartAsync would refuse: a yes to a send that fails is wasted.
        HashSet<string> known = [.. sendable];
        if (keys.Any(k => !known.Contains(k)))
            throw new ApiProblemException(409, "listChanged", "A key you gave is not a change the list shows as sendable. Ask again without changes to see the list.");

        // The sender's own Tracking access is made in the web app. Say so before a token, not after the yes.
        await Service<SendJobService>().SenderTokenForAssistantAsync(planId, ct);
        UpdateReview review = await Service<SendUpdateService>().ReviewAsync(planId, ct);
        HashSet<string> chosen = [.. (choices ?? []).Keys];
        List<string> held2 = [.. review.Conflicts.Select(c => c.Key).Where(k => keys.Contains(k) && !chosen.Contains(k))];

        ConfirmTicket ticket = await Service<McpConfirm>().IssueAsync(SendToTrackingTool, planId, args, ct);
        return new
        {
            status = "needsConfirm",
            sent = false,
            mode = "update",
            confirmToken = ticket.ConfirmToken,
            expiresAt = ticket.ExpiresAt,
            since = list.Since,
            side = list.Side,
            sending = list.Changes.Where(c => keys.Contains(c.Key)),
            notSendable = list.Changes.Where(c => !c.Sendable),
            trackingChecked = review.Available,
            trackingNote = review.Reason,
            fieldMoves = review.Conflicts,
            heldBack = held2,
            message = "Nothing is sent yet. Confirming writes these changes to the live BLUFOR Tracking game the last send made, and may email players. " +
                      (held2.Count > 0 ? $"{held2.Count} move(s) were made in Tracking since the last send and have no choice, so they will be held back. " : "") +
                      "Show this to the person, then call send_to_tracking again with mode \"update\", the same arguments and this confirmToken.",
        };
    }
}
