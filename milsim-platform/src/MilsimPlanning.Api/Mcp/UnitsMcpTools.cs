using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data.Entities;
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

    /// <summary>What the confirm token is bound to: the plan, the player and the target. A changed argument is refused.</summary>

    /// <summary>
    /// H02 for an assistant (#1022): move one player, through the same <see cref="HierarchyService"/> the
    /// Units page calls, so the same checks and the same "your squad changed" email.
    ///
    /// <para><b>A MOVE THAT EMAILS NEEDS A CONFIRM (#1251, M5).</b> One move sends one email to a real person,
    /// and a looping assistant could mail the whole roster, one move at a time. So when the move would send
    /// the "your squad changed" email, the first call changes nothing and returns a preview and a token
    /// (#1016); the second call must bring the token and the same arguments. A move that sends no email (an
    /// unclaimed place, a platoon HQ, no change) goes straight through, as before.</para>
    /// </summary>
    [McpServerTool(Name = MovePlayerTool, Title = "Move a player", ReadOnly = false, Destructive = true, Idempotent = true)]
    [Description("Moves one player to a squad, to a platoon's HQ, or out of all units. Give toSquadId for a squad, " +
                 "toPlatoonId for the platoon HQ, or neither to unassign. Give one, not both. A player with a confirmed " +
                 "BLUFOR account is emailed that their squad changed, the same as a move on the Units page. Returns the " +
                 "side's units after the move. Two kinds of move need two calls: a move that EMAILS the player, and a move that makes " +
                 "or removes a squad or platoon leader (that CHANGES ACCESS: leaders read leaders-only briefing, points and the overview). " +
                 "The first call changes NOTHING and returns a preview (who is emailed, who gains or loses leader access) and a " +
                 "confirmToken. Show it to the person. If they agree, call again with the same arguments and the confirmToken, within " +
                 "10 minutes. A move that emails nobody and changes nobody's unit role needs no confirmToken. " +
                 "Faction leader and co-leaders only; needs a token with write access.")]
    public Task<CallToolResult> MovePlayer(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        [Description("The player's id, from get_units.")] Guid playerId,
        [Description("The squad to move the player into. Give this or toPlatoonId, not both.")] Guid? toSquadId = null,
        [Description("The platoon whose HQ to move the player into. Give this or toSquadId, not both.")] Guid? toPlatoonId = null,
        [Description("Optional. \"squadLeader\", \"platoonLeader\" or \"player\": the player's unit role after the move. " +
                     "A squad leader must be moved into a squad, and a platoon leader into a platoon or one of its squads. " +
                     "Naming a leader replaces the unit's old leader. Without this, a moved leader becomes a plain player.")] string? unitRole = null,
        [Description("The confirmToken from the first call, when the move emails the player or changes a unit role. Leave it out to get the preview.")] string? confirmToken = null,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            RequireWrite();
            if (toSquadId is not null && toPlatoonId is not null)
                throw new ApiProblemException(400, "oneTarget", "Give a squad or a platoon HQ, not both.");

            var units = Service<HierarchyService>();

            /* Preview-and-confirm (BUILD-PLAN 3.3) for a move that EMAILS the player (#1251) or CHANGES ACCESS through a
             * unit role (#1247). One token covers both, because the arguments are the same. A role change counts a leader
             * the move drops, not only a role the call names. */
            List<HierarchyService.RoleChange> roleChanges = await units.PreviewMoveRolesAsync(planId, playerId, toSquadId, toPlatoonId, unitRole, ct);
            MovePreview move = await units.PreviewMoveAsync(planId, playerId, toSquadId, toPlatoonId, ct);
            var args = new MovePlayerArgs(planId, playerId, toSquadId, toPlatoonId, unitRole);
            /* A token, when given, is ALWAYS redeemed against these exact arguments: a call that changes the
             * arguments (another squad, no squad) must fail confirmMismatch, not slip through as a move that
             * "needs no confirm". */
            if (!string.IsNullOrWhiteSpace(confirmToken))
                await Service<McpConfirm>().RedeemAsync(confirmToken, MovePlayerTool, planId, args, ct);
            else if (roleChanges.Count > 0 || move.WillEmail)
            {
                if (roleChanges.Count > 0)
                    return await RoleConfirmPreviewAsync(MovePlayerTool, planId, args, roleChanges, ct);
                ConfirmTicket ticket = await Service<McpConfirm>().IssueAsync(MovePlayerTool, planId, args, ct);
                return new
                {
                    status = "needsConfirm",
                    moved = false,
                    confirmToken = ticket.ConfirmToken,
                    expiresAt = ticket.ExpiresAt,
                    player = move.Player,
                    from = move.From,
                    to = move.To,
                    willEmail = 1,
                    message = "Nothing is moved yet. Moving this player emails them that their squad changed. Show this to the person, then call move_player again with the same arguments and the confirmToken.",
                };
            }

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
                 "leader and co-leaders only; needs a token with write access. A call that makes or removes a squad or platoon leader " +
                 "CHANGES ACCESS, so it is two calls: the first changes NOTHING and returns who gains or loses leader access and a " +
                 "confirmToken. Show that to the person. If they agree, call again with the same arguments and the confirmToken, within " +
                 "10 minutes. A call that changes no unit role needs no confirmToken.")]
    public Task<CallToolResult> SetUnits(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        [Description("The full list of platoons, in order. An empty list deletes every unit.")] McpUnitPlatoon[] platoons,
        [Description("The confirmToken from the first call, when the call changes a unit role. Leave it out to get the preview.")] string? confirmToken = null,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            RequireWrite();
            var spec = (platoons ?? [])
                .Select(p => new SetUnitsPlatoon(p.Id, p.Name, p.IsCommandElement,
                    (p.Squads ?? []).Select(s => new SetUnitsSquad(s.Id, s.Name, s.LeaderPlayerId)).ToList(), p.LeaderPlayerId))
                .ToList();
            var units = Service<HierarchyService>();

            List<HierarchyService.RoleChange> roleChanges = await units.PreviewSetUnitsRolesAsync(planId, spec, ct);
            if (roleChanges.Count > 0)
            {
                var args = new SetUnitsArgs(planId, platoons ?? []);
                if (string.IsNullOrWhiteSpace(confirmToken))
                    return await RoleConfirmPreviewAsync(SetUnitsTool, planId, args, roleChanges, ct);
                await Service<McpConfirm>().RedeemAsync(confirmToken, SetUnitsTool, planId, args, ct);
            }

            return await units.SetUnitsAsync(planId, spec, ct);
        });

    /// <summary>The preview for a call that changes unit roles: changes nothing, names who gains or loses leader access.</summary>
    private async Task<object> RoleConfirmPreviewAsync(string tool, Guid planId, object args, List<HierarchyService.RoleChange> changes, CancellationToken ct)
    {
        ConfirmTicket ticket = await Service<McpConfirm>().IssueAsync(tool, planId, args, ct);
        static string Label(HierarchyService.RoleChange c) => string.IsNullOrWhiteSpace(c.Callsign) ? c.Name : $"{c.Callsign} ({c.Name})";
        static bool Leads(string role) => role != nameof(UnitRole.Player);
        return new
        {
            status = "needsConfirm",
            applied = false,
            confirmToken = ticket.ConfirmToken,
            expiresAt = ticket.ExpiresAt,
            roleChanges = changes.Select(c => new
            {
                playerId = c.PlayerId,
                unit = c.Unit,
                player = Label(c),
                from = c.From,
                to = c.To,
                access = Leads(c.To) && !Leads(c.From) ? "gains leader access"
                    : !Leads(c.To) && Leads(c.From) ? "loses leader access"
                    : "keeps leader access, at a different level",
            }),
            message = "Nothing has changed yet. Leaders read leaders-only briefing, points and the overview, so this changes who can see them. " +
                      "Show the changes to the person, then call " + tool + " again with the same arguments and this confirmToken.",
        };
    }
}

internal sealed record MovePlayerArgs(Guid PlanId, Guid PlayerId, Guid? ToSquadId, Guid? ToPlatoonId, string? UnitRole);
internal sealed record SetUnitsArgs(Guid PlanId, McpUnitPlatoon[] Platoons);
