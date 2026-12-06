using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Files;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Briefing;

/// <summary>
/// The side's briefing: info sections and their attachments (old ContentService, CONT-01..05). Staff edit,
/// anyone on the side reads. Every section and attachment is looked up inside the plan named by the
/// route. The old attachment download checked only that the attachment belonged to the section id it was
/// given, not that the section was in the event, so any member of one event could fetch another event's files.
/// </summary>
public sealed class ContentService(AppDbContext db, IPlanAccess access, IActivityLog activity, LocalFileService files, UploadSlotService slots)
{
    public const int MaxBodyLength = 100_000;

    public async Task<List<InfoSectionDto>> ListAsync(Guid planId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.Player, ct);
        List<InfoSection> sections = await db.InfoSections
            .AsNoTracking()
            .Where(s => s.FactionPlanId == planId)
            .Include(s => s.Attachments)
            .OrderBy(s => s.Order)
            .ToListAsync(ct);
        return sections.Select(ToDto).ToList();
    }

    public async Task<InfoSectionDto> CreateAsync(Guid planId, CreateInfoSectionRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        string title = Problems.Required(request.Title, "title", "a title", 200);
        string? body = Body(request.BodyMarkdown);

        int maxOrder = await db.InfoSections.Where(s => s.FactionPlanId == planId).MaxAsync(s => (int?)s.Order, ct) ?? -1;
        var section = new InfoSection { FactionPlanId = planId, Title = title, BodyMarkdown = body, Order = maxOrder + 1 };
        db.InfoSections.Add(section);
        activity.Record(planId, "briefing.sectionCreated", title);
        await db.SaveChangesAsync(ct);
        return ToDto(section);
    }

    public async Task UpdateAsync(Guid planId, Guid sectionId, UpdateInfoSectionRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        string title = Problems.Required(request.Title, "title", "a title", 200);
        InfoSection section = await SectionAsync(planId, sectionId, ct);
        section.Title = title;
        section.BodyMarkdown = Body(request.BodyMarkdown);
        activity.Record(planId, "briefing.sectionUpdated", title);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid planId, Guid sectionId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        InfoSection section = await SectionAsync(planId, sectionId, ct);

        // The keys BEFORE the rows go: deleting the section cascades its attachments, and after that
        // there is nothing left to tell us which files were theirs.
        List<string> keys = await db.InfoSectionAttachments
            .Where(a => a.InfoSectionId == sectionId)
            .Select(a => a.R2Key)
            .ToListAsync(ct);

        db.InfoSections.Remove(section);
        activity.Record(planId, "briefing.sectionDeleted", section.Title);
        await db.SaveChangesAsync(ct);

        // After the save, so ReleaseAsync sees the rows gone and can tell a key nothing references any
        // more from one a copied plan still points at.
        await slots.ReleaseAsync(keys, ct);
    }

    /// <summary>CONT-04: sets Order 0..N in the given order. Ids that are not sections of this plan are ignored.</summary>
    public async Task ReorderAsync(Guid planId, ReorderSectionsRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        List<Guid> ordered = request.OrderedIds ?? [];
        Dictionary<Guid, InfoSection> sections = await db.InfoSections.Where(s => s.FactionPlanId == planId).ToDictionaryAsync(s => s.Id, ct);
        int order = 0;
        foreach (Guid id in ordered.Distinct())
            if (sections.TryGetValue(id, out InfoSection? s)) s.Order = order++;
        activity.Record(planId, "briefing.reordered");
        await db.SaveChangesAsync(ct);
    }

    /// <summary>CONT-03: an upload slot for a file on this section (type and size checked).</summary>
    public async Task<UploadUrlResponse> GetUploadUrlAsync(Guid planId, Guid sectionId, UploadUrlRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        await SectionAsync(planId, sectionId, ct);
        // The slot is RECORDED, not just minted, so the PUT has something to be checked against and the
        // plan's byte quota has something to count (M0 review B2).
        return await slots.IssueAsync(planId, sectionId, request.FileName, request.ContentType, request.FileSizeBytes, ct);
    }

    /// <summary>
    /// CONT-03: records an uploaded file on the section. The key must be one made for this section of this
    /// plan, and the file must be there. The old confirm stored any key the client sent, so a commander
    /// could attach another event's file and then download it through their own event.
    /// </summary>
    public async Task<AttachmentDto> ConfirmAttachmentAsync(Guid planId, Guid sectionId, ConfirmAttachmentRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        await SectionAsync(planId, sectionId, ct);
        if (LocalFileService.ParseKey(request.R2Key) is not { } parsed || parsed.PlanId != planId || parsed.ResourceId != sectionId)
            throw Problems.Invalid("badFileKey", "That upload was not made for this briefing section.");
        LocalFileService.CheckType(request.ContentType);
        string friendlyName = Problems.Required(request.FriendlyName, "friendlyName", "a file name", 200);
        long size = files.SizeOf(request.R2Key!) ?? throw Problems.Invalid("notUploaded", "The file has not been uploaded yet.");
        if (await db.InfoSectionAttachments.AnyAsync(a => a.R2Key == request.R2Key, ct))
            throw new ApiProblemException(409, "alreadyConfirmed", "This upload is already attached.");

        var attachment = new InfoSectionAttachment
        {
            InfoSectionId = sectionId,
            R2Key = request.R2Key!,
            FriendlyName = friendlyName,
            ContentType = request.ContentType!.ToLowerInvariant(),
            FileSizeBytes = size,
        };
        db.InfoSectionAttachments.Add(attachment);
        activity.Record(planId, "briefing.attachmentAdded", friendlyName);
        await db.SaveChangesAsync(ct);
        return ToDto(attachment);
    }

    /// <summary>CONT-05: where to read an attachment. The URL needs the reader's own sign-in.</summary>
    public async Task<DownloadUrlResponse> GetDownloadUrlAsync(Guid planId, Guid sectionId, Guid attachmentId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.Player, ct);
        await AttachmentAsync(planId, sectionId, attachmentId, ct);
        return new DownloadUrlResponse($"{LocalFileService.PathBase}/api/plans/{planId:D}/info-sections/{sectionId:D}/attachments/{attachmentId:D}/file");
    }

    public async Task<StoredFile> OpenAttachmentAsync(Guid planId, Guid sectionId, Guid attachmentId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.Player, ct);
        InfoSectionAttachment a = await AttachmentAsync(planId, sectionId, attachmentId, ct);
        Stream stream = files.OpenRead(a.R2Key) ?? throw Problems.NotFound("file");
        return new StoredFile(stream, a.ContentType, a.FriendlyName);
    }

    private async Task<InfoSection> SectionAsync(Guid planId, Guid sectionId, CancellationToken ct) =>
        await db.InfoSections.FirstOrDefaultAsync(s => s.Id == sectionId && s.FactionPlanId == planId, ct)
        ?? throw Problems.NotFound("briefing section");

    private async Task<InfoSectionAttachment> AttachmentAsync(Guid planId, Guid sectionId, Guid attachmentId, CancellationToken ct) =>
        await db.InfoSectionAttachments.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.InfoSectionId == sectionId && a.Section.FactionPlanId == planId, ct)
        ?? throw Problems.NotFound("attachment");

    private static string? Body(string? markdown)
    {
        if (markdown is { Length: > MaxBodyLength })
            throw new ApiProblemException(400, "bodyTooLong", $"A section can be at most {MaxBodyLength:N0} characters.");
        return string.IsNullOrWhiteSpace(markdown) ? null : markdown;
    }

    private static AttachmentDto ToDto(InfoSectionAttachment a) => new(a.Id, a.InfoSectionId, a.FriendlyName, a.ContentType, a.FileSizeBytes);

    private static InfoSectionDto ToDto(InfoSection s) =>
        new(s.Id, s.FactionPlanId, s.Title, s.BodyMarkdown, s.Order, s.Attachments.Select(ToDto).ToList());
}
