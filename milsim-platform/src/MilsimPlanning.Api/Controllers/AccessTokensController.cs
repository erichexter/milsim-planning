using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Auth;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// Settings › API tokens (#1015). Session only: an API token gets 403 <c>interactiveOnly</c> on every
/// route here, from the route gate and again from <see cref="AccessTokenService"/>.
/// </summary>
[ApiController]
[Route("api/account/tokens")]
[Authorize]
public sealed class AccessTokensController(AccessTokenService tokens) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<AccessTokenDto>> List(CancellationToken ct) => tokens.ListAsync(ct);

    /// <summary>The reply carries the token once. It cannot be shown again.</summary>
    [HttpPost]
    public async Task<ActionResult<AccessTokenMade>> Create(CreateAccessTokenRequest body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await tokens.CreateAsync(body, ct));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct)
    {
        await tokens.RevokeAsync(id, ct);
        return NoContent();
    }
}
