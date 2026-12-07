namespace MilsimPlanning.Api.Maps;

public sealed record CreateExternalMapLinkRequest(string? ExternalUrl, string? Instructions, string? FriendlyName);
public sealed record CreateMapFileRequest(string? FileName, string? ContentType, long FileSizeBytes, string? FriendlyName, string? Instructions);
public sealed record ConfirmMapFileRequest(string? R2Key, string? ContentType, long FileSizeBytes);

/// <summary>A map link or file. Storage keys stay on the server; a file is read by the resource id.</summary>
public sealed record MapResourceDto(
    Guid Id,
    Guid FactionPlanId,
    string? ExternalUrl,
    string? Instructions,
    string? FriendlyName,
    string? ContentType,
    int Order,
    bool IsFile,
    long? SizeBytes = null);
