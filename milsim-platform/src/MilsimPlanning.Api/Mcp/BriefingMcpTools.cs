using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MilsimPlanning.Api.Briefing;

namespace MilsimPlanning.Api.Mcp;

public sealed partial class PlanningMcpTools
{
    public const string BriefingReadTool = "get_briefing";
    public const string WriteBriefingTool = "write_briefing_section";

    [McpServerTool(Name = BriefingReadTool, Title = "Get the briefing", ReadOnly = true, Idempotent = true)]
    [Description("Returns the side's briefing sections in order, each with its title, Markdown body, who can read it " +
                 "(everyone, leaders or coLeaders), whether it is sent to Tracking, whether it is published, and whether " +
                 "the draft has unpublished changes. Faction leader and co-leaders see every section and its draft. " +
                 "Anyone else on the side sees only published sections their role may read, as last published.")]
    public Task<CallToolResult> GetBriefing(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        CancellationToken ct = default) =>
        Run(async () => await Service<ContentService>().ListAsync(planId, ct: ct));

    /// <summary>
    /// B01 for an assistant (#1026): write ONE briefing section through the same <see cref="ContentService"/>
    /// the web editor calls, so the same limits, the same HTML stripping and the same section lock apply.
    ///
    /// <para><b>A DRAFT BY DEFAULT.</b> The section is saved, not shown: players read the last PUBLISHED
    /// version, so an assistant's half-finished OPORD reaches nobody until <c>publish</c> is true or a leader
    /// publishes it in the editor. Publishing emails nobody and changes nobody's access, so there is no
    /// preview-and-confirm step; the call needs a write token and is audited "via AI assistant".</para>
    ///
    /// <para><b>THE LOCK.</b> If a person has the section open in the editor, the call is refused with
    /// <c>sectionLocked</c> rather than overwriting their work. The tool never leaves a lock behind.</para>
    /// </summary>
    [McpServerTool(Name = WriteBriefingTool, Title = "Write a briefing section", ReadOnly = false, Destructive = true, Idempotent = true)]
    [Description("Creates or updates one briefing section. Give sectionId (from get_briefing) to update that section. " +
                 "Without it, a section with the same title (any capitals) is updated, or a new one is made, so " +
                 "running the same call twice does not make two. bodyMarkdown REPLACES the whole body. " +
                 "Raw HTML is stripped; use Markdown. The section is saved as a DRAFT that players do not see " +
                 "until publish is true or a leader publishes it. Put objectives in a section for leaders only. " +
                 "audience is everyone, leaders or coLeaders (default everyone for a new section, unchanged for an " +
                 "existing one). inTracking sends the section to the BLUFOR Tracking event briefing; it is refused " +
                 "for a coLeaders section. If a person is editing the section the call fails with sectionLocked and " +
                 "changes nothing. Faction leader and co-leaders only; needs a token with write access.")]
    public Task<CallToolResult> WriteBriefingSection(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        [Description("The section title, for example \"Mission (OPORD)\". At most 200 characters.")] string title,
        [Description("The whole section body in Markdown. Replaces the current body. At most 100,000 characters.")] string bodyMarkdown,
        [Description("The id of the section to update, from get_briefing. Leave it out to match by title or make a new section.")] Guid? sectionId = null,
        [Description("Who can read the section once published: everyone, leaders or coLeaders. Leave it out to keep it.")] string? audience = null,
        [Description("True to also send the section to the BLUFOR Tracking event briefing. Refused for coLeaders. Leave it out to keep it.")] bool? inTracking = null,
        [Description("True to publish the section now, so players can read it. Default false: the section stays a draft.")] bool publish = false,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            RequireWrite();
            return await Service<ContentService>().WriteSectionAsync(planId, sectionId, title, bodyMarkdown, audience, inTracking, publish, ct);
        });
}
