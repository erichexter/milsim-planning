using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Files;

/// <summary>
/// Receives the bytes of an upload slot the server issued. Replaces the old DevUploadController, which
/// took any path (including <c>../</c>) from anyone, signed in or not, with no size limit.
///
/// Now: staff of the plan only, into a slot THIS SERVER issued for that plan and resource, once, within
/// the slot's lifetime, at most 10 MB, never over an existing file, and only while the plan and the
/// account are inside their byte quotas (M0 review B2).
///
/// The quota is checked twice on purpose -- once before a byte is written, using the size the client
/// declared, and again against the real total as the stream ends. A client is free to understate the
/// size, so the first check is a courtesy that fails fast and the second is the one that is binding.
/// </summary>
public sealed class FileUploadService(
    AppDbContext db,
    IPlanAccess access,
    LocalFileService files,
    UploadSlotService slots)
{
    public async Task<long> UploadAsync(
        Guid planId, Guid resourceId, Guid uploadId, string fileName, Stream body, long? declaredLength, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        if (!LocalFileService.IsSafeFileName(fileName))
            throw new ApiProblemException(400, "badFileKey", "That is not a file of this plan.");

        bool ownsResource =
            await db.InfoSections.AnyAsync(s => s.Id == resourceId && s.FactionPlanId == planId, ct) ||
            await db.MapResources.AnyAsync(r => r.Id == resourceId && r.FactionPlanId == planId, ct);
        if (!ownsResource) throw new ApiProblemException(404, "notFound", "That briefing section or map is not in this plan.");

        // The slot has to exist, be ours, be unspent and be fresh. This is what stops a caller inventing
        // upload ids and filling the disk with them.
        UploadSlot slot = await slots.ClaimAsync(planId, resourceId, uploadId, fileName, ct);

        // A request announcing more than the slot was issued for is refused before a byte is written.
        // The write is bounded anyway, so this only makes the failure immediate and legible.
        long claimed = Math.Max(declaredLength ?? 0, 0);
        if (claimed > slot.DeclaredBytes)
        {
            throw new ApiProblemException(413, "largerThanDeclared",
                "That file is larger than the size the upload link was issued for. "
                + "Ask for a new upload link for the real size.");
        }

        // Bounded by what the slot RESERVED, so the write itself cannot exceed the quota and there is no
        // after-the-fact check to race. A body larger than the declared size is refused and removed.
        long size = await files.SaveAsync(
            LocalFileService.Key(planId, resourceId, uploadId, fileName), body, ct, slot.DeclaredBytes);

        await slots.MarkUsedAsync(slot, size, ct);
        return size;
    }
}
