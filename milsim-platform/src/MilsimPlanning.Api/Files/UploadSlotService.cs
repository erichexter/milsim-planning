using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Files;

/// <summary>
/// Issues and redeems upload slots, and enforces the byte quotas (M0 review B2).
///
/// The point of a stored slot is that the server, not the caller, decides which upload ids exist. Before
/// this the PUT route accepted any GUID, so quotas would have been unenforceable even if they had
/// existed: there was nothing to count.
///
/// Quotas are checked when the slot is ISSUED and again as the bytes are written, because the gap between
/// the two is where a caller could otherwise ask for a thousand slots at once and then fill them.
/// </summary>
public sealed class UploadSlotService(
    AppDbContext db,
    ICurrentUser me,
    LocalFileService files,
    TimeProvider clock,
    IOptions<UploadQuotaOptions> options)
{
    private UploadQuotaOptions Limits => options.Value;

    /// <summary>
    /// Records a slot and returns the upload URL for it. The caller has already been checked for the right
    /// to write to this plan.
    /// </summary>
    public async Task<UploadUrlResponse> IssueAsync(
        Guid planId, Guid resourceId, string? fileName, string? contentType, long declaredBytes, CancellationToken ct)
    {
        UploadUrlResponse slotUrl = files.NewUpload(planId, resourceId, fileName, contentType, declaredBytes);

        // Count what this plan and this account already hold, and refuse before handing out a slot that
        // could not legally be filled.
        await RequireRoomAsync(planId, Math.Max(declaredBytes, 0), ct);

        db.UploadSlots.Add(new UploadSlot
        {
            Id = slotUrl.UploadId,
            FactionPlanId = planId,
            ResourceId = resourceId,
            IssuedToAccountId = me.AccountId,
            FileName = LocalFileService.SafeFileName(fileName),
            ContentType = contentType ?? "",
            DeclaredBytes = Math.Max(declaredBytes, 0),
            IssuedAt = clock.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);

        return slotUrl;
    }

    /// <summary>
    /// Finds the slot a PUT is for, refusing anything the server did not issue, has already been filled,
    /// or has gone stale. Returns the slot so the caller can mark it used once the bytes are down.
    /// </summary>
    public async Task<UploadSlot> ClaimAsync(
        Guid planId, Guid resourceId, Guid uploadId, string fileName, CancellationToken ct)
    {
        UploadSlot? slot = await db.UploadSlots.FirstOrDefaultAsync(u => u.Id == uploadId, ct);

        // One message for "never existed", "not yours" and "wrong resource": a caller probing for slots
        // learns nothing from the answer.
        if (slot is null || slot.FactionPlanId != planId || slot.ResourceId != resourceId
            || !string.Equals(slot.FileName, fileName, StringComparison.Ordinal))
        {
            throw new ApiProblemException(404, "noSuchUploadSlot",
                "That upload link is not one we issued. Ask for a new upload URL.");
        }

        if (slot.UsedAt is not null)
        {
            throw new ApiProblemException(409, "uploadSlotUsed",
                "This upload link has already been used. Ask for a new upload URL.");
        }

        DateTimeOffset now = clock.GetUtcNow();
        if (now - slot.IssuedAt > TimeSpan.FromMinutes(Limits.SlotLifetimeMinutes))
        {
            throw new ApiProblemException(410, "uploadSlotExpired",
                "That upload link has expired. Ask for a new upload URL.");
        }

        return slot;
    }

    /// <summary>Records that the bytes arrived, so the slot cannot be filled twice and the size counts.</summary>
    public async Task MarkUsedAsync(UploadSlot slot, long bytes, CancellationToken ct)
    {
        slot.UsedAt = clock.GetUtcNow();
        slot.Bytes = bytes;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Refuses the write when the plan or the account has no room left for <paramref name="wanted"/> more
    /// bytes. Pending slots count: otherwise a caller asks for a thousand slots and the quota only
    /// notices as the last one lands.
    /// </summary>
    public async Task RequireRoomAsync(Guid planId, long wanted, CancellationToken ct)
    {
        DateTimeOffset cutoff = clock.GetUtcNow().AddMinutes(-Limits.SlotLifetimeMinutes);

        long planBytes = await UsedBytesAsync(db.UploadSlots.Where(u => u.FactionPlanId == planId), cutoff, ct);
        if (planBytes + wanted > Limits.MaxBytesPerPlan)
        {
            throw new ApiProblemException(413, "planStorageFull",
                $"This plan has used its {Mb(Limits.MaxBytesPerPlan)} of file space. "
                + "Remove a briefing attachment or a map file and try again.");
        }

        Guid accountId = me.AccountId;
        long accountBytes = await UsedBytesAsync(db.UploadSlots.Where(u => u.IssuedToAccountId == accountId), cutoff, ct);
        if (accountBytes + wanted > Limits.MaxBytesPerAccount)
        {
            throw new ApiProblemException(413, "accountStorageFull",
                $"Your account has used its {Mb(Limits.MaxBytesPerAccount)} of file space across all your plans.");
        }
    }

    /// <summary>
    /// Bytes a set of slots accounts for: what was really written for the filled ones, and what was
    /// promised for the ones still within their lifetime. A slot older than that is not counted, because
    /// it can no longer be filled and the sweeper will remove it.
    /// </summary>
    private static Task<long> UsedBytesAsync(IQueryable<UploadSlot> slots, DateTimeOffset cutoff, CancellationToken ct) =>
        slots
            .Where(u => u.UsedAt != null || u.IssuedAt >= cutoff)
            .SumAsync(u => u.UsedAt != null ? (u.Bytes ?? 0L) : u.DeclaredBytes, ct);

    private static string Mb(long bytes) => $"{bytes / (1024 * 1024)} MB";
}
