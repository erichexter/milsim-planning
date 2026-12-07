namespace MilsimPlanning.Api.Briefing;

/// <summary>
/// <paramref name="Audience"/> is "everyone", "leaders" or "coLeaders"; null means everyone on a new
/// section. <paramref name="InTracking"/> null means off.
/// </summary>
public sealed record CreateInfoSectionRequest(string? Title, string? BodyMarkdown, string? Audience = null, bool? InTracking = null);

/// <summary>For an update, a null <paramref name="Audience"/> or <paramref name="InTracking"/> means "leave it as it is".</summary>
public sealed record UpdateInfoSectionRequest(string? Title, string? BodyMarkdown, string? Audience = null, bool? InTracking = null);
public sealed record ReorderSectionsRequest(List<Guid>? OrderedIds);
public sealed record UploadUrlRequest(string? FileName, string? ContentType, long FileSizeBytes);

/// <summary>
/// Confirms an upload made with an upload URL. <see cref="R2Key"/> must be the key that URL was made for;
/// the size is read from the stored file, not taken from here.
/// </summary>
public sealed record ConfirmAttachmentRequest(string? R2Key, string? FriendlyName, string? ContentType, long FileSizeBytes);

/// <summary>Storage keys stay on the server; a client reads a file by its attachment id.</summary>
public sealed record AttachmentDto(Guid Id, Guid InfoSectionId, string FriendlyName, string ContentType, long FileSizeBytes);
/// <summary>Who holds a section's edit lock. <paramref name="Mine"/> is true for the caller's own lock.</summary>
public sealed record SectionLockDto(string Name, DateTimeOffset At, bool Mine);

/// <summary>
/// A section as the CALLER may see it. Staff get the working draft with its publish state and lock. Anyone
/// else gets only the published snapshot (title, body and audience as last published), and only when their
/// role may read it; nothing of the draft reaches them.
/// </summary>
public sealed record InfoSectionDto(
    Guid Id,
    Guid FactionPlanId,
    string Title,
    string? BodyMarkdown,
    int Order,
    List<AttachmentDto> Attachments,
    string Audience,
    bool InTracking,
    DateTimeOffset? PublishedAt,
    string? PublishedBy,
    bool HasUnpublishedChanges,
    SectionLockDto? Lock);

public sealed record DownloadUrlResponse(string DownloadUrl);

/// <summary>A stored file to stream back: images inline, everything else as a download.</summary>
public sealed record StoredFile(Stream Content, string ContentType, string FileName);

/// <summary>When the caller last opened this briefing, or null if they never have (B02, #1024).</summary>
public sealed record BriefingVisitDto(DateTimeOffset? LastSeenAt);
