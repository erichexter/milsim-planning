using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Briefing;
using MilsimPlanning.Api.Files;

namespace MilsimPlanning.Api.Controllers;

/// <summary>The briefing (info sections and attachments). Permissions in <see cref="ContentService"/>.</summary>
[ApiController]
[Route("api/plans/{planId:guid}/info-sections")]
[Authorize]
public sealed class InfoSectionsController(ContentService content) : ControllerBase
{
    /// <summary>
    /// The editor list. With <c>?view=published</c> it is the reader view: the published snapshot for every
    /// role, staff included, and no draft. Handouts and the reading page use that one.
    /// </summary>
    [HttpGet]
    public Task<List<InfoSectionDto>> List(Guid planId, [FromQuery] string? view, CancellationToken ct) =>
        content.ListAsync(planId, string.Equals(view, "published", StringComparison.OrdinalIgnoreCase), ct);

    /// <summary>B02: when the caller last opened the briefing (their own row). Declared before the {sectionId} routes.</summary>
    [HttpGet("visit")]
    public Task<BriefingVisitDto> Visit(Guid planId, CancellationToken ct) => content.GetVisitAsync(planId, ct);

    /// <summary>B02: the caller has read the briefing now. The page calls it after it has drawn the markers.</summary>
    [HttpPost("visit")]
    public Task<BriefingVisitDto> MarkSeen(Guid planId, CancellationToken ct) => content.MarkSeenAsync(planId, ct);

    [HttpPost]
    public async Task<IActionResult> Create(Guid planId, CreateInfoSectionRequest body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await content.CreateAsync(planId, body, ct));

    [HttpPut("{sectionId:guid}")]
    public async Task<IActionResult> Update(Guid planId, Guid sectionId, UpdateInfoSectionRequest body, CancellationToken ct)
    {
        await content.UpdateAsync(planId, sectionId, body, ct);
        return NoContent();
    }

    /// <summary>B01 "Add the outline" (X02): the five starter sections, into an empty briefing only.</summary>
    [HttpPost("outline")]
    public async Task<IActionResult> AddOutline(Guid planId, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await content.AddOutlineAsync(planId, ct));

    /// <summary>Publish the draft: readers get this version from now on.</summary>
    [HttpPost("{sectionId:guid}/publish")]
    public Task<InfoSectionDto> Publish(Guid planId, Guid sectionId, CancellationToken ct) => content.PublishAsync(planId, sectionId, ct);

    /// <summary>Take (or refresh) the section's edit lock. 409 when another editor holds it.</summary>
    [HttpPost("{sectionId:guid}/lock")]
    public Task<SectionLockDto> Lock(Guid planId, Guid sectionId, CancellationToken ct) => content.AcquireLockAsync(planId, sectionId, ct);

    [HttpDelete("{sectionId:guid}/lock")]
    public async Task<IActionResult> Unlock(Guid planId, Guid sectionId, CancellationToken ct)
    {
        await content.ReleaseLockAsync(planId, sectionId, ct);
        return NoContent();
    }

    [HttpDelete("{sectionId:guid}")]
    public async Task<IActionResult> Delete(Guid planId, Guid sectionId, CancellationToken ct)
    {
        await content.DeleteAsync(planId, sectionId, ct);
        return NoContent();
    }

    [HttpPatch("reorder")]
    public async Task<IActionResult> Reorder(Guid planId, ReorderSectionsRequest body, CancellationToken ct)
    {
        await content.ReorderAsync(planId, body, ct);
        return NoContent();
    }

    [HttpPost("{sectionId:guid}/attachments/upload-url")]
    public Task<UploadUrlResponse> UploadUrl(Guid planId, Guid sectionId, UploadUrlRequest body, CancellationToken ct) =>
        content.GetUploadUrlAsync(planId, sectionId, body, ct);

    [HttpPost("{sectionId:guid}/attachments/confirm")]
    public async Task<IActionResult> Confirm(Guid planId, Guid sectionId, ConfirmAttachmentRequest body, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await content.ConfirmAttachmentAsync(planId, sectionId, body, ct));

    [HttpDelete("{sectionId:guid}/attachments/{attachmentId:guid}")]
    public async Task<IActionResult> DeleteAttachment(Guid planId, Guid sectionId, Guid attachmentId, CancellationToken ct)
    {
        await content.DeleteAttachmentAsync(planId, sectionId, attachmentId, ct);
        return NoContent();
    }

    [HttpGet("{sectionId:guid}/attachments/{attachmentId:guid}/download-url")]
    public Task<DownloadUrlResponse> DownloadUrl(Guid planId, Guid sectionId, Guid attachmentId, CancellationToken ct) =>
        content.GetDownloadUrlAsync(planId, sectionId, attachmentId, ct);

    [HttpGet("{sectionId:guid}/attachments/{attachmentId:guid}/file")]
    public async Task<IActionResult> Download(Guid planId, Guid sectionId, Guid attachmentId, CancellationToken ct) =>
        FileResults.Send(this, await content.OpenAttachmentAsync(planId, sectionId, attachmentId, ct));
}

/// <summary>Streams a stored file: images inline (for the briefing view), everything else as a download.</summary>
internal static class FileResults
{
    public static IActionResult Send(ControllerBase c, StoredFile file) =>
        file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            ? c.File(file.Content, file.ContentType, enableRangeProcessing: true)
            : c.File(file.Content, file.ContentType, file.FileName, enableRangeProcessing: true);
}
