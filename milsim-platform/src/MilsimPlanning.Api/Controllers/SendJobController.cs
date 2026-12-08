using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// Start a send and read how it is going (#1051, board G04). Staff only, session only, and off unless
/// <c>Send:Enabled</c> is on. One send at a time for each plan.
/// </summary>
[ApiController]
[Route("api/plans/{planId:guid}/send")]
[Authorize]
public sealed class SendJobController(SendJobService sends, TrackingStatusService status, SendChangesService changes, SendUpdateService updates, GameDayService gameDay) : ControllerBase
{
    /// <summary>Starts the send and answers 202 with its first state. The work runs on the server.</summary>
    [HttpPost]
    public async Task<IActionResult> Start(Guid planId, StartSendRequest body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status202Accepted, await sends.StartAsync(planId, body, ct));

    /// <summary>Retries the part that did not arrive. Only the sender may: the send runs as them.</summary>
    [HttpPost("retry")]
    public async Task<IActionResult> Retry(Guid planId, CancellationToken ct) =>
        StatusCode(StatusCodes.Status202Accepted, await sends.RetryAsync(planId, ct));

    /// <summary>G02b "Change time" for a scheduled send.</summary>
    [HttpPut("schedule")]
    public async Task<IActionResult> ChangeTime(Guid planId, ChangeSendTimeRequest body, CancellationToken ct) =>
        Ok(await sends.ChangeTimeAsync(planId, body, ct));

    /// <summary>G02b "Cancel sending". A scheduled send, or a stopped send whose sender left the staff (faction leader only).</summary>
    [HttpDelete("schedule")]
    public async Task<IActionResult> Cancel(Guid planId, CancellationToken ct)
    {
        await sends.CancelScheduledAsync(planId, ct);
        return NoContent();
    }

    /// <summary>Drops a stopped update so the lock is free. The sender or the faction leader. Nothing is lost.</summary>
    [HttpDelete("update")]
    public async Task<IActionResult> DropUpdate(Guid planId, CancellationToken ct)
    {
        await sends.DropStoppedUpdateAsync(planId, ct);
        return NoContent();
    }

    /// <summary>G02b "Send now": starts a scheduled send at once. Only the sender.</summary>
    [HttpPost("schedule/send-now")]
    public async Task<IActionResult> SendNow(Guid planId, CancellationToken ct) =>
        StatusCode(StatusCodes.Status202Accepted, await sends.SendScheduledNowAsync(planId, ct));

    /// <summary>The new sender confirms a scheduled send that changed hands, with their own Tracking access.</summary>
    [HttpPost("schedule/confirm-sender")]
    public async Task<IActionResult> ConfirmSender(Guid planId, CancellationToken ct) =>
        Ok(await sends.ConfirmSenderAsync(planId, ct));
    /// <summary>Emails one player again: the same "your side is in Tracking" mail. One a minute for each player.</summary>
    [HttpPost("emails/{playerId:guid}/resend")]
    public async Task<IActionResult> ResendEmail(Guid planId, Guid playerId, CancellationToken ct) =>
        Ok(await sends.ResendEmailAsync(planId, playerId, ct));

    /// <summary>G03 (#1056): the side in Tracking, with only the counts Tracking really has. Co-leaders and above.</summary>
    [HttpGet("tracking")]
    public async Task<IActionResult> Tracking(Guid planId, CancellationToken ct) =>
        Ok(await status.StatusAsync(planId, ct));

    /// <summary>G05 (#1069): who checked in to Tracking. Game day only: before it the answer has no rows and no counts. Co-leaders and above.</summary>
    [HttpGet("game-day")]
    public async Task<IActionResult> GameDay(Guid planId, CancellationToken ct) =>
        Ok(await gameDay.ReadAsync(planId, ct));

    /// <summary>G06 (#1064): what changed since the last send, and who holds the send lock. Co-leaders and above. Reads no Tracking.</summary>
    [HttpGet("changes")]
    public async Task<IActionResult> Changes(Guid planId, CancellationToken ct) =>
        Ok(await changes.ChangesAsync(planId, ct));

    /// <summary>The live send, or the last one. 204 when the side has never been sent.</summary>
    [HttpGet]
    public async Task<IActionResult> Status(Guid planId, CancellationToken ct) =>
        await sends.StatusAsync(planId, ct) is { } view ? Ok(view) : NoContent();

    /// <summary>G06 (#1065): the moves Tracking holds back for a choice. Reads Tracking's roster. Co-leaders and above.</summary>
    [HttpGet("changes/review")]
    public async Task<IActionResult> Review(Guid planId, CancellationToken ct) =>
        Ok(await updates.ReviewAsync(planId, ct));

    /// <summary>G06 (#1065): sends the ticked changes to players. It is a send job, so it takes the send lock.</summary>
    [HttpPost("update")]
    public async Task<IActionResult> Update(Guid planId, StartUpdateRequest body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status202Accepted, await updates.StartAsync(planId, body, ct));
}
