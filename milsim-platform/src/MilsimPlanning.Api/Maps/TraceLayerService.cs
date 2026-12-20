using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Briefing;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Files;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Maps;

public sealed record TracePinDto(double X, double Y, int LatE7, int LonE7);

/// <summary>
/// The trace layer as the editor reads it. <c>planningOnly</c> and <c>sendsToTracking</c> are fixed:
/// they are there so the editor (and anyone reading the API) never has to guess.
/// </summary>
public sealed record TraceLayerDto(
    Guid Id, string FileName, string ContentType, long SizeBytes, string Status, string? Error,
    int ImageWidth, int ImageHeight, IReadOnlyList<TracePinDto> Pins, int OpacityPct,
    int MinZoom, int MaxZoom, double[][]? Corners, int Version, bool PlanningOnly, bool SendsToTracking);

public sealed record TracePinsIn(List<TracePinDto>? Pins);
public sealed record TraceOpacityIn(int OpacityPct);

/// <summary>The trace worker's in-box: plan ids whose layer has work to do.</summary>
public sealed class TraceQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });
    public void Enqueue(Guid planId) => _channel.Writer.TryWrite(planId);
    public ChannelReader<Guid> Reader => _channel.Reader;
}

/// <summary>Renders page 1 of a PDF or a picture. An interface so a test can stand in a slow one.</summary>
public interface ITraceRasterizer
{
    TracePage Render(byte[] source);
}

public sealed class TraceRasterizer : ITraceRasterizer
{
    public TracePage Render(byte[] source) => TraceRenderer.Render(source);
}

