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

    /// <summary>What the confirm token is bound to: the plan, the player and the target. A changed argument is refused.</summary>
    private sealed record MovePlayerArgs(Guid PlanId, Guid PlayerId, Guid? ToSquadId, Guid? ToPlatoonId);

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
                 "BLUFOR account is emailed that their squad changed. For such a move it is two calls: the first call changes " +
                 "NOTHING and returns a preview and a confirmToken. Show it to the person. If they agree, call again with " +
                 "exactly the same arguments and the confirmToken, within 10 minutes. A move that emails nobody needs no token. " +
                 "Returns the side's units after the move. Faction leader and co-leaders only; needs a token with write access.")]
    public Task<CallToolResult> MovePlayer(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        [Description("The player's id, from get_units.")] Guid playerId,
        [Description("The squad to move the player into. Give this or toPlatoonId, not both.")] Guid? toSquadId = null,
        [Description("The platoon whose HQ to move the player into. Give this or toSquadId, not both.")] Guid? toPlatoonId = null,
        [Description("The confirmToken from the first call. Leave it out to get the preview.")] string? confirmToken = null,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            RequireWrite();
            if (toSquadId is not null && toPlatoonId is not null)
                throw new ApiProblemException(400, "oneTarget", "Give a squad or a platoon HQ, not both.");

            var units = Service<HierarchyService>();
            var args = new MovePlayerArgs(planId, playerId, toSquadId, toPlatoonId);
            object? preview = null;

            if (!string.IsNullOrWhiteSpace(confirmToken))
                await Service<McpConfirm>().RedeemAsync(confirmToken, MovePlayerTool, planId, args, ct);
            else
            {
                MovePreview move = await units.PreviewMoveAsync(planId, playerId, toSquadId, toPlatoonId, ct);
                if (move.WillEmail)
                {
                    ConfirmTicket ticket = await Service<McpConfirm>().IssueAsync(MovePlayerTool, planId, args, ct);
                    preview = new
                    {
                        status = "needsConfirm",
                        moved = false,
                        confirmToken = ticket.ConfirmToken,
                        expiresAt = ticket.ExpiresAt,
                        player = move.Player,
                        from = move.From,
                        to = move.To,
                        willEmail = 1,
                        message = "Nothing is moved yet. Moving this player emails them that their squad changed. Show this to the person, then call move_player again with the same arguments and this confirmToken.",
                    };
                }
            }
            if (preview is not null) return preview;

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
                    (p.Squads ?? []).Select(s => new SetUnitsSquad(s.Id, s.Name)).ToList()))
                .ToList();
            return await Service<HierarchyService>().SetUnitsAsync(planId, spec, ct);
        });
}
