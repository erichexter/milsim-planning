using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Import;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// Taking a place on a roster with a claim link (#1000).
///
/// <para>Not under <c>api/plans/{planId}</c>, because the person claiming is not on the plan yet and
/// has no access to it. The token names the place, and the plan comes back in the reply.</para>
/// </summary>
[ApiController]
[Route("api/claims")]
[Authorize]
public sealed class ClaimController(ClaimService claims) : ControllerBase
{
    /// <summary>
    /// Claim the place that this token opens. The #990 gate runs first, inside the service.
    /// </summary>
    [HttpPost("{token}")]
    public async Task<ClaimOutcome> Claim(string token, CancellationToken ct) =>
        await claims.ClaimAsync(token, ct);
}
