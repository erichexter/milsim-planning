using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Units;

namespace MilsimPlanning.Api.Mcp;

/// <summary>One squad in a <c>set_units</c> call.</summary>
public sealed record McpUnitSquad(
    [property: Description("The id of a squad to keep and rename, from get_units. Leave it out to make a new squad.")] Guid? Id,
    [property: Description("The squad name, for example \"1-1 Viper\". At most 32 characters (a BLUFOR Tracking cap).")] string Name,
    [property: Description("The id of a player already in this squad, to make the squad leader. Leave it out to keep the current leader.")] Guid? LeaderPlayerId = null);

/// <summary>One platoon in a <c>set_units</c> call, with its squads in order.</summary>
public sealed record McpUnitPlatoon(
    [property: Description("The id of a platoon to keep, from get_units. Leave it out to make a new platoon.")] Guid? Id,
    [property: Description("The platoon name, for example \"1st Platoon\". At most 32 characters (a BLUFOR Tracking cap).")] string Name,
    [property: Description("True for a command element (the HQ platoon). Defaults to false.")] bool IsCommandElement,
    [property: Description("The platoon's squads, in order. Leave it out or empty for a platoon with no squads.")] McpUnitSquad[]? Squads,
    [property: Description("The id of a player already in this platoon, to make the platoon leader. Leave it out to keep the current leader.")] Guid? LeaderPlayerId = null);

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
        [Description("Optional. \"squadLeader\", \"platoonLeader\" or \"player\": the player's unit role after the move. " +
                     "A squad leader must be moved into a squad, and a platoon leader into a platoon or one of its squads. " +
                     "Naming a leader replaces the unit's old leader. Without this, a moved leader becomes a plain player.")] string? unitRole = null,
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
            if (unitRole is not null)
                await units.SetPlayerUnitRoleAsync(planId, playerId, new SetPlayerUnitRoleRequest(unitRole), ct);

            return await units.GetRosterHierarchyAsync(planId, ct);
        });

    /// <summary>
    /// H01 for an assistant (#1022): set the whole unit structure, through the same
    /// <see cref="HierarchyService"/> the Units page calls. Like <c>set_radio_plan</c>, the list REPLACES
    /// the current units: a unit with an id is kept and renamed, a unit without one is made, and a unit
    /// left out is deleted. Players in a deleted unit are not deleted; they return to "Not assigned".
    ///
    /// <para><b>NO CONFIRM STEP.</b> Restructuring units emails nobody and changes nobody's access, so
    /// there is nothing to preview. It still needs a write token and is audited.</para>
    /// </summary>
    [McpServerTool(Name = SetUnitsTool, Title = "Set the side's units", ReadOnly = false, Destructive = true, Idempotent = true)]
    [Description("Sets the side's whole unit structure at once: the full list of platoons, each with its squads, in order. " +
                 "The list REPLACES the current units. A platoon or squad with an id (from get_units) is kept and renamed; " +
                 "one without an id is made; one left out is deleted. Deleting a unit does NOT delete its players: they " +
                 "return to \"Not assigned\". Each name is at most 32 characters (a BLUFOR Tracking cap); nothing changes if " +
                 "any name is refused or any id is not on this side. Returns the side's units after the change. Faction " +
                 "leader and co-leaders only; needs a token with write access.")]
    public Task<CallToolResult> SetUnits(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        [Description("The full list of platoons, in order. An empty list deletes every unit.")] McpUnitPlatoon[] platoons,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            RequireWrite();
            var spec = (platoons ?? [])
                .Select(p => new SetUnitsPlatoon(p.Id, p.Name, p.IsCommandElement,
                    (p.Squads ?? []).Select(s => new SetUnitsSquad(s.Id, s.Name, s.LeaderPlayerId)).ToList(), p.LeaderPlayerId))
                .ToList();
            return await Service<HierarchyService>().SetUnitsAsync(planId, spec, ct);
        });
}
