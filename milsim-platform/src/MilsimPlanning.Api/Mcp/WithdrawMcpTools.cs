using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Mcp;

public sealed partial class PlanningMcpTools
{
    public const string WithdrawTool = "withdraw";

    /// <summary>What the confirm token is bound to: the plan and the email. A changed argument is refused.</summary>
    private sealed record WithdrawArgs(Guid PlanId, bool EmailPlayers, string Message);

    /// <summary>
    /// Withdraw a side for an assistant (#1068, board S04): the same <see cref="WithdrawService"/> as the Danger
    /// zone, behind the preview-and-confirm step (#1016). Ending a game in Tracking cannot be undone, so the
    /// first call changes nothing, and the second must bring the token and the same arguments. The typed side
    /// name of the web is replaced by that token, which is bound to the plan, the account and the arguments.
    /// It uses the caller's own stored Tracking access (made in the web app), never a session.
    /// </summary>
    [McpServerTool(Name = WithdrawTool, Title = "Withdraw the side: end its Tracking game", ReadOnly = false, Destructive = true, Idempotent = false)]
    [Description("Withdraws a side that is in BLUFOR Tracking: posts the order \"<side> is withdrawn\" in its game, ends the game, " +
                 "closes the side's join link and waitlist, and queues the revoke of the Tracking access that sends used. ENDING A GAME CANNOT BE UNDONE. " +
                 "It is two calls. The first call changes NOTHING: it returns what will happen, how many people would be emailed and a confirmToken. " +
                 "Show that to the person. If they agree, call again with exactly the same arguments and the confirmToken, within 10 minutes. " +
                 "`emailPlayers` (default false) also emails the side's players and co-leaders; `message` replaces the default email text. " +
                 "The caller's Tracking access must already be made in the web app (Send to Tracking > allow once). " +
                 "Faction leader and co-leaders only; needs a token with write access. To delete an empty plan, use the web app.")]
    public Task<CallToolResult> Withdraw(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        [Description("Also email the side's players and co-leaders. Default false.")] bool emailPlayers = false,
        [Description("The email text. Leave it out for the default.")] string? message = null,
        [Description("The confirmToken from the first call. Leave it out to get the preview.")] string? confirmToken = null,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            RequireWrite();
            await Service<IPlanAccess>().RequireAsync(planId, PlanRole.CoLeader, ct);   // staff first: a player or a stranger learns nothing from a refusal's wording
            var withdraw = Service<WithdrawService>();
            WithdrawView view = await withdraw.ViewAsync(planId, ct);
            string text = string.IsNullOrWhiteSpace(message) ? view.Message : message.Trim();
            var args = new WithdrawArgs(planId, emailPlayers, text);

            if (!string.IsNullOrWhiteSpace(confirmToken))
            {
                await Service<McpConfirm>().RedeemAsync(confirmToken, WithdrawTool, planId, args, ct);
                WithdrawResult done = await withdraw.WithdrawAsync(planId, new WithdrawRequest(null, text, emailPlayers), ct, viaAssistant: true);
                return new { status = "withdrawn", done };
            }

            if (!view.CanWithdraw)
                return new
                {
                    status = "cannotWithdraw",
                    withdrawn = false,
                    message = view.State == "ended" ? $"{view.Side} is already withdrawn." : $"{view.Side} is not in BLUFOR Tracking, so there is no game to end.",
                };

            ConfirmTicket ticket = await Service<McpConfirm>().IssueAsync(WithdrawTool, planId, args, ct);
            return new
            {
                status = "needsConfirm",
                withdrawn = false,
                confirmToken = ticket.ConfirmToken,
                expiresAt = ticket.ExpiresAt,
                side = view.Side,
                players = view.Players,
                willEmail = emailPlayers ? view.Emails : 0,
                emailSubject = emailPlayers ? view.Subject : null,
                emailText = emailPlayers ? text : null,
                willDo = new[]
                {
                    $"Post the order \"{view.Side} is withdrawn\" in the game",
                    "End the game in Tracking. This cannot be undone; nothing is deleted",
                    "Close the join link and the waitlist",
                    "Queue the revoke of the Tracking access that sends used",
                },
                message = "Nothing is withdrawn yet. Confirming ends the Tracking game, and that cannot be undone. Show this to the person, then call withdraw again with the same arguments and this confirmToken.",
            };
        });
}
