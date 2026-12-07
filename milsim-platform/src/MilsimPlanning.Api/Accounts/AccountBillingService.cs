using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Accounts;

/// <summary>
/// The "This year" tiles on S02 (#1012). Real counts from the person's own sides, never placeholders:
/// a leader must not read a number here that the product cannot stand behind.
/// </summary>
/// <param name="SidesPlanned">Sides this account made this calendar year.</param>
/// <param name="LargestSidePlayers">The headcount of the person's biggest side, 0 when they have none.</param>
/// <param name="LargestSideName">The side that headcount belongs to, null when they have none.</param>
/// <param name="FilesStoredBytes">Briefing and map files stored across the person's sides.</param>
public sealed record AccountBillingView(int SidesPlanned, int LargestSidePlayers, string? LargestSideName, long FilesStoredBytes);

/// <summary>Plan and billing (#1012, board S02). Beta is free, so this is only the usage summary.</summary>
public sealed class AccountBillingService(AppDbContext db, ICurrentUser me, TimeProvider clock)
{
    public async Task<AccountBillingView> GetAsync(CancellationToken ct)
    {
        Guid accountId = me.AccountId;

        List<Guid> ownedPlanIds = await db.FactionStaff
            .Where(s => s.AccountId == accountId && s.Role == StaffRole.Owner)
            .Select(s => s.FactionPlanId)
            .ToListAsync(ct);

        if (ownedPlanIds.Count == 0) return new AccountBillingView(0, 0, null, 0);

        int year = clock.GetUtcNow().Year;
        var yearStart = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var nextYear = yearStart.AddYears(1);

        int sidesPlanned = await db.FactionPlans
            .CountAsync(p => ownedPlanIds.Contains(p.Id) && p.CreatedAt >= yearStart && p.CreatedAt < nextYear, ct);

        // The headcount per side: people who hold a place, the same rule the overview counts by.
        var perSide = await db.EventPlayers
            .Where(p => ownedPlanIds.Contains(p.FactionPlanId)
                        && (p.Status == RosterStatus.OnTheSide || p.Status == RosterStatus.Offered))
            .GroupBy(p => p.FactionPlanId)
            .Select(g => new { PlanId = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var top = perSide.OrderByDescending(x => x.Count).FirstOrDefault();
        string? largestName = top is null
            ? null
            : await db.FactionPlans.Where(p => p.Id == top.PlanId).Select(p => p.ShortName ?? p.SideName).FirstAsync(ct);

        long filesStored = await db.UploadSlots
            .Where(u => ownedPlanIds.Contains(u.FactionPlanId) && u.UsedAt != null)
            .SumAsync(u => u.Bytes ?? 0L, ct);

        return new AccountBillingView(sidesPlanned, top?.Count ?? 0, largestName, filesStored);
    }
}
