using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Files;

/// <summary>
/// Removes upload slots that were issued and never filled, and any stray bytes under them
/// (M0 review B2).
///
/// This is what makes the byte quota honest rather than a ratchet. A pending slot counts against its
/// plan, because otherwise a caller could reserve the whole quota and then fill it at leisure; but if
/// nothing ever swept them, a leader who abandoned a few uploads would find their plan permanently
/// short of space with no file to delete to get it back.
///
/// It also deletes bytes for a slot that was written but never confirmed onto a section or map. Those
/// files are unreachable through the API -- files are read back by attachment or map id, never by key --
/// so without this they would sit on the disk forever with nothing pointing at them.
/// </summary>
public sealed class OrphanUploadSweeper(
    IServiceProvider services,
    TimeProvider clock,
    IOptions<UploadQuotaOptions> options,
    ILogger<OrphanUploadSweeper> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        UploadQuotaOptions limits = options.Value;
        var every = TimeSpan.FromMinutes(Math.Max(1, limits.SweepIntervalMinutes));

        // A first pass shortly after start-up, then on the interval. Not immediately: start-up is busy
        // enough, and nothing here is urgent to the second.
        using PeriodicTimer timer = new(every);
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
            do
            {
                await SweepOnceAsync(limits, stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    /// <summary>One pass. Internal so a test can run it without waiting for the timer.</summary>
    internal async Task SweepOnceAsync(UploadQuotaOptions limits, CancellationToken ct)
    {
        try
        {
            using IServiceScope scope = services.CreateScope();
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            LocalFileService files = scope.ServiceProvider.GetRequiredService<LocalFileService>();

            DateTimeOffset cutoff = clock.GetUtcNow().AddHours(-Math.Max(1, limits.OrphanSweepAfterHours));

            List<UploadSlot> stale = await db.UploadSlots
                .Where(u => u.UsedAt == null && u.IssuedAt < cutoff)
                .Take(500)                      // bounded, so one pass cannot run for minutes
                .ToListAsync(ct);

            if (stale.Count == 0) return;

            foreach (UploadSlot slot in stale)
            {
                // A slot can hold bytes without being marked used, if the write landed and the request
                // then failed. Remove those too.
                files.Delete(LocalFileService.Key(slot.FactionPlanId, slot.ResourceId, slot.Id, slot.FileName));
            }

            db.UploadSlots.RemoveRange(stale);
            await db.SaveChangesAsync(ct);

            log.LogInformation("Swept {Count} unused upload slots issued before {Cutoff:o}", stale.Count, cutoff);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // A failed sweep must never take the API down with it; the next pass tries again.
            log.LogWarning(ex, "Upload slot sweep failed");
        }
    }
}
