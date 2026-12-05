using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Units;

namespace MilsimPlanning.Api.Controllers;

/// <summary>Units (platoons, squads) and player placement. Permissions in <see cref="HierarchyService"/>.</summary>
[ApiController]
[Route("api/plans/{planId:guid}")]
[Authorize]
public sealed class UnitsController(HierarchyService units) : ControllerBase
{
    /// <summary>The side's units and who is in them (HIER-06). Anyone on the side.</summary>
    [HttpGet("units")]
    public Task<RosterHierarchyDto> Units(Guid planId, CancellationToken ct) => units.GetRosterHierarchyAsync(planId, ct);

    /// <summary>My platoon, squad and callsign.</summary>
    [HttpGet("my-assignment")]
    public Task<MyAssignmentDto> MyAssignment(Guid planId, CancellationToken ct) => units.GetMyAssignmentAsync(planId, ct);

    [HttpPost("platoons")]
    public async Task<IActionResult> CreatePlatoon(Guid planId, CreatePlatoonRequest body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await units.CreatePlatoonAsync(planId, body, ct));

    [HttpPost("platoons/{platoonId:guid}/squads")]
    public async Task<IActionResult> CreateSquad(Guid planId, Guid platoonId, CreateSquadRequest body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await units.CreateSquadAsync(planId, platoonId, body, ct));

    [HttpPatch("players/{playerId:guid}/role")]
    public async Task<IActionResult> SetRole(Guid planId, Guid playerId, SetPlayerRoleRequest body, CancellationToken ct)
    {
        await units.SetPlayerRoleAsync(planId, playerId, body, ct);
        return NoContent();
    }

    [HttpPut("players/{playerId:guid}/squad")]
    public async Task<IActionResult> AssignSquad(Guid planId, Guid playerId, AssignSquadRequest body, CancellationToken ct)
    {
        await units.AssignSquadAsync(planId, playerId, body.SquadId, ct);
        return NoContent();
    }

    [HttpPut("players/{playerId:guid}/platoon")]
    public async Task<IActionResult> AssignPlatoon(Guid planId, Guid playerId, SetPlayerPlatoonRequest body, CancellationToken ct)
    {
        await units.AssignToPlatoonAsync(planId, playerId, body.PlatoonId, ct);
        return NoContent();
    }

    [HttpPost("players/bulk-assign")]
    public async Task<IActionResult> BulkAssign(Guid planId, BulkAssignRequest body, CancellationToken ct) =>
        Ok(new { moved = await units.BulkAssignAsync(planId, body, ct) });
}
