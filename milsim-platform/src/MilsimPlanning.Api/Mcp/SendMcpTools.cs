using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Mcp;

public sealed partial class PlanningMcpTools
{
    public const string SendReadinessTool = "get_send_readiness";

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
}
