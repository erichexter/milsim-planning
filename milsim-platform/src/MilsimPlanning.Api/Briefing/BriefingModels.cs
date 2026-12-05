namespace MilsimPlanning.Api.Briefing;

public sealed record CreateInfoSectionRequest(string? Title, string? BodyMarkdown);
public sealed record UpdateInfoSectionRequest(string? Title, string? BodyMarkdown);
public sealed record ReorderSectionsRequest(List<Guid>? OrderedIds);
public sealed record UploadUrlRequest(string? FileName, string? ContentType, long FileSizeBytes);

/// <summary>
/// Confirms an upload made with an upload URL. <see cref="R2Key"/> must be the key that URL was made for;
/// the size is read from the stored file, not taken from here.
/// </summary>
public sealed record ConfirmAttachmentRequest(string? R2Key, string? FriendlyName, string? ContentType, long FileSizeBytes);

/// <summary>Storage keys stay on the server; a client reads a file by its attachment id.</summary>
public sealed record AttachmentDto(Guid Id, Guid InfoSectionId, string FriendlyName, string ContentType, long FileSizeBytes);
public sealed record InfoSectionDto(Guid Id, Guid FactionPlanId, string Title, string? BodyMarkdown, int Order, List<AttachmentDto> Attachments);

public sealed record DownloadUrlResponse(string DownloadUrl);

/// <summary>A stored file to stream back: images inline, everything else as a download.</summary>
public sealed record StoredFile(Stream Content, string ContentType, string FileName);
