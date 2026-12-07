using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Plans;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Mcp;

public sealed partial class PlanningMcpTools
{
    public const string TrackingRunnersTool = "tracking_runners";

    /// <summary>What the confirm token is bound to: the plan and the new setting. Another setting is refused.</summary>
    private sealed record TrackingRunnersArgs(Guid PlanId, string Setting);

    /// <summary>
    /// "Who runs BLUFOR Tracking on this side?" for an assistant (#1219, from #1207): the same
    /// <see cref="TrackingRunnersService"/> as the Send page, so the same access check and the same values.
    ///
    /// <para><b>READ NEEDS NO WRITE TOKEN; SET DOES, AND IT IS CONFIRMED.</b> Reading changes nothing, so a
    /// read token may do it. The setting decides who gets the app email on the next send, which is the thing
    /// the confirm step exists for (#1016). So a change is two calls and the first changes nothing. Staff
    /// are checked before anything else, so a player or a stranger learns nothing from the wording of a refusal.</para>
    /// </summary>
    [McpServerTool(Name = TrackingRunnersTool, Title = "Read or set who runs BLUFOR Tracking", ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Reads or sets who runs BLUFOR Tracking on a side. Values: \"everyPlayer\", \"onePerSquad\" (the default: at least one tracker in each squad) " +
                 "and \"leadersOnly\". Leave `setting` out to READ the current value and the people a leader marked as trackers; a read token is enough. " +
                 "To CHANGE it, give `setting`. That is two calls. The first call changes NOTHING: it returns the current and the new value and a confirmToken. " +
                 "Show that to the person. If they agree, call again with exactly the same arguments and the confirmToken, within 10 minutes. " +
                 "The change affects the next app email and the next event email, not any already sent. " +
                 "Faction leader and co-leaders only; setting needs a token with write access.")]
    public Task<CallToolResult> TrackingRunners(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        [Description("\"everyPlayer\", \"onePerSquad\" or \"leadersOnly\". Leave it out to read the current value.")] string? setting = null,
        [Description("The confirmToken from the first call. Leave it out to get the preview.")] string? confirmToken = null,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            var runners = Service<TrackingRunnersService>();
            if (string.IsNullOrWhiteSpace(setting))
                return await runners.GetAsync(planId, ct);   // CoLeader check lives in the service

            RequireWrite();
            await Service<IPlanAccess>().RequireAsync(planId, PlanRole.CoLeader, ct);
            if (!TrackingRunnersPolicy.TryParse(setting, out Data.Entities.TrackingRunners wanted))
                throw new ApiProblemException(400, "badRunners", "Choose one of: everyPlayer, onePerSquad, leadersOnly.");
            string word = TrackingRunnersPolicy.Word(wanted);   // one spelling, so "EveryPlayer" and "everyPlayer" confirm the same
            var args = new TrackingRunnersArgs(planId, word);

            if (!string.IsNullOrWhiteSpace(confirmToken))
            {
                await Service<McpConfirm>().RedeemAsync(confirmToken, TrackingRunnersTool, planId, args, ct);
                TrackingRunnersView done = await runners.SetAsync(planId, word, ct);
                return new { status = "set", done };
            }

            TrackingRunnersView now = await runners.GetAsync(planId, ct);
            ConfirmTicket ticket = await Service<McpConfirm>().IssueAsync(TrackingRunnersTool, planId, args, ct);
            return new
            {
                status = "needsConfirm",
                changed = false,
                confirmToken = ticket.ConfirmToken,
                expiresAt = ticket.ExpiresAt,
                current = now.Setting,
                setting = word,
                willDo = new[]
                {
                    $"Change who runs Tracking from {now.Setting} to {word}",
                    "Change who gets the app email and the event email on the next send. Nothing already sent changes",
                },
                message = "Nothing is changed yet. Show this to the person, then call tracking_runners again with the same arguments and this confirmToken.",
            };
        });
}
