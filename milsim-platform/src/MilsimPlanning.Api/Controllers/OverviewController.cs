using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// The faction overview (E01/E02, #1009): the workspace home. Anyone on the side may read it; the
/// access check and the readiness rows live in <see cref="OverviewService"/>.
/// </summary>
[ApiController]
[Route("api/plans/{planId:guid}/overview")]
[Authorize]
public sealed class OverviewController(OverviewService overview) : ControllerBase
{
    [HttpGet]
    public Task<OverviewView> Get(Guid planId, CancellationToken ct) => overview.GetAsync(planId, ct);

    /// <summary>The shell for a plain player (#1245): facts and the reader's own role, none of the staff's numbers.</summary>
    [HttpGet("player")]
    public Task<OverviewView> GetPlayerShell(Guid planId, CancellationToken ct) => overview.GetPlayerShellAsync(planId, ct);
}
