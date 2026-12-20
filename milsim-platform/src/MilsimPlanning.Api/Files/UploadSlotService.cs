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
        // A size of zero, or none at all, used to sail past the quota: the pre-write check was guarded by
        // "if the declared size is more than nothing", so declaring nothing skipped it entirely and the
        // slot reserved nothing while still accepting up to the file limit. Say what the file is.
        if (declaredBytes <= 0)
        {
            throw new ApiProblemException(400, "fileSizeRequired",
                "Tell us how large the file is (fileSizeBytes) before asking for an upload link.");
        }

        if (declaredBytes > LocalFileService.MaxFileBytes)
            throw new ApiProblemException(400, "fileTooLarge", $"A file can be at most {LocalFileService.MaxFileBytes / (1024 * 1024)} MB.");

        // A confirmed address before any disk is handed out (B2 narrowed). Anyone can make an account --
        // Tracking's sign-in confirms nothing -- and give themselves a plan they own, so without this the
        // only thing between a throwaway account and the disk is the quota. A confirmed address is not
        // proof of good intent, but it is a cost, and it ties the bytes to a real mailbox.
        // The account entity, and its own IsEmailConfirmed, rather than a predicate translated to SQL:
        // the property compares the addresses case-INSENSITIVELY, and a hand-written SQL comparison is
        // case-sensitive in Postgres, so the two would quietly disagree for an address stored in mixed
        // case. One extra read is cheaper than that class of bug.
        Account? account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == me.AccountId, ct);
        if (account is null || !account.IsEmailConfirmed)
        {
            throw new ApiProblemException(403, "emailNotConfirmed",
                "Confirm your email address before uploading files.");
        }

        UploadUrlResponse slotUrl = files.NewUpload(planId, resourceId, fileName, contentType, declaredBytes);

        // Check and reserve under one transaction, holding advisory locks, so two requests cannot both
        // read "there is room" and then both insert. It was check-then-insert before, which is exactly
        // how a quota gets overshot by however many callers arrive together.
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        await LockAsync(LockClass.Total, 0, ct);
        await LockAsync(LockClass.Plan, Key(planId), ct);
        await LockAsync(LockClass.Account, Key(me.AccountId), ct);

        await CheckRoomAsync(planId, declaredBytes, ct);

        db.UploadSlots.Add(new UploadSlot
        {
            Id = slotUrl.UploadId,
            FactionPlanId = planId,
            ResourceId = resourceId,
            IssuedToAccountId = me.AccountId,
            FileName = LocalFileService.SafeFileName(fileName),
            ContentType = contentType ?? "",
            DeclaredBytes = declaredBytes,
            IssuedAt = clock.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return slotUrl;
    }

    /// <summary>
    /// Advisory lock namespaces. Postgres takes two integers, so the first says what kind of thing is
    /// being locked and the second which one. Always taken in this order -- total, then plan, then
    /// account -- because two callers taking the same locks in different orders deadlock.
    /// </summary>
    private enum LockClass { Total = 1, Plan = 2, Account = 3 }

    /// <summary>A stable 32-bit key for a GUID. Collisions only cost two unrelated plans a shared lock.</summary>
    private static int Key(Guid id)
    {
        Span<byte> bytes = stackalloc byte[16];
        id.TryWriteBytes(bytes);
        return BitConverter.ToInt32(bytes[..4]);
    }

    private Task LockAsync(LockClass which, int key, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({(int)which}, {key})", ct);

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

    /// <summary>
    /// Frees the bytes and the quota charge of files that are no longer referenced by anything.
    ///
    /// Without this, deleting a briefing attachment or a map file left both behind, so a plan's quota
    /// never went down -- which made the quota message's own advice ("remove a briefing attachment or a
    /// map file and try again") do nothing at all. Misleading advice is worse than none.
    ///
    /// A key is only released when NO row still points at it. Copying a plan copies the key rather than
    /// the bytes, so deleting the copy would otherwise delete the original's file out from under it.
    /// </summary>
    public async Task ReleaseAsync(IEnumerable<string?> keys, CancellationToken ct)
    {
        List<string> wanted = keys
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (wanted.Count == 0) return;

        // Which of them anything still references. Both reads happen AFTER the owning rows were removed,
        // so a key that comes back here is genuinely still in use by something else.
        HashSet<string> stillUsed = new(
            await db.InfoSectionAttachments.Where(a => wanted.Contains(a.R2Key)).Select(a => a.R2Key).ToListAsync(ct),
            StringComparer.Ordinal);
        foreach (string k in await db.MapResources
                     .Where(r => r.R2Key != null && wanted.Contains(r.R2Key))
                     .Select(r => r.R2Key!)
                     .ToListAsync(ct))
        {
            stillUsed.Add(k);
        }

        List<Guid> slotIds = [];
        foreach (string key in wanted)
        {
            if (stillUsed.Contains(key)) continue;
            files.Delete(key);
            if (LocalFileService.ParseKeyFull(key) is { } parsed) slotIds.Add(parsed.UploadId);
        }

        if (slotIds.Count > 0)
            await db.UploadSlots.Where(u => slotIds.Contains(u.Id)).ExecuteDeleteAsync(ct);
    }

    /// <summary>
    /// The file keys the plan's rows point at. Read this BEFORE the plan's rows are removed, then pass it to
    /// <see cref="DeletePlanFilesAsync"/>: a copied plan holds keys that live in its source's folder.
    /// </summary>
    public async Task<IReadOnlyList<string>> KeysHeldByAsync(Guid planId, CancellationToken ct)
    {
        List<string> keys = await db.InfoSectionAttachments.Where(a => a.Section.FactionPlanId == planId).Select(a => a.R2Key).ToListAsync(ct);
        keys.AddRange(await db.MapResources.Where(r => r.FactionPlanId == planId && r.R2Key != null).Select(r => r.R2Key!).ToListAsync(ct));
        return keys;
    }

    /// <summary>
    /// Removes a deleted plan's files from disk (#1252). Call it AFTER the plan's rows are gone. The
    /// slot rows go with the plan by cascade, so the orphan sweeper never sees these files.
    ///
    /// <para>A copied plan shares its source's keys (no bytes are copied), so two things follow. A file
    /// in this plan's folder that a copy still holds stays. And a key this plan held in ANOTHER plan's
    /// folder (it is the copy) goes when nothing else holds it, and that folder goes too if its plan is
    /// already gone.</para>
    /// </summary>
    public async Task DeletePlanFilesAsync(Guid planId, IReadOnlyList<string> heldKeys, CancellationToken ct)
    {
        await SweepFolderAsync(planId, ct);

        string own = $"plans/{planId:D}/";
        List<string> foreign = heldKeys.Where(k => !k.StartsWith(own, StringComparison.Ordinal)).ToList();
        await ReleaseAsync(foreign, ct);
        foreach (Guid other in foreign.Select(k => LocalFileService.ParseKey(k)?.PlanId).Where(g => g is not null).Select(g => g!.Value).Distinct())
        {
            if (!await db.FactionPlans.AnyAsync(p => p.Id == other, ct)) await SweepFolderAsync(other, ct);
        }
    }

    /// <summary>Deletes the folder of a plan that no longer exists, sparing keys that a surviving plan still holds.</summary>
    private async Task SweepFolderAsync(Guid planId, CancellationToken ct)
    {
        string prefix = $"plans/{planId:D}/";
        HashSet<string> keep = new(
            await db.InfoSectionAttachments.Where(a => a.R2Key.StartsWith(prefix)).Select(a => a.R2Key).ToListAsync(ct),
            StringComparer.Ordinal);
        foreach (string k in await db.MapResources.Where(r => r.R2Key != null && r.R2Key.StartsWith(prefix)).Select(r => r.R2Key!).ToListAsync(ct))
            keep.Add(k);
        files.DeletePlanFiles(planId, keep);
    }

    /// <summary>
    /// Bytes the plan may still add, not counting its trace layer (#1252). The worker has no signed-in
    /// person, so this takes its own context. It sizes the tile budget: source + page + tiles must fit.
    /// </summary>
    public static async Task<long> PlanRoomExceptTraceAsync(AppDbContext db, UploadQuotaOptions limits, TimeProvider clock, Guid planId, CancellationToken ct)
    {
        DateTimeOffset cutoff = clock.GetUtcNow().AddMinutes(-limits.SlotLifetimeMinutes);
        long used = await UsedBytesAsync(db.UploadSlots.Where(u => u.FactionPlanId == planId), cutoff, ct);
        return limits.MaxBytesPerPlan - used;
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
    /// <summary>
    /// Refuses the write when the plan, the account, or the whole deployment has no room left for
    /// <paramref name="wanted"/> more bytes. Call it inside <see cref="IssueAsync"/>'s transaction, where
    /// the locks are held; on the upload path it is a correction rather than the reservation, because the
    /// slot already reserved its declared size.
    ///
    /// Pending slots count: otherwise a caller asks for a thousand slots and the quota only notices as
    /// the last one lands.
    /// </summary>
    public async Task CheckRoomAsync(Guid planId, long wanted, CancellationToken ct)
    {
        DateTimeOffset cutoff = clock.GetUtcNow().AddMinutes(-Limits.SlotLifetimeMinutes);
        Guid accountId = me.AccountId;

        // The deployment's own ceiling, and the only one of the three that is actually a disk limit: the
        // other two bound what ONE plan or ONE account holds, not what everybody holds between them.
        long totalBytes = await UsedBytesAsync(db.UploadSlots, cutoff, ct) + await db.MapTraceLayers.SumAsync(t => t.StoredBytes, ct);
        if (totalBytes + wanted > Limits.MaxBytesTotal)
        {
            throw new ApiProblemException(507, "storageFull",
                "BLUFOR is out of file space. Tell the organizer; this is not something you can clear.");
        }

        long planBytes = await UsedBytesAsync(db.UploadSlots.Where(u => u.FactionPlanId == planId), cutoff, ct)
            + await db.MapTraceLayers.Where(t => t.FactionPlanId == planId).SumAsync(t => t.StoredBytes, ct);
        if (planBytes + wanted > Limits.MaxBytesPerPlan)
        {
            throw new ApiProblemException(413, "planStorageFull",
                $"This plan has used its {Mb(Limits.MaxBytesPerPlan)} of file space. "
                + "Remove a briefing attachment or a map file and try again.");
        }

        long accountBytes = await UsedBytesAsync(db.UploadSlots.Where(u => u.IssuedToAccountId == accountId), cutoff, ct)
            + await db.MapTraceLayers.Where(t => t.UploadedByAccountId == accountId).SumAsync(t => t.StoredBytes, ct);
        if (accountBytes + wanted > Limits.MaxBytesPerAccount)
        {
            throw new ApiProblemException(413, "accountStorageFull",
                $"Your account has used its {Mb(Limits.MaxBytesPerAccount)} of file space across all your plans.");
        }

        // Slots are reservations, so the COUNT of them matters as well as their size: a caller can ask
        // for slots far faster than the hourly sweeper removes the ones they abandon.
        int pending = await db.UploadSlots
            .CountAsync(u => u.IssuedToAccountId == accountId && u.UsedAt == null && u.IssuedAt >= cutoff, ct);
        if (pending >= Limits.MaxPendingSlotsPerAccount)
        {
            throw new ApiProblemException(429, "tooManyPendingUploads",
                "You have too many uploads waiting to finish. Finish or abandon some and try again.");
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
