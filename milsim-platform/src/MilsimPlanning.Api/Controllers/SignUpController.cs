using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Fields;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// The sign-up page, K03 (#1090, path B). Not under <c>api/field-events</c>: whoever opens this page is not on
/// the event and has no role on it. The page itself is open to anyone once sign-up is published; signing up
/// needs a confirmed email, checked in <see cref="SignUpService"/>.
/// </summary>
[ApiController]
[Route("api/sign-up/{eventId:guid}")]
public sealed class SignUpController(SignUpService signUps) : ControllerBase
{
    /// <summary>What the sign-up page shows. Open to anyone: this is the link the field shares.</summary>
    [HttpGet]
    [AllowAnonymous]
    public Task<SignUpPageView> Page(Guid eventId, CancellationToken ct) => signUps.PageAsync(eventId, ct);

    /// <summary>Whether the person asking is signed up already. About them only.</summary>
    [HttpGet("me")]
    [Authorize]
    public Task<MySignUp> Mine(Guid eventId, CancellationToken ct) => signUps.MineAsync(eventId, ct);

    /// <summary>Sign up. The field picks the side.</summary>
    [HttpPost]
    [Authorize]
    public Task<SignUpDone> SignUp(Guid eventId, SignUpRequest body, CancellationToken ct) => signUps.SignUpAsync(eventId, body, ct);
}
