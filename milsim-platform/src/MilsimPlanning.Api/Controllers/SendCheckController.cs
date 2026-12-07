using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// The send check and preview, board G01 (#1050). Staff only (the owner or a co-leader). The check is
/// <see cref="SendCheckService"/>, which My plans and the MCP tool <c>get_send_readiness</c> read too.
/// </summary>
[ApiController]
[Route("api/plans/{planId:guid}/send")]
[Authorize]
public sealed class SendCheckController(SendCheckService check) : ControllerBase
{
    /// <summary>What must be right, what to look at, what Tracking gets, and what stays in Planning.</summary>
    [HttpGet("check")]
    public Task<SendCheck> Check(Guid planId, CancellationToken ct) => check.CheckAsync(planId, ct);

    /// <summary>The Tracking games this sender owns, for "send into a game you own". Session only; asks Tracking.</summary>
    [HttpGet("games")]
    public async Task<object> Games(Guid planId, CancellationToken ct) => new { games = await check.OwnedGamesAsync(planId, ct) };

    /// <summary>What a send into this owned game does to its roster, before anything is sent. Session only.</summary>
    [HttpGet("games/{gameId:guid}/merge")]
    public Task<MergePreview> Merge(Guid planId, Guid gameId, CancellationToken ct) => check.MergePreviewAsync(planId, gameId, ct);
}
