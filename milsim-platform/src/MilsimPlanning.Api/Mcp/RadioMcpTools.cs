using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MilsimPlanning.Api.Radio;

namespace MilsimPlanning.Api.Mcp;

/// <summary>One net as an assistant sends it: its name, an optional unit, and channel ids such as "FRS3".</summary>
public sealed record McpNet(
    [property: Description("The call name players hear, for example \"Hammer\". At most 32 characters.")] string Name,
    [property: Description("The platoon this net is for, from the plan's units. Leave both unit ids out for a side-wide net.")] Guid? PlatoonId,
    [property: Description("The squad this net is for. Give a platoon or a squad, not both.")] Guid? SquadId,
    [property: Description("Channel id from the region list, for example \"FRS1\", \"GMRS20\", \"MURS3\" or \"PMR5\".")] string PrimaryChannel,
    [property: Description("Optional alternate channel id. Not the same frequency as the primary.")] string? AlternateChannel);

public sealed partial class PlanningMcpTools
{
    public const string RadioTool = "set_radio_plan";

    /// <summary>
    /// CM2 for an assistant (#1033): the same <see cref="RadioService"/> the Radio page calls, so the
    /// same legal channel lists and the same conflict check.
    ///
    /// <para><b>NO CONFIRM STEP.</b> A radio plan emails nobody, sends nothing to Tracking and changes
    /// nobody's access, which are the three things the confirm step exists for (#1016). It still needs
    /// a write token, and every call is audited and lands in the plan's activity.</para>
    /// </summary>
    [McpServerTool(Name = RadioTool, Title = "Set the radio plan", ReadOnly = false, Destructive = true, Idempotent = true)]
    [Description("Sets a side's radio plan: the region (\"US\": FRS 1-22, GMRS 1-22 which needs a license, MURS 1-5; " +
                 "\"EU\": PMR446 1-16), the event's marshal net to keep clear of, and the full list of nets. The list " +
                 "REPLACES the current nets; leave nets out to change only the region or the marshal net. Only channels " +
                 "on the region's list are accepted, and nothing is changed if any net is refused. Returns the plan with " +
                 "each net's check (ok, conflict, license) and the conflicts: two nets on one frequency (FRS 3 and GMRS 3 " +
                 "are the same frequency) or a net on the marshal net. Faction leader and co-leaders only; needs a token " +
                 "with write access.")]
    public Task<CallToolResult> SetRadioPlan(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        [Description("\"US\" or \"EU\". Leave it out to keep the current region.")] string? region = null,
        [Description("The event's marshal net, a channel id such as \"MURS1\". Leave it out to clear it.")] string? marshalChannel = null,
        [Description("The full list of nets, in order. Leave it out to keep the current nets.")] McpNet[]? nets = null,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            RequireWrite();
            RadioView view = await Service<RadioService>().ReplaceAsync(planId,
                new RadioSettingsRequest(region, marshalChannel),
                nets?.Select(n => new NetRequest(n.Name, n.PlatoonId, n.SquadId, n.PrimaryChannel, n.AlternateChannel)).ToList(),
                ct);
            return view;
        });
}
