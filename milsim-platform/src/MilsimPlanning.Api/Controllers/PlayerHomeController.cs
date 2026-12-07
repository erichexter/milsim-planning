using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Roster;

namespace MilsimPlanning.Api.Controllers;

/// <summary>The player home, boards P05 and P06 (#1037). Permissions in <see cref="PlayerHomeService"/>.</summary>
[ApiController]
[Route("api/plans/{planId:guid}")]
[Authorize]
public sealed class PlayerHomeController(PlayerHomeService home) : ControllerBase
{
    /// <summary>The caller's own assignment, squad, nets and news on this side.</summary>
    [HttpGet("my-home")]
    public Task<PlayerHome> Get(Guid planId, CancellationToken ct) => home.HomeAsync(planId, ct);

    /// <summary>"I can't come: give up my place." The place goes to the waitlist. Interactive sessions only.</summary>
    [HttpPost("give-up-place")]
    public async Task<IActionResult> GiveUp(Guid planId, CancellationToken ct)
    {
        await home.GiveUpPlaceAsync(planId, ct);
        return NoContent();
    }
}
