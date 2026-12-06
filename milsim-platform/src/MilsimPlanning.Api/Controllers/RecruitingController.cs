using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Recruiting;

namespace MilsimPlanning.Api.Controllers;

public sealed record RecruitingSettingsRequest(int? Cap, bool? WaitlistWhenFull, bool? ApproveOffListJoins);

/// <summary>The Recruiting page for a side's staff (#1003, board E04).</summary>
[ApiController]
[Route("api/plans/{planId:guid}/recruiting")]
[Authorize]
public sealed class RecruitingController(RecruitingService recruiting) : ControllerBase
{
    [HttpGet]
    public Task<RecruitingView> Get(Guid planId, CancellationToken ct) => recruiting.ViewAsync(planId, ct);

    /// <summary>Make the link, or return the one that exists.</summary>
    [HttpPost("link")]
    public Task<RecruitingView> OpenLink(Guid planId, CancellationToken ct) => recruiting.OpenLinkAsync(planId, ct);

    [HttpDelete("link")]
    public Task<RecruitingView> CloseLink(Guid planId, CancellationToken ct) => recruiting.CloseLinkAsync(planId, ct);

    [HttpPatch("settings")]
    public Task<RecruitingView> Settings(Guid planId, [FromBody] RecruitingSettingsRequest body, CancellationToken ct) =>
        recruiting.UpdateSettingsAsync(planId, body.Cap, body.WaitlistWhenFull, body.ApproveOffListJoins, ct);

    [HttpPost("approvals/{rowId:guid}")]
    public async Task<IActionResult> Approve(Guid planId, Guid rowId, CancellationToken ct)
    {
        await recruiting.ApproveAsync(planId, rowId, ct);
        return NoContent();
    }

    [HttpDelete("approvals/{rowId:guid}")]
    public async Task<IActionResult> Decline(Guid planId, Guid rowId, CancellationToken ct)
    {
        await recruiting.DeclineAsync(planId, rowId, ct);
        return NoContent();
    }
}

/// <summary>
/// The join link itself (#1003).
///
/// <para>Not under <c>api/plans/{planId}</c>: whoever opened this link is not on the side and has
/// no access to it. The slug names the side, and the join page shows only what a stranger may
/// see.</para>
/// </summary>
[ApiController]
[Route("api/join")]
public sealed class JoinController(RecruitingService recruiting) : ControllerBase
{
    /// <summary>What the join page shows. Open to anyone: this is the page in the Facebook post.</summary>
    [HttpGet("{slug}")]
    [AllowAnonymous]
    public Task<JoinPageView> Page(string slug, CancellationToken ct) => recruiting.JoinPageAsync(slug, ct);

    /// <summary>Join. Signed in and confirmed, through the #990 gate inside the service.</summary>
    [HttpPost("{slug}")]
    [Authorize]
    public Task<JoinOutcome> Join(string slug, [FromBody] JoinRequest? body, CancellationToken ct) =>
        recruiting.JoinAsync(slug, body?.Name, body?.Callsign, ct);

    /// <summary>Take a place that is being held for you after a waitlist offer.</summary>
    [HttpPost("offers/{planId:guid}/accept")]
    [Authorize]
    public Task<JoinOutcome> AcceptOffer(Guid planId, CancellationToken ct) =>
        recruiting.AcceptOfferAsync(planId, ct);
}

public sealed record JoinRequest(string? Name, string? Callsign);
