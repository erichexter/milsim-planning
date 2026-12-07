using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Units;

namespace MilsimPlanning.Api.Mcp;

/// <summary>One squad in a <c>set_units</c> call.</summary>
public sealed record McpUnitSquad(
    [property: Description("The id of a squad to keep and rename, from get_units. Leave it out to make a new squad.")] Guid? Id,
    [property: Description("The squad name, for example \"1-1 Viper\". At most 32 characters (a BLUFOR Tracking cap).")] string Name);

/// <summary>One platoon in a <c>set_units</c> call, with its squads in order.</summary>
public sealed record McpUnitPlatoon(
    [property: Description("The id of a platoon to keep, from get_units. Leave it out to make a new platoon.")] Guid? Id,
    [property: Description("The platoon name, for example \"1st Platoon\". At most 32 characters (a BLUFOR Tracking cap).")] string Name,
    [property: Description("True for a command element (the HQ platoon). Defaults to false.")] bool IsCommandElement,
    [property: Description("The platoon's squads, in order. Leave it out or empty for a platoon with no squads.")] McpUnitSquad[]? Squads);

public sealed partial class PlanningMcpTools
{
    public const string UnitsReadTool = "get_units";
    public const string MovePlayerTool = "move_player";
    public const string SetUnitsTool = "set_units";

    [McpServerTool(Name = UnitsReadTool, Title = "Get the side's units", ReadOnly = true, Idempotent = true)]
    [Description("Returns the side's units: platoons, their squads, and who is in each, plus the players not yet " +
                 "assigned. Use the platoon, squad and player ids with move_player and set_units. Player emails are " +
                 "never included. Anyone on the side may read this.")]
    public Task<CallToolResult> GetUnits(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        CancellationToken ct = default) =>
        Run(async () => await Service<HierarchyService>().GetRosterHierarchyAsync(planId, ct));

    /// <summary>
    /// H02 for an assistant (#1022): move one player, through the same <see cref="HierarchyService"/> the
    /// Units page calls, so the same checks and the same "your squad changed" email.
    ///
    /// <para><b>NO CONFIRM STEP, LIKE THE WEB.</b> A leader on the Units page drags a player and the email
    /// goes; this is the same move. Moving a player with a confirmed account emails them their new squad,
    /// which the description says. It needs a write token, is audited, and lands in the plan's activity.</para>
    /// </summary>
    [McpServerTool(Name = MovePlayerTool, Title = "Move a player", ReadOnly = false, Destructive = true, Idempotent = true)]
    [Description("Moves one player to a squad, to a platoon's HQ, or out of all units. Give toSquadId for a squad, " +
                 "toPlatoonId for the platoon HQ, or neither to unassign. Give one, not both. A player with a confirmed " +
                 "BLUFOR account is emailed that their squad changed, the same as a move on the Units page. Returns the " +
                 "side's units after the move. Faction leader and co-leaders only; needs a token with write access.")]
    public Task<CallToolResult> MovePlayer(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        [Description("The player's id, from get_units.")] Guid playerId,
        [Description("The squad to move the player into. Give this or toPlatoonId, not both.")] Guid? toSquadId = null,
        [Description("The platoon whose HQ to move the player into. Give this or toSquadId, not both.")] Guid? toPlatoonId = null,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            RequireWrite();
            if (toSquadId is not null && toPlatoonId is not null)
                throw new ApiProblemException(400, "oneTarget", "Give a squad or a platoon HQ, not both.");

            var units = Service<HierarchyService>();
            if (toSquadId is { } sid) await units.AssignSquadAsync(planId, playerId, sid, ct);
            else if (toPlatoonId is { } pid) await units.AssignToPlatoonAsync(planId, playerId, pid, ct);
            else await units.AssignSquadAsync(planId, playerId, null, ct);

            return await units.GetRosterHierarchyAsync(planId, ct);
        });

    /// <summary>
    /// H01 for an assistant (#1022): set the whole unit structure, through the same
    /// <see cref="HierarchyService"/> the Units page calls. Like <c>set_radio_plan</c>, the list REPLACES
    /// the current units: a unit with an id is kept and renamed, a unit without one is made, and a unit
    /// left out is deleted. Players in a deleted unit are not deleted; they return to "Not assigned".
    ///
    /// <para><b>A CONFIRM STEP ONLY WHEN A LEADER LOSES ACCESS (#1257).</b> Restructuring units emails
    /// nobody. But a deleted unit sets its leader back to Player, which takes away leaders-only access.
    /// So when the list would do that, the first call changes nothing and names those people (as in
    /// #1256); the second call brings the token. A list that demotes nobody runs at once, as before.
    /// It needs a write token and is audited.</para>
    /// </summary>
    [McpServerTool(Name = SetUnitsTool, Title = "Set the side's units", ReadOnly = false, Destructive = true, Idempotent = true)]
    [Description("Sets the side's whole unit structure at once: the full list of platoons, each with its squads, in order. " +
                 "The list REPLACES the current units. A platoon or squad with an id (from get_units) is kept and renamed; " +
                 "one without an id is made; one left out is deleted. Deleting a unit does NOT delete its players: they " +
                 "return to \"Not assigned\". Each name is at most 32 characters (a BLUFOR Tracking cap); nothing changes if " +
                 "any name is refused or any id is not on this side. Returns the side's units after the change. Faction " +
                 "leader and co-leaders only; needs a token with write access. If a deleted unit has a squad or platoon leader, " +
                 "that person goes back to Player and loses leaders-only access. Then the first call changes NOTHING: it names " +
                 "those people and returns a confirmToken. Show that to the person. If they agree, call again with exactly the " +
                 "same arguments and the confirmToken, within 10 minutes.")]
    public Task<CallToolResult> SetUnits(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        [Description("The full list of platoons, in order. An empty list deletes every unit.")] McpUnitPlatoon[] platoons,
        [Description("The confirmToken from the first call. Leave it out unless a leader would lose access.")] string? confirmToken = null,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            RequireWrite();
            var spec = (platoons ?? [])
                .Select(p => new SetUnitsPlatoon(p.Id, p.Name, p.IsCommandElement,
                    (p.Squads ?? []).Select(s => new SetUnitsSquad(s.Id, s.Name)).ToList()))
                .ToList();
            var units = Service<HierarchyService>();

            if (!string.IsNullOrWhiteSpace(confirmToken))
            {
                await Service<McpConfirm>().RedeemAsync(confirmToken, SetUnitsTool, planId, spec, ct);
                return await units.SetUnitsAsync(planId, spec, ct);
            }

            var losing = await units.LeadersLosingAccessAsync(planId, spec, ct);
            if (losing.Count == 0) return await units.SetUnitsAsync(planId, spec, ct);

            ConfirmTicket ticket = await Service<McpConfirm>().IssueAsync(SetUnitsTool, planId, spec, ct);
            return new
            {
                status = "needsConfirm",
                changed = false,
                confirmToken = ticket.ConfirmToken,
                expiresAt = ticket.ExpiresAt,
                leadersLosingAccess = losing.Select(l => new { l.PlayerId, l.Name, l.Callsign, l.Role, unit = l.Unit }),
                message = $"Nothing is changed yet. {losing.Count} leader(s) would go back to Player and lose leaders-only access " +
                          "because their unit is deleted. Show this list to the person, then call set_units again with the same arguments and this confirmToken.",
            };
        });
}
