using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Plans;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Mcp;

public sealed partial class PlanningMcpTools
{
    public const string SendReadinessTool = "get_send_readiness";
    public const string SendToTrackingTool = "send_to_tracking";

    /// <summary>What the confirm token is bound to: the plan, the target game and the time. A changed argument is refused.</summary>
    private sealed record SendArgs(Guid PlanId, string Into, string When, bool Remind);

    /// <summary>
    /// G01 for an assistant (#1050): the same <see cref="SendCheckService"/> the check screen and the My
    /// plans readiness bar read, so the assistant and the page cannot disagree. It READS: it sends nothing,
    /// emails nobody and calls no tile server (the tile test result is the last saved one; run
    /// <c>validate_map</c> to run a new one), so a read token may call it and no confirm step applies.
    /// </summary>
    [McpServerTool(Name = SendReadinessTool, Title = "Check whether the side is ready to send", ReadOnly = true, Idempotent = true)]
    [Description("Checks whether a side is ready to be sent to BLUFOR Tracking, the way the Send to Tracking screen does. " +
                 "Returns `required` rows (AO boundary, game start and end, co-leaders' confirmed emails, map tile test, " +
                 "map pack within Tracking's limits, callsigns unique and storable, names within Tracking's limits, walk-up code), each " +
                 "with a state of ok or fail, and `recommended` rows (players not in a squad, emails not confirmed, places not claimed, " +
                 "radio conflicts), each a warn. `canSend` is true only when every required row is ok. `readiness` gives the " +
                 "wording the app uses: \"1 of 7 ready\", \"Ready\" or \"Ready · 2 to look at\". `preview` says what Tracking's game " +
                 "gets, and `notSent` what stays in Planning. Nothing is sent. Faction leader and co-leaders only.")]
    public Task<CallToolResult> GetSendReadiness(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        CancellationToken ct = default) =>
        Run(async () => await Service<SendCheckService>().CheckAsync(planId, ct));

