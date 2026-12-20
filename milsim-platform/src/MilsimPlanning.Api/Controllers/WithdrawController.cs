using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Controllers;

/// <summary>The Danger zone (#1068, board S04): withdraw a side from Tracking, or delete a plan.</summary>
[ApiController]
[Route("api/plans/{planId:guid}")]
[Authorize]
public sealed class WithdrawController(WithdrawService withdraw) : ControllerBase
{
    /// <summary>What the Danger zone shows. Co-leaders and above.</summary>
    [HttpGet("withdraw")]
    public Task<WithdrawView> View(Guid planId, CancellationToken ct) => withdraw.ViewAsync(planId, ct);

    /// <summary>Ends the side's game in Tracking. Cannot be undone. Needs the side's name typed in <c>confirmName</c>.</summary>
    [HttpPost("withdraw")]
    public Task<WithdrawResult> Withdraw(Guid planId, WithdrawRequest body, CancellationToken ct) => withdraw.WithdrawAsync(planId, body, ct);

    /// <summary>Keeps an ended plan for another 12 months (#1128). The owner only.</summary>
    [HttpPost("keep")]
    public Task<KeepResult> Keep(Guid planId, CancellationToken ct) => withdraw.KeepAsync(planId, ct);

    /// <summary>
    /// Deletes the plan and everything in it (#1126). The owner only. A side in Tracking is withdrawn first.
    /// Needs the side's name in <c>confirmName</c>.
    /// </summary>
    [HttpDelete("")]
    public async Task<IActionResult> Delete(Guid planId, [FromQuery] string? confirmName, CancellationToken ct)
    {
        await withdraw.DeleteAsync(planId, confirmName, ct);
        return NoContent();
    }
}
