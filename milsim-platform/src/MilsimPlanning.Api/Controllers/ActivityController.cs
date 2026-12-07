using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Controllers;

/// <summary>The plan's activity, staff only (#1016): changes, and AI assistant calls "via AI assistant".</summary>
[ApiController]
[Route("api/plans/{planId:guid}/activity")]
[Authorize]
public sealed class ActivityController(ActivityService activity) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<ActivityEntry>> Get(Guid planId, [FromQuery] int? limit, CancellationToken ct) =>
        activity.RecentAsync(planId, limit, ct);
}
