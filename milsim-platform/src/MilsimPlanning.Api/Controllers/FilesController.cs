using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Files;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// The target of an upload URL (<see cref="UploadUrlResponse.PresignedPutUrl"/>). The browser PUTs the raw
/// file here with its bearer token, then confirms the key on the briefing or map route. Files are read
/// back through those routes (by attachment or map id), never by key.
/// </summary>
[ApiController]
[Route("api/plans/{planId:guid}/files")]
[Authorize]
public sealed class FilesController(FileUploadService uploads) : ControllerBase
{
    [HttpPut("{resourceId:guid}/{uploadId:guid}/{fileName}")]
    [RequestSizeLimit(LocalFileService.MaxFileBytes + 64 * 1024)]
    public async Task<IActionResult> Upload(Guid planId, Guid resourceId, Guid uploadId, string fileName, CancellationToken ct)
    {
        // Content-Length is the client's claim, and the service treats it as such: it is used only to
        // refuse an upload that obviously will not fit, before any bytes are written.
        long size = await uploads.UploadAsync(
            planId, resourceId, uploadId, fileName, Request.Body, Request.ContentLength, ct);
        return Ok(new { size });
    }
}
