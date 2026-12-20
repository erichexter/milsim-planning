using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Briefing;
using MilsimPlanning.Api.Files;
using MilsimPlanning.Api.Maps;

namespace MilsimPlanning.Api.Controllers;

/// <summary>Map links and files. Permissions in <see cref="MapResourceService"/>.</summary>
[ApiController]
[Route("api/plans/{planId:guid}/map-resources")]
[Authorize]
public sealed class MapResourcesController(MapResourceService maps) : ControllerBase
{
    [HttpGet]
    public Task<List<MapResourceDto>> List(Guid planId, CancellationToken ct) => maps.ListAsync(planId, ct);

    [HttpPost("external")]
    public async Task<IActionResult> CreateExternal(Guid planId, CreateExternalMapLinkRequest body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await maps.CreateExternalLinkAsync(planId, body, ct));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid planId, Guid id, CancellationToken ct)
    {
        await maps.DeleteAsync(planId, id, ct);
        return NoContent();
    }

    /// <summary>Leaders only, or the whole side (MP1, #1248).</summary>
    [HttpPut("{id:guid}/audience")]
    public Task<MapResourceDto> Audience(Guid planId, Guid id, MapResourceAudienceRequest body, CancellationToken ct) =>
        maps.SetAudienceAsync(planId, id, body, ct);

    /// <summary>POST, not GET as before: it creates the resource row, and a GET would let a read-only API token write.</summary>
    [HttpPost("{id:guid}/upload-url")]
    public Task<UploadUrlResponse> UploadUrl(Guid planId, Guid id, CreateMapFileRequest body, CancellationToken ct) =>
        maps.GetUploadUrlAsync(planId, id, body, ct);

    [HttpPost("{id:guid}/confirm")]
    public async Task<IActionResult> Confirm(Guid planId, Guid id, ConfirmMapFileRequest body, CancellationToken ct)
    {
        await maps.ConfirmFileUploadAsync(planId, id, body, ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/download-url")]
    public Task<DownloadUrlResponse> DownloadUrl(Guid planId, Guid id, CancellationToken ct) => maps.GetDownloadUrlAsync(planId, id, ct);

    [HttpGet("{id:guid}/file")]
    public async Task<IActionResult> Download(Guid planId, Guid id, CancellationToken ct) =>
        FileResults.Send(this, await maps.OpenFileAsync(planId, id, ct));
}
