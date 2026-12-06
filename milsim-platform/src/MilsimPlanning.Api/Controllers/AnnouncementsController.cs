using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Announcements;

namespace MilsimPlanning.Api.Controllers;

/// <summary>Announcements by email (old notification blasts). Permissions in <see cref="AnnouncementService"/>.</summary>
[ApiController]
[Route("api/plans/{planId:guid}/announcements")]
[Authorize]
public sealed class AnnouncementsController(AnnouncementService announcements) : ControllerBase
{
    [HttpGet]
    public Task<List<AnnouncementDto>> List(Guid planId, CancellationToken ct) => announcements.ListAsync(planId, ct);

    /// <summary>Queues the emails and answers 202 at once; the log's recipient count fills in once they are sent.</summary>
    [HttpPost]
    public async Task<IActionResult> Send(Guid planId, SendAnnouncementRequest body, CancellationToken ct) =>
        Accepted(await announcements.SendAsync(planId, body, ct));
}
