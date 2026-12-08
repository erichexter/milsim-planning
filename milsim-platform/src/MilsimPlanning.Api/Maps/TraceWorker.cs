using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Files;

namespace MilsimPlanning.Api.Maps;

/// <summary>
/// Does the trace layer's slow work off the request thread (#1029): renders the upload, then cuts
/// the tiles after the pins are placed. One layer at a time, from <see cref="TraceQueue"/>.
///
/// <para><b>THE TIME LIMITS.</b> Cutting tiles checks a cancellation token between tiles, so it
/// stops when its limit runs out. Rendering a PDF is one native call into PDFium, which cannot be
/// stopped from outside, so it runs on its own thread and the worker stops WAITING for it at the
/// limit: the layer is marked failed and the queue moves on. A PDF that never finishes costs one
/// parked thread, not the server. The upload cap (10 MB) and the page cap (page 1, at most 4096 px)
/// keep a normal render far below the limit.</para>
///
/// <para><b>A NEWER UPLOAD WINS.</b> Each piece of work notes the layer's version when it starts and
/// saves only if the version is still the same; otherwise its files are thrown away.</para>
///
/// <para>At start-up it picks up every layer left converting or tiling, so a restart loses nothing.</para>
/// </summary>
public sealed class TraceWorker(IServiceProvider services, TraceQueue queue, ITraceRasterizer rasterizer, TraceRenderGate gate, IConfiguration config,
    TimeProvider clock, ILogger<TraceWorker> log, Microsoft.Extensions.Options.IOptions<UploadQuotaOptions> quota) : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private TimeSpan RenderLimit => TimeSpan.FromSeconds(config.GetValue("Trace:RenderSeconds", 30.0));
    private TimeSpan TileLimit => TimeSpan.FromSeconds(config.GetValue("Trace:TileSeconds", 120.0));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using (IServiceScope scope = services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                foreach (Guid plan in await db.MapTraceLayers.Where(t => t.Status == TraceStatus.Converting || t.Status == TraceStatus.Tiling)
                             .Select(t => t.FactionPlanId).ToListAsync(stoppingToken))
                    queue.Enqueue(plan);
            }
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            log.LogWarning(ex, "Trace worker: could not pick up unfinished layers at start-up");
        }

        await foreach (Guid planId in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try { await ProcessAsync(planId, stoppingToken); }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogError(ex, "Trace worker failed on plan {PlanId}", planId);
                await FailAsync(planId, null, "The field map could not be processed. Upload it again.", stoppingToken);
            }
        }
    }

    public async Task ProcessAsync(Guid planId, CancellationToken ct)
    {
        using IServiceScope scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var files = scope.ServiceProvider.GetRequiredService<LocalFileService>();
        MapTraceLayer? t = await db.MapTraceLayers.AsNoTracking().FirstOrDefaultAsync(x => x.FactionPlanId == planId, ct);
        if (t is null) return;
        if (t.Status == TraceStatus.Converting) await ConvertAsync(t, files, ct);
        else if (t.Status == TraceStatus.Tiling)
        {
            // What is left of the plan's space once the other files are counted (#1252). The tiles are the
            // big part of a layer, and they used to be written with no limit at all.
            long room = await UploadSlotService.PlanRoomExceptTraceAsync(db, quota.Value, clock, planId, ct);
            await TileAsync(t, files, room, ct);
        }
    }

    private async Task ConvertAsync(MapTraceLayer t, LocalFileService files, CancellationToken ct)
    {
        string ext = t.ContentType switch { "application/pdf" => "pdf", "image/png" => "png", _ => "jpg" };
        byte[] source = await ReadAsync(files, LocalFileService.Key(t.FactionPlanId, t.Id, t.SourceFolder, $"{TraceLayerService.SourceName}.{ext}"), ct);

        /* A render that blew its time limit is abandoned, not stopped: PDFium is native and keeps
         * its thread and its CPU until it returns. So the slot is taken here and given back ONLY by
         * that thread, when the native call really ends. With the gate full (hung renders included),
         * no new render starts; the leader is told to try later. wolf-prime runs live services. */
        if (!gate.TryEnter())
        {
            log.LogWarning("Trace render refused for plan {PlanId}: {InFlight} render(s) still running, the cap is {Max}",
                t.FactionPlanId, gate.InFlight, gate.Max);
            await FailAsync(t.FactionPlanId, t.Version, TraceRenderGate.BusyMessage, ct);
            return;
        }
        Task<TracePage> render = Task.Factory.StartNew(() =>
        {
            try { return rasterizer.Render(source); }
            finally { gate.Exit(); }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        // Wall-clock on purpose: a time limit is about real seconds, not the app's (testable) clock.
        Task winner = await Task.WhenAny(render, Task.Delay(RenderLimit, ct));
        if (winner != render)
        {
            _ = render.ContinueWith(r => log.LogWarning(r.Exception, "A timed-out trace render ended late"), TaskContinuationOptions.OnlyOnFaulted);
            await FailAsync(t.FactionPlanId, t.Version, $"The file took too long to open (over {RenderLimit.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s). Export the map again, or upload it as a PNG or JPEG.", ct);
            return;
        }
        TracePage page;
        try { page = await render; }
        catch (TraceFileException ex) { await FailAsync(t.FactionPlanId, t.Version, ex.Message, ct); return; }

        Guid folder = Guid.NewGuid();
        await files.SaveAsync(LocalFileService.Key(t.FactionPlanId, t.Id, folder, TraceLayerService.PageName), new MemoryStream(page.Jpeg), ct);
        bool saved = await SaveIfCurrentAsync(t.FactionPlanId, t.Version, row =>
        {
            row.ImageFolder = folder;
            row.ImageWidth = page.Width;
            row.ImageHeight = page.Height;
            row.StoredBytes = t.SizeBytes + page.Jpeg.Length;
            row.Status = TraceStatus.NeedsPins;
        }, ct);
        if (!saved) files.DeleteFolder(t.FactionPlanId, t.Id, folder);
    }

    private async Task TileAsync(MapTraceLayer t, LocalFileService files, long planRoom, CancellationToken ct)
    {
        var pins = JsonSerializer.Deserialize<List<TracePin>>(t.PinsJson!, Json)!;
        TraceFit fit = TraceFit.Solve(pins, t.ImageWidth, t.ImageHeight);
        byte[] page = await ReadAsync(files, LocalFileService.Key(t.FactionPlanId, t.Id, t.ImageFolder!.Value, TraceLayerService.PageName), ct);
        (int min, int max) = TraceRenderer.Zooms(fit, t.ImageWidth, t.ImageHeight);

        Guid folder = Guid.NewGuid();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TileLimit);
        long tileBytes = 0, budget = planRoom - t.SizeBytes - page.Length;
        bool overQuota = false;
        try
        {
            await Task.Factory.StartNew(async () =>
            {
                foreach (TraceTile tile in TraceRenderer.Tiles(page, fit, t.ImageWidth, t.ImageHeight, min, max, limit.Token))
                {
                    tileBytes += tile.Png.Length;
                    if (tileBytes > budget) { overQuota = true; return; }
                    await files.SaveAsync(LocalFileService.Key(t.FactionPlanId, t.Id, folder, TraceLayerService.TileName(tile.Z, tile.X, tile.Y)),
                        new MemoryStream(tile.Png), limit.Token);
                }
            }, limit.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            files.DeleteFolder(t.FactionPlanId, t.Id, folder);
            await FailAsync(t.FactionPlanId, t.Version, "Cutting the tiles took too long. Try a smaller map.", ct);
            return;
        }

        if (overQuota)
        {
            files.DeleteFolder(t.FactionPlanId, t.Id, folder);
            await FailAsync(t.FactionPlanId, t.Version, "The tiles do not fit in this plan's file space. Remove a file, or use a smaller map.", ct);
            return;
        }

        double[][] corners = TraceRenderer.Corners(fit, t.ImageWidth, t.ImageHeight)
            .Select(c => TraceFit.LatLon(c.U, c.V)).Select(ll => new[] { Math.Round(ll.Lon, 7), Math.Round(ll.Lat, 7) }).ToArray();
        Guid? oldTiles = null;
        bool saved = await SaveIfCurrentAsync(t.FactionPlanId, t.Version, row =>
        {
            oldTiles = row.TilesFolder;
            row.TilesFolder = folder;
            row.MinZoom = min;
            row.MaxZoom = max;
            row.CornersJson = JsonSerializer.Serialize(corners, Json);
            row.StoredBytes = t.SizeBytes + page.Length + tileBytes;
            row.Status = TraceStatus.Ready;
        }, ct);
        if (!saved) files.DeleteFolder(t.FactionPlanId, t.Id, folder);
        else if (oldTiles is { } old && old != folder) files.DeleteFolder(t.FactionPlanId, t.Id, old);
    }

    private async Task<bool> SaveIfCurrentAsync(Guid planId, int version, Action<MapTraceLayer> change, CancellationToken ct)
    {
        using IServiceScope scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        MapTraceLayer? row = await db.MapTraceLayers.FirstOrDefaultAsync(x => x.FactionPlanId == planId, ct);
        if (row is null || row.Version != version) return false;
        change(row);
        row.Error = null;
        row.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task FailAsync(Guid planId, int? version, string message, CancellationToken ct)
    {
        using IServiceScope scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        MapTraceLayer? row = await db.MapTraceLayers.FirstOrDefaultAsync(x => x.FactionPlanId == planId, ct);
        if (row is null || (version is { } v && row.Version != v)) return;
        row.Status = TraceStatus.Failed;
        row.Error = message.Length > 500 ? message[..500] : message;
        row.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }

    private static async Task<byte[]> ReadAsync(LocalFileService files, string key, CancellationToken ct)
    {
        await using Stream s = files.OpenRead(key) ?? throw new TraceFileException("The uploaded file is missing. Upload it again.");
        using var ms = new MemoryStream();
        await s.CopyToAsync(ms, ct);
        return ms.ToArray();
    }
}

/// <summary>
/// How many renders may be running at once, counting the ones the worker gave up waiting for
/// (#1173 review). One per Planning process (a DI singleton: one host per process in production,
/// and a fresh one per test host, where a static would leak a hung test render into other tests).
/// </summary>
public sealed class TraceRenderGate(IConfiguration config)
{
    public const string BusyMessage = "BLUFOR is still working on another map. Try the upload again in a few minutes.";

    private int _inFlight;

    public int Max { get; } = Math.Max(1, config.GetValue("Trace:MaxRenders", 1));

    public int InFlight => Volatile.Read(ref _inFlight);

    public bool TryEnter()
    {
        if (Interlocked.Increment(ref _inFlight) <= Max) return true;
        Interlocked.Decrement(ref _inFlight);
        return false;
    }

    public void Exit() => Interlocked.Decrement(ref _inFlight);
}
