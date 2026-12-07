using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Controllers;

/// <summary>The Danger zone (#1068, board S04): withdraw a side from Tracking, or delete an empty plan.</summary>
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

    /// <summary>Deletes a plan that was never sent and has no players. The owner only.</summary>
    [HttpDelete("")]
    public async Task<IActionResult> Delete(Guid planId, CancellationToken ct)
    {
        await withdraw.DeleteAsync(planId, ct);
        return NoContent();
    }
}
