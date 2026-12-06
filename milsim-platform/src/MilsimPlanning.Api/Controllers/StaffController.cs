using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Staff;

namespace MilsimPlanning.Api.Controllers;

public sealed record InviteRequest(string? Email);

/// <summary>Faction settings, Staff tab (#1010, board S03).</summary>
[ApiController]
[Route("api/plans/{planId:guid}/staff")]
[Authorize]
public sealed class StaffController(StaffService staff) : ControllerBase
{
    [HttpGet]
    public Task<StaffView> Get(Guid planId, CancellationToken ct) => staff.ViewAsync(planId, ct);

    /// <summary>Ask somebody to co-lead. The reply carries the link token once.</summary>
    [HttpPost("invites")]
    public Task<InviteMade> Invite(Guid planId, [FromBody] InviteRequest body, CancellationToken ct) =>
        staff.InviteAsync(planId, body?.Email, ct);

    [HttpDelete("invites/{inviteId:guid}")]
    public async Task<IActionResult> RevokeInvite(Guid planId, Guid inviteId, CancellationToken ct)
    {
        await staff.RevokeInviteAsync(planId, inviteId, ct);
        return NoContent();
    }

    [HttpDelete("{accountId:guid}")]
    public async Task<IActionResult> Remove(Guid planId, Guid accountId, CancellationToken ct)
    {
        await staff.RemoveAsync(planId, accountId, ct);
        return NoContent();
    }

    // ── Taking a side over when the leader goes quiet (#1011) ─────────────────────────────────

    [HttpGet("takeover")]
    public Task<TakeoverView> Takeover(Guid planId, CancellationToken ct) => staff.TakeoverAsync(planId, ct);

    /// <summary>A co-leader asks. The owner is emailed and has 72 hours.</summary>
    [HttpPost("takeover")]
    public Task<TakeoverView> RequestTakeover(Guid planId, CancellationToken ct) =>
        staff.RequestTakeoverAsync(planId, ct);

    /// <summary>The owner says no. Owner only: it is their side to keep.</summary>
    [HttpPost("takeover/decline")]
    public Task<TakeoverView> DeclineTakeover(Guid planId, CancellationToken ct) =>
        staff.DeclineTakeoverAsync(planId, ct);

    /// <summary>The co-leader changes their mind.</summary>
    [HttpDelete("takeover")]
    public Task<TakeoverView> WithdrawTakeover(Guid planId, CancellationToken ct) =>
        staff.WithdrawTakeoverAsync(planId, ct);

    /// <summary>Hand the side over. Owner only, as S03 says.</summary>
    [HttpPost("{accountId:guid}/ownership")]
    public async Task<IActionResult> Transfer(Guid planId, Guid accountId, CancellationToken ct)
    {
        await staff.TransferOwnershipAsync(planId, accountId, ct);
        return NoContent();
    }
}

/// <summary>
/// The co-leader invitation page, A05.
///
/// <para>Not under <c>api/plans/{planId}</c>: the person reading it is not on the side and has no
/// access to it. The token names the invitation.</para>
/// </summary>
[ApiController]
[Route("api/staff-invites")]
public sealed class StaffInviteController(StaffService staff) : ControllerBase
{
    /// <summary>What A05 shows. Open to whoever holds the link, signed in or not.</summary>
    [HttpGet("{token}")]
    [AllowAnonymous]
    public Task<InvitePageView> Page(string token, CancellationToken ct) => staff.InvitePageAsync(token, ct);

    /// <summary>Accept. The #990 gate runs inside the service, and the address must match.</summary>
    [HttpPost("{token}/accept")]
    [Authorize]
    public Task<AcceptOutcome> Accept(string token, CancellationToken ct) => staff.AcceptAsync(token, ct);

    [HttpPost("{token}/decline")]
    [Authorize]
    public Task<AcceptOutcome> Decline(string token, CancellationToken ct) => staff.DeclineAsync(token, ct);
}
