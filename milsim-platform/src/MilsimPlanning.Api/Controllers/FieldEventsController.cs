using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Fields;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// The event page, K02 (#1089, path B). Access is checked in <see cref="FieldEventPageService"/>: a
/// co-leader of every side, and the owner of every side for "Send both".
/// </summary>
[ApiController]
[Route("api/field-events/{eventId:guid}")]
[Authorize]
public sealed class FieldEventsController(FieldEventPageService events, SignUpService signUps) : ControllerBase
{
    [HttpGet]
    public Task<FieldEventPage> Get(Guid eventId, CancellationToken ct) => events.ViewAsync(eventId, ct);

    /// <summary>Two sides of about the same size, squads of eight, friends together. Sends nothing.</summary>
    [HttpPost("balance")]
    public Task<BalanceDone> Balance(Guid eventId, CancellationToken ct) => events.BalanceAsync(eventId, ct);

    /// <summary>A walk-up: to the friend they named, else to the smaller side.</summary>
    [HttpPost("walk-ups")]
    public async Task<ActionResult<WalkUpPlaced>> AddWalkUp(Guid eventId, NewWalkUp body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await events.AddWalkUpAsync(eventId, body, ct));

    /// <summary>One Tracking game per side, both owned by the organizer.</summary>
    [HttpPost("send")]
    public async Task<ActionResult<IReadOnlyList<SideSendStarted>>> SendBoth(Guid eventId, SendBothRequest body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status202Accepted, await events.SendBothAsync(eventId, body, ct));

    /// <summary>K03: open the sign-up page, and email last year's players when K01's box was ticked. Owner of every side.</summary>
    [HttpPost("publish-sign-up")]
    public Task<SignUpPublished> PublishSignUp(Guid eventId, CancellationToken ct) => signUps.PublishAsync(eventId, ct);
}
