namespace MilsimPlanning.Api.Radio;

/// <summary>One channel a leader may pick: its id (<c>FRS3</c>), its label (<c>FRS 3</c>) and its frequency.</summary>
public sealed record RadioChannel(
    string Id,
    string Service,
    int Number,
    decimal FrequencyMHz,
    /// <summary>True when the service needs an operator licence (GMRS in the US).</summary>
    bool NeedsLicense,
    /// <summary>True for the low-power channels (FRS 8 to 14, 0.5 W).</summary>
    bool LowPower,
    /// <summary>Channel bandwidth in kHz: 12.5 (narrow) or 25 (wide).</summary>
    decimal BandwidthKHz)
{
    public string Label => $"{Service} {Number}";
}

/// <summary>A region and the licence-free or lightly licensed channels players may use there (Q14).</summary>
public sealed record RadioRegion(string Id, string Name, IReadOnlyList<RadioChannel> Channels, string Note);

/// <summary>
/// The legal channel lists (CM2, Q14). Only these can be put on a net: the old FrequencyService let a
/// leader type any frequency, and a plan that hands 200 players an illegal channel is the leader's
/// problem the first time somebody official listens.
///
/// <para><b>FREQUENCIES, NOT LABELS, DECIDE A CONFLICT.</b> FRS and GMRS share their 22 frequencies:
/// FRS 3 and GMRS 3 are the same 462.6125 MHz, so two nets on them talk over each other even though
/// the labels differ. Every comparison here is on <see cref="RadioChannel.FrequencyMHz"/>.</para>
///
/// <para>Sources: 47 CFR 95.1763 (FRS), 95.1763 and 95.1767 (GMRS shared simplex channels),
/// 95.2763 (MURS), and ECC Decision (15)05 for PMR446. Repeater inputs and licensed amateur bands are
/// not offered: the board says turning those on is a separate, warned decision.</para>
/// </summary>
public static class RadioChannels
{
    /// <summary>FRS and GMRS 1-22, in MHz. 1-7 and 15-22 are the 462 MHz channels; 8-14 are 467 MHz.</summary>
    private static readonly decimal[] Shared22 =
    [
        462.5625m, 462.5875m, 462.6125m, 462.6375m, 462.6625m, 462.6875m, 462.7125m,
        467.5625m, 467.5875m, 467.6125m, 467.6375m, 467.6625m, 467.6875m, 467.7125m,
        462.5500m, 462.5750m, 462.6000m, 462.6250m, 462.6500m, 462.6750m, 462.7000m, 462.7250m,
    ];

    private static readonly decimal[] Murs = [151.820m, 151.880m, 151.940m, 154.570m, 154.600m];

    public static readonly RadioRegion Us = new(
        "US",
        "United States",
        [
            .. Shared22.Select((f, i) => new RadioChannel($"FRS{i + 1}", "FRS", i + 1, f, false, i is >= 7 and <= 13, 12.5m)),
            .. Shared22.Select((f, i) => new RadioChannel($"GMRS{i + 1}", "GMRS", i + 1, f, true, i is >= 7 and <= 13,
                i is >= 7 and <= 13 ? 12.5m : 25m)),
            // MURS 1-3 are narrow; 4 and 5 may be wide.
            .. Murs.Select((f, i) => new RadioChannel($"MURS{i + 1}", "MURS", i + 1, f, false, false, i < 3 ? 12.5m : 25m)),
        ],
        "GMRS needs a license (one per family, covers the whole family). FRS 8-14 are low power. MURS needs no license.");

    public static readonly RadioRegion Eu = new(
        "EU",
        "Europe",
        [.. Enumerable.Range(1, 16).Select(n => new RadioChannel($"PMR{n}", "PMR446", n, 446.00625m + 0.0125m * (n - 1), false, true, 12.5m))],
        "PMR446 needs no license: 0.5 W radios with a fixed antenna only.");

    public static readonly IReadOnlyList<RadioRegion> Regions = [Us, Eu];

    public static RadioRegion? Region(string? id) =>
        Regions.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The channel with this id in this region, or null: a channel from another region is not legal here.</summary>
    public static RadioChannel? Find(RadioRegion region, string? id) =>
        region.Channels.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
}
