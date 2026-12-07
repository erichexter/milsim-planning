using System.Globalization;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Send;

/// <summary>
/// When a scheduled send runs, and when the player reminder goes (#1054, boards G02 and G02b).
///
/// <para><b>THE TIME IS WORKED OUT, NOT STORED.</b> "The evening before (moves with the date)" is the
/// day before the plan's start, at 18:00 in the plan's own time zone. Every reader asks this class, so a
/// change to the event date, time or zone moves the send at once, whichever screen or tool made the
/// change. A time the sender picked is a fixed instant and does not move.</para>
///
/// <para>The zone is the plan's IANA zone, so 18:00 stays 18:00 on the wall across a daylight-saving
/// change. Adding 24 hours to a UTC time would not.</para>
/// </summary>
public static class SendSchedule
{
    public static readonly TimeOnly EveningTime = new(18, 0);
    public static readonly TimeOnly ReminderTime = new(20, 0);

    /// <summary>The start, as an instant. Null while the date, the time or the zone is not set.</summary>
    public static DateTimeOffset? Start(FactionPlan p) => p is { StartsOn: { } d, StartsAtTime: { } t, TimeZone: { Length: > 0 } z }
        ? At(d, t, z) : null;

    /// <summary>18:00 the day before the start, or null when the plan has no start yet.</summary>
    public static DateTimeOffset? EveningBefore(FactionPlan p) => p is { StartsOn: { } d, TimeZone: { Length: > 0 } z }
        ? At(d.AddDays(-1), EveningTime, z) : null;

    /// <summary>20:00 the day before the start: "download the map" (README step 7, G02).</summary>
    public static DateTimeOffset? ReminderAt(FactionPlan p) => p is { StartsOn: { } d, TimeZone: { Length: > 0 } z }
        ? At(d.AddDays(-1), ReminderTime, z) : null;

    /// <summary>When this job is due now. Null when it follows a date that is gone.</summary>
    public static DateTimeOffset? Due(SendJob job, FactionPlan plan) => job.FollowsDate ? EveningBefore(plan) : job.ScheduledFor;

    /// <summary>"Fri Dec 11, 18:00", on the plan's own clock: the words on G02 and G02b.</summary>
    public static string Label(DateTimeOffset instant, string zone) =>
        TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.FindSystemTimeZoneById(zone)).ToString("ddd MMM d, HH:mm", CultureInfo.InvariantCulture);

    public static DateTimeOffset At(DateOnly day, TimeOnly time, string zone)
    {
        TimeZoneInfo tz = TimeZoneInfo.FindSystemTimeZoneById(zone);
        DateTime local = day.ToDateTime(time, DateTimeKind.Unspecified);
        // A wall time that does not exist (spring forward) moves to the first moment after the gap.
        if (tz.IsInvalidTime(local)) local = local.AddHours(1);
        // UTC, because the database holds only offset 0.
        return new DateTimeOffset(local, tz.GetUtcOffset(local)).ToUniversalTime();
    }
}
