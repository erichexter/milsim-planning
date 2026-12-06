namespace MilsimPlanning.Api.Files;

/// <summary>
/// Limits on stored files (M0 review B2). Bound from the <c>Uploads</c> configuration section, so a
/// deployment can tighten them without a code change.
/// </summary>
public sealed class UploadQuotaOptions
{
    public const string Section = "Uploads";

    /// <summary>
    /// Bytes one plan may hold, counting files already stored AND slots issued but not yet used. Wolf set
    /// this at 500 MB: a briefing with maps and photographs is a few tens of megabytes, so it is generous
    /// for the real case and still far from a disk.
    /// </summary>
    public long MaxBytesPerPlan { get; set; } = 500L * 1024 * 1024;

    /// <summary>
    /// Bytes one account may hold across every plan it is staff of. Deliberately less than the plan quota
    /// times the plan cap: the plan limit alone would let one account with fifty plans hold 25 GB.
    /// </summary>
    public long MaxBytesPerAccount { get; set; } = 1024L * 1024 * 1024;

    /// <summary>How long an issued slot may be used for. A browser uploads within seconds of asking.</summary>
    public int SlotLifetimeMinutes { get; set; } = 60;

    /// <summary>
    /// How long an unused slot is kept before it is swept. Longer than the lifetime above, so a slot that
    /// expired is still visible for a while rather than vanishing the moment it goes stale.
    /// </summary>
    public int OrphanSweepAfterHours { get; set; } = 24;

    /// <summary>How often the sweeper runs.</summary>
    public int SweepIntervalMinutes { get; set; } = 60;
}
