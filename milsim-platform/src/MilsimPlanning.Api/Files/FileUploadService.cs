using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;

namespace MilsimPlanning.Api.Files;

/// <summary>
/// Receives the bytes of an upload slot made by <see cref="LocalFileService.NewUpload"/>. Replaces the old
/// DevUploadController, which took any path (including <c>../</c>) from anyone, signed in or not, with no
/// size limit. Now: staff of the plan only, into a briefing section or map resource of that same plan,
/// at most 10 MB, and never over an existing file.
/// </summary>
public sealed class FileUploadService(AppDbContext db, IPlanAccess access, LocalFileService files)
{
    public async Task<long> UploadAsync(Guid planId, Guid resourceId, Guid uploadId, string fileName, Stream body, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        if (!LocalFileService.IsSafeFileName(fileName))
            throw new ApiProblemException(400, "badFileKey", "That is not a file of this plan.");

        bool ownsResource =
            await db.InfoSections.AnyAsync(s => s.Id == resourceId && s.FactionPlanId == planId, ct) ||
            await db.MapResources.AnyAsync(r => r.Id == resourceId && r.FactionPlanId == planId, ct);
        if (!ownsResource) throw new ApiProblemException(404, "notFound", "That briefing section or map is not in this plan.");

        return await files.SaveAsync(LocalFileService.Key(planId, resourceId, uploadId, fileName), body, ct);
    }
}
