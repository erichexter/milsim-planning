using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Controllers;

/// <summary>Copy from a past plan, board C06 (#1039). Permissions in <see cref="PlanCopyService"/>.</summary>
[ApiController]
[Route("api/plans")]
[Authorize]
public sealed class PlanCopyController(PlanCopyService copies) : ControllerBase
{
    /// <summary>The plans this account leads or helps lead, with what each part would bring.</summary>
    [HttpGet("copy-sources")]
    public Task<IReadOnlyList<CopySource>> Sources([FromQuery] Guid? exclude, CancellationToken ct) => copies.SourcesAsync(exclude, ct);

    /// <summary>Copies the chosen parts of a past plan into this one. Players are never copied.</summary>
    [HttpPost("{planId:guid}/copy-from")]
    public Task<CopyResult> CopyFrom(Guid planId, CopyFromRequest body, CancellationToken ct) => copies.CopyAsync(planId, body, ct);
}
