using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// The caller's Tracking send token for one plan (#1049). Staff only (owner or co-leader), session only,
/// and always the CALLER's own: there is no way to read, make or revoke somebody else's. No answer
/// here carries the token; it is read back by the send job on the server and by nobody else.
/// </summary>
[ApiController]
[Route("api/plans/{planId:guid}/send/token")]
[Authorize]
public sealed class SendTokenController(SenderTokenService tokens) : ControllerBase
{
    [HttpGet]
    public Task<SenderTokenStatus> Status(Guid planId, CancellationToken ct) => tokens.StatusAsync(planId, ct);

    /// <summary>Makes the token if there is none. 201 when it made one, 200 when it was already there.</summary>
    [HttpPost]
    public async Task<IActionResult> Make(Guid planId, CancellationToken ct)
    {
        SenderTokenStatus before = await tokens.StatusAsync(planId, ct);
        SenderTokenStatus after = await tokens.EnsureAsync(planId, ct);
        return before.State == "ready" ? Ok(after) : StatusCode(StatusCodes.Status201Created, after);
    }

    [HttpDelete]
    public async Task<SenderTokenStatus> Revoke(Guid planId, CancellationToken ct) => await tokens.RevokeMineAsync(planId, ct);
}
