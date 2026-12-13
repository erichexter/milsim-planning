using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Import;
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

    /// <summary>C03b: every place to claim on this side, with who has claimed what.</summary>
    [HttpGet("places")]
    public Task<PlacesView> Places(Guid planId, CancellationToken ct) => recruiting.PlacesAsync(planId, ct);

    /// <summary>"Not him": the claimer is not the person on the leader's list.</summary>
    [HttpDelete("places/{placeId:guid}/claim")]
    public async Task<IActionResult> ReopenPlace(Guid planId, Guid placeId, CancellationToken ct)
    {
        await recruiting.ReopenPlaceAsync(planId, placeId, ct);
        return NoContent();
    }

    /// <summary>A new claim link for one open place. The old link stops working. Shown once.</summary>
    [HttpPost("places/{placeId:guid}/link")]
    public Task<ClaimLink> NewPlaceLink(Guid planId, Guid placeId, CancellationToken ct) =>
        recruiting.NewPlaceLinkAsync(planId, placeId, ct);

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
public sealed class JoinController(RecruitingService recruiting, ClaimService claims) : ControllerBase
{
    /// <summary>What the join page shows. Open to anyone: this is the page in the Facebook post.</summary>
    [HttpGet("{slug}")]
    [AllowAnonymous]
    public Task<JoinPageView> Page(string slug, CancellationToken ct) => recruiting.JoinPageAsync(slug, ct);

    /// <summary>
    /// The open places on this side, by name only. Signed in and confirmed (M7): these are the
    /// names of players a leader pasted in, so a link in a public group must not show them to a
    /// stranger. The check is inside the service, through the #990 gate.
    /// </summary>
    [HttpGet("{slug}/places")]
    [Authorize]
    public Task<IReadOnlyList<OpenPlace>> Places(string slug, CancellationToken ct) =>
        claims.OpenPlacesAsync(slug, ct);

    /// <summary>Pick your own name off the list. Waits for a leader.</summary>
    [HttpPost("{slug}/places/{placeId:guid}/claim")]
    [Authorize]
    public Task<ClaimOutcome> ClaimByName(string slug, Guid placeId, [FromBody] ClaimByNameRequest? body, CancellationToken ct) =>
        claims.ClaimByNameAsync(slug, placeId, body?.Callsign, ct);

    /// <summary>Where the person asking stands with this side (#1006). About them only.</summary>
    [HttpGet("{slug}/me")]
    [Authorize]
    public Task<MyJoinState> MyState(string slug, CancellationToken ct) => recruiting.MyStateAsync(slug, ct);

    /// <summary>Join. Signed in and confirmed, through the #990 gate inside the service.</summary>
    [HttpPost("{slug}")]
    [Authorize]
    public Task<JoinOutcome> Join(string slug, [FromBody] JoinRequest? body, CancellationToken ct) =>
        recruiting.JoinAsync(slug, body?.Name, body?.Callsign, body?.Team, ct);

    /// <summary>Take a place that is being held for you after a waitlist offer.</summary>
    /// <summary>"No thanks" on an offer, or "Leave the waitlist" (#1006).</summary>
    [HttpPost("offers/{planId:guid}/leave")]
    [Authorize]
    public async Task<IActionResult> Leave(Guid planId, CancellationToken ct)
    {
        await recruiting.LeaveAsync(planId, ct);
        return NoContent();
    }

    [HttpPost("offers/{planId:guid}/accept")]
    [Authorize]
    public Task<JoinOutcome> AcceptOffer(Guid planId, CancellationToken ct) =>
        recruiting.AcceptOfferAsync(planId, ct);
}

/// <summary>P01's form. Team is optional; the form always sent it, and the API dropped it until #1382.</summary>
public sealed record JoinRequest(string? Name, string? Callsign, string? Team = null);

public sealed record ClaimByNameRequest(string? Callsign);
