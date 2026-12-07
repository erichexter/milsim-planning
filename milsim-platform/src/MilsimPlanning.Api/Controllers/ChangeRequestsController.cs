using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.ChangeRequests;

namespace MilsimPlanning.Api.Controllers;

/// <summary>Roster change requests and decisions. Permissions in <see cref="RosterChangeRequestService"/>.</summary>
[ApiController]
[Route("api/plans/{planId:guid}")]
[Authorize]
public sealed class ChangeRequestsController(RosterChangeRequestService requests) : ControllerBase
{
    [HttpPost("change-requests")]
    public async Task<IActionResult> Submit(Guid planId, SubmitChangeRequest body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await requests.SubmitAsync(planId, body, ct));

    /// <summary>My newest request; 204 when I have none.</summary>
    [HttpGet("change-requests/mine")]
    public async Task<IActionResult> Mine(Guid planId, CancellationToken ct) =>
        await requests.GetMineAsync(planId, ct) is { } mine ? Ok(mine) : NoContent();

    [HttpDelete("change-requests/{id:guid}")]
    public async Task<IActionResult> Cancel(Guid planId, Guid id, CancellationToken ct)
    {
        await requests.CancelAsync(planId, id, ct);
        return NoContent();
    }

    /// <summary>R05: waiting, approved and denied. Staff decide; platoon and squad leaders see their own unit's.</summary>
    [HttpGet("change-requests/board")]
    public Task<ChangeRequestBoard> Board(Guid planId, CancellationToken ct) => requests.BoardAsync(planId, ct);

    [HttpGet("change-requests")]
    public Task<List<PendingChangeRequestDto>> Pending(Guid planId, CancellationToken ct) => requests.ListPendingAsync(planId, ct);

    [HttpPost("change-requests/{id:guid}/approve")]
    public async Task<IActionResult> Approve(Guid planId, Guid id, ApproveChangeRequest body, CancellationToken ct)
    {
        await requests.ApproveAsync(planId, id, body, ct);
        return NoContent();
    }

    [HttpPost("change-requests/{id:guid}/deny")]
    public async Task<IActionResult> Deny(Guid planId, Guid id, DenyChangeRequest body, CancellationToken ct)
    {
        await requests.DenyAsync(planId, id, body, ct);
        return NoContent();
    }

    [HttpPost("change-decisions")]
    public async Task<IActionResult> QueueDecision(Guid planId, QueueRosterDecisionRequest body, CancellationToken ct)
    {
        await requests.QueueDecisionEmailAsync(planId, body, ct);
        return Accepted(new { queued = true });
    }
}