    /// <summary>
    /// Send to Tracking for an assistant (#1058): the same <see cref="SendJobService"/> the Send to Tracking
    /// screen starts, behind the preview-and-confirm step (#1016). It writes to a LIVE Tracking and makes
    /// the side's players members of a game, so it never sends on the first call.
    ///
    /// <para><b>NO SEND WITHOUT A TOKEN THAT FITS.</b> The first call changes nothing: it returns the
    /// check, where the side will go, and a confirm token. The second call must bring that token and the
    /// SAME arguments, and the plan must not have changed in between (<see cref="McpConfirm"/>).</para>
    ///
    /// <para><b>THE SENDER'S ACCESS IS MADE IN THE WEB APP.</b> Tracking refuses token making to a token,
    /// so an assistant cannot make the sender's Tracking access. It uses the one the person made once in
    /// the web app, and says so when there is none. It is the sender's own, so a game goes to the sender
    /// as owner, never to the assistant.</para>
    ///
    /// <para><b>NOW OR LATER, THE SAME RULES AS THE SCREEN.</b> <c>when</c> goes through the same reading
    /// as the Send to Tracking screen (G02/G02b), so the preview says the exact time the send will go on
    /// the plan's clock, and a time the screen would refuse is refused here before any token is issued. A
    /// scheduled send runs later with the sender's stored Tracking token and nobody signed in. A side that
    /// is not ready gets NO token: a yes to a send that would be refused is wasted.</para>
    /// </summary>
    [McpServerTool(Name = SendToTrackingTool, Title = "Send the side to BLUFOR Tracking", ReadOnly = false, Destructive = false, Idempotent = false)]
    [Description("Sends the side to BLUFOR Tracking: makes the game (or fills a game the sender owns), with the side's co-leaders, " +
                 "units, roster, map and briefing. It writes to a live Tracking and gives the side's players a place in the game, so it " +
                 "is two calls. The first call sends NOTHING: it returns the readiness check, where the side will go (a new game, or what " +
                 "the roster merge does to a game the sender owns) and a confirmToken. Show that to the person. If they agree, call again " +
                 "with exactly the same arguments and the confirmToken, within 10 minutes. If the plan changed after the preview, you need " +
                 "a new preview. A side that is not ready gets no token: fix the required rows (see get_send_readiness) first. `into` is " +
                 "\"new\" (the default) or the id of a Tracking game the sender owns. `when` is \"now\" (the default), \"evening\" " +
                 "(6 pm the evening before the game, moves if the date moves) or a date and time such as 2026-12-11T15:00 on the plan's clock; " +
                 "it must be in the future and before the game starts. `remindPlayers` (scheduled sends only) also emails players a reminder " +
                 "the evening before. `mode` \"update\" sends the changes made since the last send, from the same list as the Send changes screen: " +
                 "the preview lists each change with its key and any player moved in Tracking since, then call again with `changes` (keys) and " +
                 "`choices` (\"tracking\" or \"planning\" for each held move) and the confirmToken. `into`, `when` and `remindPlayers` do not apply to an update. The sender's Tracking access must already be made in the web app (Send to Tracking > allow once); this tool " +
                 "cannot make it. Faction leader and co-leaders only; needs a token with write access.")]
    public Task<CallToolResult> SendToTracking(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        [Description("\"new\" for a new Tracking game (default), or the id of a Tracking game the sender owns.")] string? into = null,
        [Description("\"now\" (default), \"evening\" (the evening before the game), or a date and time like 2026-12-11T15:00.")] string? when = null,
        [Description("For a scheduled send: also email the players a reminder the evening before. Default false.")] bool remindPlayers = false,
        [Description("The confirmToken from the first call. Leave it out to get the preview.")] string? confirmToken = null,
        [Description("\"first\" (default) sends the side. \"update\" sends changes made since the last send (the G06 list).")] string? mode = null,
        [Description("Update mode only: the keys of the changes to send, from the preview. Leave out to send every change the list shows as sendable.")] string[]? changes = null,
        [Description("Update mode only: for a player moved in Tracking since the last send, \"tracking\" (keep the field move) or \"planning\", by change key.")] Dictionary<string, string>? choices = null,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            RequireWrite();
            if (string.Equals(mode, "update", StringComparison.OrdinalIgnoreCase))
                return await SendUpdateAsync(planId, changes, choices, confirmToken, ct);
            if (changes is { Length: > 0 } || choices is { Count: > 0 })
                throw new ApiProblemException(400, "badArguments", "changes and choices belong to mode \"update\".");
            string target = string.IsNullOrWhiteSpace(into) ? "new" : into.Trim().ToLowerInvariant();
            string time = string.IsNullOrWhiteSpace(when) ? "now" : when.Trim();
            if (time.Equals("now", StringComparison.OrdinalIgnoreCase) || time.Equals("evening", StringComparison.OrdinalIgnoreCase)) time = time.ToLowerInvariant();

            // Staff first, so a player or a stranger learns nothing about the plan from a refusal's wording.
            await Service<IPlanAccess>().RequireAsync(planId, PlanRole.CoLeader, ct);
            if (!Service<IConfiguration>().GetValue("Send:Enabled", false))
                throw new ApiProblemException(503, "sendNotOpen", "Sending to BLUFOR Tracking is not open yet.");

            var sends = Service<SendJobService>();
            var args = new SendArgs(planId, target, time, remindPlayers && time != "now");

            if (!string.IsNullOrWhiteSpace(confirmToken))
            {
                await Service<McpConfirm>().RedeemAsync(confirmToken, SendToTrackingTool, planId, args, ct);
                SendJobView job = await sends.StartAsync(planId, new StartSendRequest(target, time, args.Remind), ct, viaAssistant: true);
                return new { status = "started", sent = true, job };
            }

            string goesAt = await sends.WhenLabelAsync(planId, time, ct);   // refuses a bad time before any token exists
            var check = Service<SendCheckService>();
            SendCheck verdict = await check.CheckAsync(planId, ct);
            if (!verdict.CanSend)
                return new
                {
                    status = "notReady",
                    sent = false,
                    readiness = verdict.Readiness.Text,
                    required = verdict.Required,
                    message = "The side is not ready, so there is nothing to confirm. Fix the required rows that are not ok, then ask again.",
                };

            TrackingToken senderToken = await sends.SenderTokenForAssistantAsync(planId, ct);
            object destination;
            if (target == "new")
                destination = new { kind = "newGame" };
            else
            {
                IReadOnlyList<OwnedGame> owned = await check.OwnedGamesAsync(planId, ct, senderToken);
                if (!Guid.TryParse(target, out Guid gameId) || owned.All(g => g.Id != gameId))
                    throw new ApiProblemException(400, "notYourGame", "That Tracking game is not one the sender owns, or it has ended.");
                destination = new { kind = "ownedGame", merge = await check.MergePreviewAsync(planId, gameId, ct, senderToken) };
            }

            ConfirmTicket ticket = await Service<McpConfirm>().IssueAsync(SendToTrackingTool, planId, args, ct);
            return new
            {
                status = "needsConfirm",
                sent = false,
                confirmToken = ticket.ConfirmToken,
                expiresAt = ticket.ExpiresAt,
                readiness = verdict.Readiness.Text,
                goesAt,
                remindPlayers = args.Remind,
                destination,
                preview = verdict.Preview,
                notSent = verdict.NotSent,
                recommended = verdict.Recommended,
                message = (goesAt == "now"
                              ? "Nothing is sent yet. Confirming writes this side to a live BLUFOR Tracking game now and gives its players a place in it. "
                              : $"Nothing is scheduled yet. Confirming schedules the send for {goesAt}; it then writes this side to a live BLUFOR Tracking game with nobody signed in. ") +
                          "Show this to the person, then call send_to_tracking again with the same arguments and this confirmToken.",
            };
        });
}
