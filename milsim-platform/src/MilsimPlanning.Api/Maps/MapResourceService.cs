using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Briefing;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Files;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Maps;

/// <summary>
/// Map links and map files for the side (old MapResourceService; MP1 adapts it in M1). Staff edit,
/// anyone on the side reads. Resources are always looked up inside the plan named by the route.
/// <para>A leaders-only file or link (MP1, #1248 M7) is for squad leaders and up, the same line the
/// player map draws for leaders-only points (<see cref="PlayerMapService"/>). Below that line it is
/// left out of the list and every read of it answers 404, so a plain player cannot learn it exists.</para>
/// </summary>
public sealed class MapResourceService(AppDbContext db, IPlanAccess access, IActivityLog activity, LocalFileService files, UploadSlotService slots)
{
    public async Task<List<MapResourceDto>> ListAsync(Guid planId, CancellationToken ct = default)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.Player, ct);
        bool leader = SeesLeadersOnly(role);
        // A WHERE clause, not a filter after the read: the leaders-only test goes red if it is removed.
        List<MapResource> list = await db.MapResources.AsNoTracking()
            .Where(r => r.FactionPlanId == planId && (leader || !r.LeadersOnly))
            .OrderBy(r => r.Order)
            .ToListAsync(ct);
        return list.Select(ToDto).ToList();
    }

    /// <summary>
    /// A link to a map hosted elsewhere. Only http(s): the old code stored any string, so a
    /// <c>javascript:</c> link would run in the reader's session when clicked.
    /// </summary>
    public async Task<MapResourceDto> CreateExternalLinkAsync(Guid planId, CreateExternalMapLinkRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        string url = Problems.Required(request.ExternalUrl, "externalUrl", "the map's web address", 2000);
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            throw Problems.Invalid("badUrl", "The map link must be a web address (https://…).");

        var resource = new MapResource
        {
            FactionPlanId = planId,
            ExternalUrl = url,
            Instructions = Problems.Optional(request.Instructions, "instructions", 2000),
            FriendlyName = Problems.Optional(request.FriendlyName, "friendlyName", 200),
            Order = await NextOrderAsync(planId, ct),
            LeadersOnly = request.LeadersOnly,
        };
        db.MapResources.Add(resource);
        activity.Record(planId, "map.linkAdded", resource.FriendlyName ?? uri.Host);
        await db.SaveChangesAsync(ct);
        return ToDto(resource);
    }

    /// <summary>
    /// An upload slot for a map file. The client names the resource id (old flow); an id that belongs to
    /// another plan is refused instead of failing on the primary key.
    /// </summary>
    public async Task<UploadUrlResponse> GetUploadUrlAsync(Guid planId, Guid mapResourceId, CreateMapFileRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);

        // Whose map it is, BEFORE a slot is issued. Issuing a slot reserves quota, so doing it first
        // meant a caller naming another plan's resource reserved space and then got a 404, leaving a
        // stray reservation behind until the sweeper removed it a day later. Order matters here, not
        // just the checks themselves.
        MapResource? resource = await db.MapResources.FirstOrDefaultAsync(r => r.Id == mapResourceId, ct);
        if (resource is not null && resource.FactionPlanId != planId) throw Problems.NotFound("map");

        string? instructions = Problems.Optional(request.Instructions, "instructions", 2000);

        // Recorded, so the PUT can be checked against it and the quota can count it (M0 review B2).
        UploadUrlResponse upload = await slots.IssueAsync(
            planId, mapResourceId, request.FileName, request.ContentType, request.FileSizeBytes, ct);
        string? friendlyName = Problems.Optional(request.FriendlyName, "friendlyName", 200) ?? Path.GetFileName(upload.R2Key);

        if (resource is null)
        {
            resource = new MapResource { Id = mapResourceId, FactionPlanId = planId, Order = await NextOrderAsync(planId, ct), LeadersOnly = request.LeadersOnly };
            db.MapResources.Add(resource);
        }
        // A replaced file can only become MORE private here. The web client sends no audience on an
        // upload, so copying the request over would quietly open a leaders-only file to the side.
        // Widening it goes through SetAudienceAsync, where the leader asks for it by name.
        else if (request.LeadersOnly)
        {
            resource.LeadersOnly = true;
        }
        // Replacing a file leaves the old one behind unless it is released: the row stops pointing at it,
        // so nothing can ever reach those bytes again and the quota would still be charged for them
        // (pre-release review, minor).
        string? replaced = resource.R2Key;

        resource.FriendlyName = friendlyName;
        resource.Instructions = instructions;
        resource.ContentType = request.ContentType!.ToLowerInvariant();
        resource.R2Key = upload.R2Key;
        resource.ExternalUrl = null;
        activity.Record(planId, "map.fileStarted", friendlyName);
        await db.SaveChangesAsync(ct);

        // After the save, so the row no longer points at the old key and ReleaseAsync can tell whether
        // anything else still does.
        if (replaced is not null && replaced != upload.R2Key) await slots.ReleaseAsync([replaced], ct);

        return upload;
    }

    public async Task ConfirmFileUploadAsync(Guid planId, Guid mapResourceId, ConfirmMapFileRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        MapResource resource = await ResourceAsync(planId, mapResourceId, ct);
        if (resource.R2Key is null || !string.Equals(resource.R2Key, request.R2Key, StringComparison.Ordinal))
            throw Problems.Invalid("badFileKey", "Confirmed key does not match the pending upload.");
        LocalFileService.CheckType(request.ContentType);
        if (files.SizeOf(resource.R2Key) is null) throw Problems.Invalid("notUploaded", "The file has not been uploaded yet.");

        resource.ContentType = request.ContentType!.ToLowerInvariant();
        activity.Record(planId, "map.fileAdded", resource.FriendlyName);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Leaders only, or the whole side, for one file or link (MP1). Staff only, like every map write.</summary>
    public async Task<MapResourceDto> SetAudienceAsync(Guid planId, Guid mapResourceId, MapResourceAudienceRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        MapResource resource = await ResourceAsync(planId, mapResourceId, ct);
        if (resource.LeadersOnly != request.LeadersOnly)
        {
            resource.LeadersOnly = request.LeadersOnly;
            activity.Record(planId, request.LeadersOnly ? "map.leadersOnly" : "map.everyone", resource.FriendlyName ?? resource.ExternalUrl);
            await db.SaveChangesAsync(ct);
        }
        return ToDto(resource);
    }

    public async Task<DownloadUrlResponse> GetDownloadUrlAsync(Guid planId, Guid mapResourceId, CancellationToken ct = default)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.Player, ct);
        MapResource resource = await ReadableAsync(planId, mapResourceId, role, ct);
        if (string.IsNullOrWhiteSpace(resource.R2Key)) throw Problems.NotFound("map file");
        return new DownloadUrlResponse($"{LocalFileService.PathBase}/api/plans/{planId:D}/map-resources/{mapResourceId:D}/file");
    }

    public async Task<StoredFile> OpenFileAsync(Guid planId, Guid mapResourceId, CancellationToken ct = default)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.Player, ct);
        MapResource resource = await ReadableAsync(planId, mapResourceId, role, ct);
        if (string.IsNullOrWhiteSpace(resource.R2Key) || resource.ContentType is null) throw Problems.NotFound("map file");
        Stream stream = files.OpenRead(resource.R2Key) ?? throw Problems.NotFound("map file");
        return new StoredFile(stream, resource.ContentType, resource.FriendlyName ?? Path.GetFileName(resource.R2Key));
    }

    public async Task DeleteAsync(Guid planId, Guid mapResourceId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        MapResource resource = await ResourceAsync(planId, mapResourceId, ct);
        string? key = resource.R2Key;

        db.MapResources.Remove(resource);
        activity.Record(planId, "map.deleted", resource.FriendlyName ?? resource.ExternalUrl);
        await db.SaveChangesAsync(ct);

        // After the save: a copied plan shares the key, so this must be able to see that the row is gone
        // and still find any other row pointing at the same file.
        await slots.ReleaseAsync([key], ct);
    }

    private async Task<MapResource> ResourceAsync(Guid planId, Guid id, CancellationToken ct) =>
        await db.MapResources.FirstOrDefaultAsync(r => r.Id == id && r.FactionPlanId == planId, ct)
        ?? throw Problems.NotFound("map");

    /// <summary>
    /// The read paths' lookup. A leaders-only resource is "not found" below squad leader, not 403: a 403
    /// would tell a player that a hidden file sits behind that id.
    /// </summary>
    private async Task<MapResource> ReadableAsync(Guid planId, Guid id, PlanRole role, CancellationToken ct)
    {
        MapResource resource = await ResourceAsync(planId, id, ct);
        if (resource.LeadersOnly && !SeesLeadersOnly(role)) throw Problems.NotFound("map");
        return resource;
    }

    /// <summary>Squad leaders and up, as on the player map (PlayerMapService).</summary>
    private static bool SeesLeadersOnly(PlanRole role) => role >= PlanRole.SquadLeader;

    private async Task<int> NextOrderAsync(Guid planId, CancellationToken ct) =>
        (await db.MapResources.Where(r => r.FactionPlanId == planId).MaxAsync(r => (int?)r.Order, ct) ?? -1) + 1;

    /// <summary>The file's size comes from the store, so a file whose upload never finished shows as null (MP1).</summary>
    private MapResourceDto ToDto(MapResource r)
    {
        bool isFile = !string.IsNullOrWhiteSpace(r.R2Key);
        return new(r.Id, r.FactionPlanId, r.ExternalUrl, r.Instructions, r.FriendlyName, r.ContentType, r.Order, isFile,
            isFile ? files.SizeOf(r.R2Key!) : null, r.LeadersOnly);
    }
}
