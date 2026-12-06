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

        // The slot already reserved its declared size when it was issued, so nothing is re-reserved here.
        // What this catches is a request claiming MORE than the slot was issued for: refuse that before a
        // byte is written rather than after.
        long claimed = Math.Max(declaredLength ?? 0, 0);
        if (claimed > slot.DeclaredBytes)
            await slots.CheckRoomAsync(planId, claimed - slot.DeclaredBytes, ct);

        long size = await files.SaveAsync(LocalFileService.Key(planId, resourceId, uploadId, fileName), body, ct);

        try
        {
            // The binding check: what actually ARRIVED, against what the slot reserved. A client that
            // understated its size does not get past the quota, and the bytes are removed again rather
            // than kept. Only the excess is checked, because the declared size is already reserved.
            if (size > slot.DeclaredBytes)
                await slots.CheckRoomAsync(planId, size - slot.DeclaredBytes, ct);
        }
        catch
        {
            files.Delete(LocalFileService.Key(planId, resourceId, uploadId, fileName));
            throw;
        }

        await slots.MarkUsedAsync(slot, size, ct);
        return size;
    }
}