/// <summary>
/// The PDF trace layer (MP2, #1029, review 2 M9): upload the event's field map, pin three spots on
/// Satellite, trace the AO over it. Staff only, like the editor, and PLANNING ONLY: nothing here is
/// in a Tracking-shaped table or wire shape, so Send to Tracking cannot carry it.
///
/// <para>The request only stores the upload and the pins. The work (render, then cut tiles) runs on
/// <see cref="TraceWorker"/>, off the request thread and under a time limit, so a slow or hostile PDF
/// holds up nobody's page.</para>
/// </summary>
public sealed class TraceLayerService(AppDbContext db, IPlanAccess access, IActivityLog activity, LocalFileService files, TraceQueue queue, TimeProvider clock, UploadSlotService slots, ICurrentUser me)
{
    public const string SourceName = "source", PageName = "page.jpg";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<TraceLayerDto?> GetAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        MapTraceLayer? t = await db.MapTraceLayers.AsNoTracking().FirstOrDefaultAsync(x => x.FactionPlanId == planId, ct);
        return t is null ? null : ToDto(t);
    }

    /// <summary>
    /// Stores the upload and queues it. The type comes from the file's first bytes, not from what the
    /// browser says: a renamed file is caught here, before PDFium or Skia ever sees it.
    /// </summary>
    public async Task<TraceLayerDto> UploadAsync(Guid planId, Stream body, string? fileName, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        using var buffer = new MemoryStream();
        await CopyCappedAsync(body, buffer, LocalFileService.MaxTraceFileBytes, ct);
        byte[] bytes = buffer.ToArray();
        if (bytes.Length == 0) throw Problems.Invalid("noFile", "Choose the event's map: a PDF, PNG or JPEG.");
        (string type, string ext) = TraceRenderer.IsPdf(bytes) ? ("application/pdf", "pdf")
            : TraceRenderer.IsPng(bytes) ? ("image/png", "png")
            : TraceRenderer.IsJpeg(bytes) ? ("image/jpeg", "jpg")
            : throw Problems.Invalid("badTraceFile", "The trace layer takes a PDF, PNG or JPEG.");

        MapTraceLayer? t = await db.MapTraceLayers.FirstOrDefaultAsync(x => x.FactionPlanId == planId, ct);
        // The quota, before any byte is written (#1252). A replacement frees what the old layer held, so
        // only the growth is asked for. This path used to skip the quota altogether.
        await slots.CheckRoomAsync(planId, Math.Max(0, bytes.Length - (t?.StoredBytes ?? 0)), ct);
        var old = t is null ? [] : new[] { t.SourceFolder, t.ImageFolder, t.TilesFolder };
        DateTimeOffset now = clock.GetUtcNow();
        if (t is null)
        {
            t = new MapTraceLayer { FactionPlanId = planId, CreatedAt = now };
            db.MapTraceLayers.Add(t);
        }
        t.FileName = LocalFileService.SafeFileName(fileName);
        t.ContentType = type;
        t.SizeBytes = bytes.Length;
        t.StoredBytes = bytes.Length;
        t.UploadedByAccountId = me.AccountId;
        t.SourceFolder = Guid.NewGuid();
        t.Status = TraceStatus.Converting;
        t.Error = null;
        t.ImageFolder = null; t.ImageWidth = 0; t.ImageHeight = 0;
        t.PinsJson = null; t.TilesFolder = null; t.CornersJson = null; t.MinZoom = 0; t.MaxZoom = 0;
        t.Version++;
        t.UpdatedAt = now;

        await files.SaveAsync(LocalFileService.Key(planId, t.Id, t.SourceFolder, $"{SourceName}.{ext}"), new MemoryStream(bytes), ct);
        activity.Record(planId, "map.traceUploaded", t.FileName);
        await db.SaveChangesAsync(ct);
        foreach (Guid? f in old) if (f is { } folder) files.DeleteFolder(planId, t.Id, folder);
        queue.Enqueue(planId);
        return ToDto(t);
    }

    /// <summary>The page as a picture, for placing the pins.</summary>
    public async Task<StoredFile> ImageAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        MapTraceLayer t = await db.MapTraceLayers.AsNoTracking().FirstOrDefaultAsync(x => x.FactionPlanId == planId, ct) ?? throw Problems.NotFound("trace layer");
        if (t.ImageFolder is not { } folder) throw Problems.NotFound("trace image");
        Stream s = files.OpenRead(LocalFileService.Key(planId, t.Id, folder, PageName)) ?? throw Problems.NotFound("trace image");
        return new StoredFile(s, "image/jpeg", PageName);
    }

    /// <summary>Checks the fit now, so a bad pin is refused at once with its reason; the tiles follow on the worker.</summary>
    public async Task<TraceLayerDto> SetPinsAsync(Guid planId, TracePinsIn req, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        MapTraceLayer t = await db.MapTraceLayers.FirstOrDefaultAsync(x => x.FactionPlanId == planId, ct) ?? throw Problems.NotFound("trace layer");
        if (t.ImageFolder is null) throw new ApiProblemException(409, "traceNotReady", "The field map is still being converted. Place the pins when it shows.");
        List<TracePin> pins = (req.Pins ?? []).Select(p => new TracePin(p.X, p.Y, p.LatE7, p.LonE7)).ToList();
        TraceFit.Solve(pins, t.ImageWidth, t.ImageHeight);

        t.PinsJson = JsonSerializer.Serialize(pins, Json);
        t.Status = TraceStatus.Tiling;
        t.Error = null;
        t.Version++;
        t.UpdatedAt = clock.GetUtcNow();
        activity.Record(planId, "map.tracePinned", t.FileName);
        await db.SaveChangesAsync(ct);
        queue.Enqueue(planId);
        return ToDto(t);
    }

    public async Task<TraceLayerDto> SetOpacityAsync(Guid planId, TraceOpacityIn req, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        MapTraceLayer t = await db.MapTraceLayers.FirstOrDefaultAsync(x => x.FactionPlanId == planId, ct) ?? throw Problems.NotFound("trace layer");
        t.OpacityPct = Math.Clamp(req.OpacityPct, 0, 100);
        t.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return ToDto(t);
    }

    public async Task DeleteAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        MapTraceLayer t = await db.MapTraceLayers.FirstOrDefaultAsync(x => x.FactionPlanId == planId, ct) ?? throw Problems.NotFound("trace layer");
        db.MapTraceLayers.Remove(t);
        activity.Record(planId, "map.traceRemoved", t.FileName);
        await db.SaveChangesAsync(ct);
        foreach (Guid? f in new[] { t.SourceFolder, t.ImageFolder, t.TilesFolder }) if (f is { } folder) files.DeleteFolder(planId, t.Id, folder);
    }

    /// <summary>One tile, or null for a tile the layer does not cover (the map draws nothing there).</summary>
    public async Task<Stream?> TileAsync(Guid planId, int z, long x, long y, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        MapTraceLayer? t = await db.MapTraceLayers.AsNoTracking().FirstOrDefaultAsync(l => l.FactionPlanId == planId, ct);
        if (t?.TilesFolder is not { } folder || z < t.MinZoom || z > t.MaxZoom || x < 0 || y < 0) return null;
        return files.OpenRead(LocalFileService.Key(planId, t.Id, folder, TileName(z, x, y)));
    }

    public static string TileName(int z, long x, long y) => $"t-{z}-{x}-{y}.png";

    private static async Task CopyCappedAsync(Stream from, Stream to, long max, CancellationToken ct)
    {
        byte[] buf = new byte[81920];
        long total = 0;
        int n;
        while ((n = await from.ReadAsync(buf, ct)) > 0)
        {
            total += n;
            if (total > max) throw new ApiProblemException(413, "fileTooLarge", $"The file is over {max / (1024 * 1024)} MB.");
            await to.WriteAsync(buf.AsMemory(0, n), ct);
        }
    }

    public static TraceLayerDto ToDto(MapTraceLayer t) => new(
        t.Id, t.FileName, t.ContentType, t.SizeBytes,
        t.Status switch
        {
            TraceStatus.Converting => "converting", TraceStatus.NeedsPins => "needsPins", TraceStatus.Tiling => "tiling",
            TraceStatus.Ready => "ready", _ => "failed",
        },
        t.Error, t.ImageWidth, t.ImageHeight,
        t.PinsJson is null ? [] : JsonSerializer.Deserialize<List<TracePin>>(t.PinsJson, Json)!.Select(p => new TracePinDto(p.X, p.Y, p.LatE7, p.LonE7)).ToList(),
        t.OpacityPct, t.MinZoom, t.MaxZoom,
        t.CornersJson is null ? null : JsonSerializer.Deserialize<double[][]>(t.CornersJson, Json),
        t.Version, PlanningOnly: true, SendsToTracking: false);
}
