namespace MilsimPlanning.Api.Data.Entities;

/// <summary>Where a trace layer is in its life: converting, waiting for pins, cutting tiles, ready, or failed.</summary>
public enum TraceStatus
{
    Converting = 0,
    NeedsPins = 1,
    Tiling = 2,
    Ready = 3,
    Failed = 4,
}

/// <summary>
/// The event's own field map, traced under Satellite (MP2, #1029, review 2 M9). One per side.
///
/// <para><b>PLANNING ONLY. IT IS NOT SHAPED LIKE TRACKING ON PURPOSE.</b> The Tracking-shaped tables
/// (MapFeatures.cs) are what Send to Tracking copies. This is its own table with no Tracking twin, so
/// no copy of those tables can carry it by accident. The leader draws the AO from it; the AO is sent,
/// the trace is not.</para>
///
/// <para>Files live under <c>plans/{plan}/{this id}/{folder}/…</c>: the uploaded source, the page as
/// an image (<see cref="ImageFolder"/>), and the tiles cut after the pins are placed
/// (<see cref="TilesFolder"/>). A new upload or new pins write a new folder, so a tile is never
/// overwritten while somebody is looking at it.</para>
/// </summary>
public class MapTraceLayer
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactionPlanId { get; set; }

    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }

    /// <summary>
    /// Every byte this layer holds on disk: the source, the page image and all tiles (#1252). The
    /// quota counts this. It was <see cref="SizeBytes"/> only, so up to 4,000 tiles counted against no limit.
    /// </summary>
    public long StoredBytes { get; set; }

    /// <summary>Who uploaded it, so the per-account quota can count it. Null for a row older than #1252.</summary>
    public Guid? UploadedByAccountId { get; set; }
    public Guid SourceFolder { get; set; }

    public TraceStatus Status { get; set; }
    public string? Error { get; set; }

    /// <summary>The page (or picture) as a JPEG, at most 4096 px on its long side.</summary>
    public Guid? ImageFolder { get; set; }
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }

    /// <summary>Three pins, JSON: [{ x, y, latE7, lonE7 }] with x and y in image pixels.</summary>
    public string? PinsJson { get; set; }

    public Guid? TilesFolder { get; set; }
    public int MinZoom { get; set; }
    public int MaxZoom { get; set; }

    /// <summary>The image's four corners on the map, JSON [[lon, lat] × 4], NW, NE, SE, SW. For the outline.</summary>
    public string? CornersJson { get; set; }

    public int OpacityPct { get; set; } = 50;

    /// <summary>Goes up on each new upload or fit, so a browser never shows a stale cached tile.</summary>
    public int Version { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
