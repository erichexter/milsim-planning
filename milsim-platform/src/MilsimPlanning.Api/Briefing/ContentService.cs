using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Files;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Briefing;

/// <summary>
/// The side's briefing: info sections and their attachments (old ContentService, CONT-01..05; B01, #1023).
/// Staff edit, anyone on the side reads what their role may read. Every section and attachment is looked up
/// inside the plan named by the route. The old attachment download checked only that the attachment belonged
/// to the section id it was given, not that the section was in the event, so any member of one event could
/// fetch another event's files.
///
/// <para><b>Two copies of every section.</b> Staff edit a working draft; every other reader gets the last
/// PUBLISHED snapshot. A reader is never shown a draft, and never a section whose audience is above their
/// role. The audience is checked on the list AND on the attachment download, because a file URL does not
/// pass through the list.</para>
///
/// <para><b>One editor at a time.</b> A section is locked to whoever edits it, for the account AND the door
/// they came through (web or an assistant), until they release it or sit idle for ten minutes.</para>
/// </summary>
public sealed class ContentService(
    AppDbContext db, IPlanAccess access, IActivityLog activity, LocalFileService files, UploadSlotService slots,
    ICurrentUser me, TimeProvider clock)
{
    public const int MaxBodyLength = 100_000;

    /// <summary>An editor who has not saved or pinged for this long loses the lock (board B01: "after 10 minutes idle").</summary>
    public static readonly TimeSpan LockIdle = TimeSpan.FromMinutes(10);

    /// <summary>Bytes of attachments one briefing may hold: BLUFOR Tracking's limit per event briefing (T1).</summary>
    public const long MaxBriefingBytes = 150L * 1024 * 1024;

    /// <summary>The five sections "Add the outline" makes (board X02 copy, #1013).</summary>
    public static readonly string[] OutlineTitles = ["Situation", "Mission (OPORD)", "Schedule", "What to bring", "Rules"];

    /// <summary>
    /// The list for the editor (<paramref name="publishedOnly"/> false) or the READER view (true).
    ///
    /// The reader view is what a handout or a reading page must use. Staff get their DRAFT from the editor
    /// list, so a leader who printed from it after editing a published section would print unpublished text,
    /// under the draft's audience. The reader view returns the published snapshot for every role, staff
    /// included, leaves out every section that was never published, and applies the PUBLISHED audience.
    /// </summary>
    public async Task<List<InfoSectionDto>> ListAsync(Guid planId, bool publishedOnly = false, CancellationToken ct = default)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.Player, ct);
        List<InfoSection> sections = await db.InfoSections
            .AsNoTracking()
            .Where(s => s.FactionPlanId == planId)
            .Include(s => s.Attachments)
            .OrderBy(s => s.Order)
            .ToListAsync(ct);

        // Filtered in memory, after the read: the audience rule is a role comparison that lives in one
        // place (CanRead), and a briefing is a few dozen rows.
        if (publishedOnly)
            return sections.Where(s => CanSeePublished(role, s)).Select(s => ToDto(s, role, publishedView: true)).ToList();
        return sections.Where(s => CanSee(role, s)).Select(s => ToDto(s, role)).ToList();
    }

    /// <summary>
    /// When the caller last opened the briefing. Any role on the side may ask: it is their own row. The page
    /// compares it with each section's PublishedAt to draw "changed" (B02). It is a separate call from the
    /// list so that reading the list stays a pure read, and a double fetch cannot wipe the markers.
    /// </summary>
    public async Task<BriefingVisitDto> GetVisitAsync(Guid planId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.Player, ct);
        DateTimeOffset? seen = await db.BriefingVisits.AsNoTracking()
            .Where(v => v.AccountId == me.AccountId && v.FactionPlanId == planId)
            .Select(v => (DateTimeOffset?)v.SeenAt).FirstOrDefaultAsync(ct);
        return new BriefingVisitDto(seen);
    }

    /// <summary>Records that the caller has now read the briefing. Staff count too: their own markers work the same.</summary>
    public async Task<BriefingVisitDto> MarkSeenAsync(Guid planId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.Player, ct);
        BriefingVisit? row = await db.BriefingVisits.FirstOrDefaultAsync(v => v.AccountId == me.AccountId && v.FactionPlanId == planId, ct);
        DateTimeOffset now = clock.GetUtcNow();
        if (row is null) db.BriefingVisits.Add(new BriefingVisit { AccountId = me.AccountId, FactionPlanId = planId, SeenAt = now });
        else row.SeenAt = now;
        await db.SaveChangesAsync(ct);
        return new BriefingVisitDto(now);
    }

    public async Task<InfoSectionDto> CreateAsync(Guid planId, CreateInfoSectionRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        string title = Title(request.Title);
        string? body = Body(request.BodyMarkdown);
        BriefingAudience audience = ParseAudience(request.Audience) ?? BriefingAudience.Everyone;
        bool inTracking = request.InTracking ?? false;
        CheckTracking(audience, inTracking);

        int maxOrder = await db.InfoSections.Where(s => s.FactionPlanId == planId).MaxAsync(s => (int?)s.Order, ct) ?? -1;
        var section = new InfoSection
        {
            FactionPlanId = planId, Title = title, BodyMarkdown = body, Order = maxOrder + 1,
            Audience = audience, InTracking = inTracking,
        };
        db.InfoSections.Add(section);
        activity.Record(planId, "briefing.sectionCreated", title);
        await db.SaveChangesAsync(ct);
        return ToDto(section, PlanRole.CoLeader);
    }

    /// <summary>
    /// Edits the DRAFT. A lock held by another editor refuses it with 409. When <paramref name="holdLock"/>
    /// is true (the web editor) the caller keeps the lock, so a second editor is turned away while the first
    /// works. An assistant passes false: it must not leave a ten-minute lock on a section it wrote in a second.
    /// </summary>
    public async Task UpdateAsync(Guid planId, Guid sectionId, UpdateInfoSectionRequest request, CancellationToken ct = default, bool holdLock = true)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        string title = Title(request.Title);
        string? body = Body(request.BodyMarkdown);
        BriefingAudience? newAudience = ParseAudience(request.Audience);
        InfoSection section = await SectionAsync(planId, sectionId, ct);
        RefuseIfLockedByOther(section);

        BriefingAudience audience = newAudience ?? section.Audience;
        bool inTracking = request.InTracking ?? section.InTracking;
        CheckTracking(audience, inTracking);

        section.Title = title;
        section.BodyMarkdown = body;
        section.Audience = audience;
        section.InTracking = inTracking;
        // Saving counts as activity, so a long edit does not lose its lock mid-sentence. A caller who did
        // not hold the lock and does not want it leaves the section unlocked.
        if (holdLock || LockIsMine(section)) await TakeLockAsync(section, ct);
        activity.Record(planId, "briefing.sectionUpdated", title);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid planId, Guid sectionId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        InfoSection section = await SectionAsync(planId, sectionId, ct);
        RefuseIfLockedByOther(section);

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
        InfoSection section = await SectionAsync(planId, sectionId, ct);
        RefuseIfLockedByOther(section);
        // Refused here, before any slot is issued, when the file could not fit; the confirm checks the real size again.
        await CheckBriefingRoomAsync(planId, request.FileSizeBytes, ct);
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
        InfoSection section = await SectionAsync(planId, sectionId, ct);
        RefuseIfLockedByOther(section);
        if (LocalFileService.ParseKey(request.R2Key) is not { } parsed || parsed.PlanId != planId || parsed.ResourceId != sectionId)
            throw Problems.Invalid("badFileKey", "That upload was not made for this briefing section.");
        LocalFileService.CheckType(request.ContentType);
        string friendlyName = Problems.Required(request.FriendlyName, "friendlyName", "a file name", 200);
        long size = files.SizeOf(request.R2Key!) ?? throw Problems.Invalid("notUploaded", "The file has not been uploaded yet.");
        if (await db.InfoSectionAttachments.AnyAsync(a => a.R2Key == request.R2Key, ct))
            throw new ApiProblemException(409, "alreadyConfirmed", "This upload is already attached.");
        await CheckBriefingRoomAsync(planId, size, ct);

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
    /// <summary>
    /// B01 "Remove" on a file. Files are not part of the publish snapshot: removing one takes it from the
    /// readers at once, which is what a leader who attached the wrong file needs. The lock applies, so an
    /// editor cannot pull a file out from under the person who has the section open.
    /// </summary>
    public async Task DeleteAttachmentAsync(Guid planId, Guid sectionId, Guid attachmentId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        InfoSection section = await SectionAsync(planId, sectionId, ct);
        RefuseIfLockedByOther(section);
        InfoSectionAttachment a = await db.InfoSectionAttachments
            .FirstOrDefaultAsync(x => x.Id == attachmentId && x.InfoSectionId == sectionId, ct)
            ?? throw Problems.NotFound("attachment");

        string key = a.R2Key;
        db.InfoSectionAttachments.Remove(a);
        activity.Record(planId, "briefing.attachmentRemoved", $"{section.Title}: {a.FriendlyName}");
        await db.SaveChangesAsync(ct);
        await slots.ReleaseAsync([key], ct);
    }

    public async Task<DownloadUrlResponse> GetDownloadUrlAsync(Guid planId, Guid sectionId, Guid attachmentId, CancellationToken ct = default)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.Player, ct);
        await AttachmentAsync(planId, sectionId, attachmentId, role, ct);
        return new DownloadUrlResponse($"{LocalFileService.PathBase}/api/plans/{planId:D}/info-sections/{sectionId:D}/attachments/{attachmentId:D}/file");
    }

    public async Task<StoredFile> OpenAttachmentAsync(Guid planId, Guid sectionId, Guid attachmentId, CancellationToken ct = default)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.Player, ct);
        InfoSectionAttachment a = await AttachmentAsync(planId, sectionId, attachmentId, role, ct);
        Stream stream = files.OpenRead(a.R2Key) ?? throw Problems.NotFound("file");
        return new StoredFile(stream, a.ContentType, a.FriendlyName);
    }

    /// <summary>
    /// Publishes the draft: readers now get this title, body and audience, and "changed" markers key off
    /// <see cref="InfoSection.PublishedAt"/>. A lock held by another editor refuses it, so a half-saved
    /// section is not published from under the person writing it.
    /// </summary>
    public async Task<InfoSectionDto> PublishAsync(Guid planId, Guid sectionId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        InfoSection section = await db.InfoSections.Include(s => s.Attachments)
            .FirstOrDefaultAsync(s => s.Id == sectionId && s.FactionPlanId == planId, ct)
            ?? throw Problems.NotFound("briefing section");
        RefuseIfLockedByOther(section);

        section.PublishedTitle = section.Title;
        section.PublishedBodyMarkdown = section.BodyMarkdown;
        section.PublishedAudience = section.Audience;
        section.PublishedAt = clock.GetUtcNow();
        section.PublishedBy = await CallerNameAsync(ct);
        activity.Record(planId, "briefing.sectionPublished", section.Title);
        await db.SaveChangesAsync(ct);
        return ToDto(section, PlanRole.CoLeader);
    }

    /// <summary>Takes the edit lock (or refreshes your own). 409 <c>sectionLocked</c> when someone else holds it.</summary>
    public async Task<SectionLockDto> AcquireLockAsync(Guid planId, Guid sectionId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        InfoSection section = await SectionAsync(planId, sectionId, ct);
        RefuseIfLockedByOther(section);
        await TakeLockAsync(section, ct);
        await db.SaveChangesAsync(ct);
        return LockDto(section)!;
    }

    /// <summary>Gives the lock back. Releasing a lock nobody holds is fine; releasing someone else's is refused.</summary>
    public async Task ReleaseLockAsync(Guid planId, Guid sectionId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        InfoSection section = await SectionAsync(planId, sectionId, ct);
        RefuseIfLockedByOther(section);
        if (section.LockedByAccountId is null) return;
        ClearLock(section);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// "Add the outline" (X02): Situation, Mission (OPORD), Schedule, What to bring, Rules, as drafts for
    /// everyone. Only into an EMPTY briefing: adding the five to a briefing that has sections would give a
    /// leader a second "Situation" they did not ask for.
    /// </summary>
    public async Task<List<InfoSectionDto>> AddOutlineAsync(Guid planId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        if (await db.InfoSections.AnyAsync(s => s.FactionPlanId == planId, ct))
            throw new ApiProblemException(409, "briefingNotEmpty", "The outline can only be added to a briefing with no sections.");

        var made = OutlineTitles.Select((t, i) => new InfoSection { FactionPlanId = planId, Title = t, Order = i }).ToList();
        db.InfoSections.AddRange(made);
        activity.Record(planId, "briefing.outlineAdded", $"{made.Count} sections");
        await db.SaveChangesAsync(ct);
        return made.Select(s => ToDto(s, PlanRole.CoLeader)).ToList();
    }

    /// <summary>
    /// Create or update ONE section for the assistant's <c>write_briefing_section</c> (#1026). With a section
    /// id it updates that section; without one it updates the section with the same title (any case) or
    /// makes a new one, so an assistant can run the same call twice and not get two "Mission"s. It goes
    /// through the same checks as the web editor, never keeps a lock, and publishes only when asked.
    /// </summary>
    public async Task<InfoSectionDto> WriteSectionAsync(
        Guid planId, Guid? sectionId, string? title, string? bodyMarkdown, string? audience, bool? inTracking, bool publish,
        CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        string cleanTitle = Title(title);

        InfoSection? existing = null;
        if (sectionId is { } id) existing = await SectionAsync(planId, id, ct);
        else
        {
            string lowered = cleanTitle.ToLowerInvariant();
            existing = await db.InfoSections.FirstOrDefaultAsync(s => s.FactionPlanId == planId && s.Title.ToLower() == lowered, ct);
        }

        Guid targetId;
        if (existing is null)
            targetId = (await CreateAsync(planId, new CreateInfoSectionRequest(cleanTitle, bodyMarkdown, audience, inTracking), ct)).Id;
        else
        {
            targetId = existing.Id;
            await UpdateAsync(planId, existing.Id, new UpdateInfoSectionRequest(cleanTitle, bodyMarkdown, audience, inTracking), ct, holdLock: false);
        }

        if (publish) return await PublishAsync(planId, targetId, ct);
        InfoSection saved = await db.InfoSections.AsNoTracking().Include(s => s.Attachments).FirstAsync(s => s.Id == targetId, ct);
        return ToDto(saved, PlanRole.CoLeader);
    }

    private async Task<InfoSection> SectionAsync(Guid planId, Guid sectionId, CancellationToken ct) =>
        await db.InfoSections.FirstOrDefaultAsync(s => s.Id == sectionId && s.FactionPlanId == planId, ct)
        ?? throw Problems.NotFound("briefing section");

    /// <summary>
    /// The attachment, only if THIS caller may read its section. A player asking for the file of a draft or
    /// of a leaders-only section gets the same 404 as for a file that does not exist, so the answer does not
    /// reveal that the section is there.
    /// </summary>
    private async Task<InfoSectionAttachment> AttachmentAsync(Guid planId, Guid sectionId, Guid attachmentId, PlanRole role, CancellationToken ct)
    {
        InfoSectionAttachment a = await db.InfoSectionAttachments.AsNoTracking().Include(x => x.Section)
            .FirstOrDefaultAsync(x => x.Id == attachmentId && x.InfoSectionId == sectionId && x.Section.FactionPlanId == planId, ct)
            ?? throw Problems.NotFound("attachment");
        if (!CanSee(role, a.Section)) throw Problems.NotFound("attachment");
        return a;
    }

    // ── audience ─────────────────────────────────────────────────────────────────────────────────

    private static bool IsStaff(PlanRole role) => role >= PlanRole.CoLeader;

    /// <summary>
    /// Whether <paramref name="role"/> may read a section. Staff read every section, draft or not. Anyone
    /// else reads only a PUBLISHED section, by the audience it was PUBLISHED with, so editing a section's
    /// audience in the draft changes nothing for readers until the next publish.
    /// </summary>
    /// <summary>The reader view's rule: only a published section, by its PUBLISHED audience, for staff too.</summary>
    private static bool CanSeePublished(PlanRole role, InfoSection s)
    {
        if (s.PublishedAt is null) return false;
        return s.PublishedAudience switch
        {
            BriefingAudience.Everyone => role >= PlanRole.Player,
            BriefingAudience.Leaders => role >= PlanRole.SquadLeader,
            _ => IsStaff(role),
        };
    }

    private static bool CanSee(PlanRole role, InfoSection s)
    {
        if (IsStaff(role)) return true;
        if (s.PublishedAt is null) return false;
        return s.PublishedAudience switch
        {
            BriefingAudience.Everyone => role >= PlanRole.Player,
            BriefingAudience.Leaders => role >= PlanRole.SquadLeader,
            _ => false, // co-leaders only: staff returned above, nobody else gets here
        };
    }

    private static BriefingAudience? ParseAudience(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "everyone" => BriefingAudience.Everyone,
        "leaders" => BriefingAudience.Leaders,
        "coleaders" => BriefingAudience.CoLeaders,
        _ => throw Problems.Invalid("badAudience", "Who can read this section must be everyone, leaders or coLeaders."),
    };

    /// <summary>A co-leaders-only section is never sent to Tracking: Tracking's event briefing has only everyone or leaders.</summary>
    private static void CheckTracking(BriefingAudience audience, bool inTracking)
    {
        if (audience == BriefingAudience.CoLeaders && inTracking)
            throw Problems.Invalid("coLeadersOnlyNotForTracking",
                "A co-leaders-only section is never sent to Tracking. Turn off 'In the Event briefing' or change who can read it.");
    }

    // ── lock ─────────────────────────────────────────────────────────────────────────────────────

    private bool LockIsLive(InfoSection s) =>
        s.LockedByAccountId is not null && s.LockedAt is { } at && clock.GetUtcNow() - at < LockIdle;

    private bool LockIsMine(InfoSection s) =>
        LockIsLive(s) && s.LockedByAccountId == me.AccountId && s.LockedVia == me.Via;

    private void RefuseIfLockedByOther(InfoSection s)
    {
        if (!LockIsLive(s) || LockIsMine(s)) return;
        throw new ApiProblemException(409, "sectionLocked",
            $"{s.LockedByName ?? "Someone"} is editing this section. It unlocks when they leave, or after {LockIdle.TotalMinutes:0} minutes idle.");
    }

    private async Task TakeLockAsync(InfoSection s, CancellationToken ct)
    {
        s.LockedByAccountId = me.AccountId;
        s.LockedVia = me.Via;
        s.LockedByName = await LockNameAsync(ct);
        s.LockedAt = clock.GetUtcNow();
    }

    private static void ClearLock(InfoSection s)
    {
        s.LockedByAccountId = null;
        s.LockedByName = null;
        s.LockedVia = null;
        s.LockedAt = null;
    }

    private SectionLockDto? LockDto(InfoSection s) =>
        LockIsLive(s) ? new SectionLockDto(s.LockedByName ?? "Someone", s.LockedAt!.Value, LockIsMine(s)) : null;

    private async Task<string> CallerNameAsync(CancellationToken ct)
    {
        string? name = await db.Accounts.Where(a => a.Id == me.AccountId).Select(a => a.DisplayName).FirstOrDefaultAsync(ct);
        return string.IsNullOrWhiteSpace(name) ? me.Email.Split('@')[0] : name;
    }

    /// <summary>The name shown on a lock. An assistant says whose it is: "Claude for Chris Tan", not just "Chris Tan".</summary>
    private async Task<string> LockNameAsync(CancellationToken ct)
    {
        string name = await CallerNameAsync(ct);
        return me.IsApiToken ? $"{me.TokenName ?? "An AI assistant"} for {name}" : name;
    }

    // ── limits and text ──────────────────────────────────────────────────────────────────────────

    /// <summary>The briefing's attachments may total <see cref="MaxBriefingBytes"/> (Tracking's per-briefing limit).</summary>
    private async Task CheckBriefingRoomAsync(Guid planId, long addingBytes, CancellationToken ct)
    {
        long used = await db.InfoSectionAttachments.Where(a => a.Section.FactionPlanId == planId).SumAsync(a => (long?)a.FileSizeBytes, ct) ?? 0;
        if (used + addingBytes > MaxBriefingBytes)
            throw new ApiProblemException(400, "briefingTooLarge",
                $"The briefing's files can total at most {MaxBriefingBytes / (1024 * 1024)} MB. This one would make {(used + addingBytes + 1024 * 1024 - 1) / (1024 * 1024)} MB.");
    }

    private static string Title(string? title) =>
        Problems.Required(MarkdownText.StripHtml(title)?.Trim(), "title", "a title", 200);

    private static string? Body(string? markdown)
    {
        if (markdown is { Length: > MaxBodyLength })
            throw new ApiProblemException(400, "bodyTooLong", $"A section can be at most {MaxBodyLength:N0} characters.");
        string? clean = MarkdownText.StripHtml(markdown);
        return string.IsNullOrWhiteSpace(clean) ? null : clean;
    }

    private static AttachmentDto ToDto(InfoSectionAttachment a) => new(a.Id, a.InfoSectionId, a.FriendlyName, a.ContentType, a.FileSizeBytes);

    private static string AudienceName(BriefingAudience a) => a switch
    {
        BriefingAudience.Leaders => "leaders",
        BriefingAudience.CoLeaders => "coLeaders",
        _ => "everyone",
    };

    /// <summary>
    /// What <paramref name="role"/> may see of a section. Staff get the draft and its publish state and lock.
    /// Everyone else gets the published snapshot ONLY: no draft text, no draft audience, no lock.
    /// </summary>
    private InfoSectionDto ToDto(InfoSection s, PlanRole role, bool publishedView = false)
    {
        List<AttachmentDto> attachments = s.Attachments.Select(ToDto).ToList();
        if (publishedView || !IsStaff(role))
            return new InfoSectionDto(s.Id, s.FactionPlanId, s.PublishedTitle ?? s.Title, s.PublishedBodyMarkdown, s.Order, attachments,
                AudienceName(s.PublishedAudience), s.InTracking, s.PublishedAt, s.PublishedBy, false, null);

        bool unpublished = s.PublishedAt is null
            || s.Title != s.PublishedTitle || s.BodyMarkdown != s.PublishedBodyMarkdown || s.Audience != s.PublishedAudience;
        return new InfoSectionDto(s.Id, s.FactionPlanId, s.Title, s.BodyMarkdown, s.Order, attachments,
            AudienceName(s.Audience), s.InTracking, s.PublishedAt, s.PublishedBy, unpublished, LockDto(s));
    }
}
