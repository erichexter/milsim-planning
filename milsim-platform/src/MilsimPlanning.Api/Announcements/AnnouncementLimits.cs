namespace MilsimPlanning.Api.Announcements;

/// <summary>
/// How much mail one plan may send in a day (M0 review M2). Bound from the <c>Announcements</c>
/// configuration section.
///
/// Before this, announcements and roster-decision emails were bounded only by the global 300 requests a
/// minute, which is not a volume limit in any useful sense. The abuse is not noisy: a spammer pastes a
/// list of scraped addresses into a roster, and every person who later confirms with Planning for a
/// perfectly good reason becomes a recipient they can then mail free text to, from the same sending
/// domain BLUFOR Tracking uses for password resets. The reputation of that domain is the asset at risk,
/// and it is shared with every other plan.
/// </summary>
public sealed class AnnouncementLimits
{
    public const string Section = "Announcements";

    /// <summary>
    /// Announcements one plan may send in a day. A real game needs a handful: the plan is published, the
    /// start moves, the weather turns. Anything beyond that is a mailing list, not a briefing.
    /// </summary>
    public int MaxPerPlanPerDay { get; set; } = 10;

    /// <summary>
    /// Recipient-emails one plan may generate in a day, counted across announcements and decisions.
    /// A 200-player side sending ten announcements is 2,000 emails, so this is the limit that actually
    /// binds on a large plan while leaving a small one free.
    /// </summary>
    public int MaxRecipientsPerPlanPerDay { get; set; } = 2_000;

    /// <summary>Roster-decision emails one plan may send in a day (approvals and refusals).</summary>
    public int MaxDecisionsPerPlanPerDay { get; set; } = 200;

    /// <summary>The window the counters look back over.</summary>
    public int WindowHours { get; set; } = 24;

    /// <summary>
    /// Plans exempt from the recipient cap, set by whoever runs the deployment.
    ///
    /// A side with more players than <see cref="MaxRecipientsPerPlanPerDay"/> would otherwise never be
    /// able to send a single announcement, and "your game is too big to talk to" is not an answer. The
    /// leader cannot grant this to themselves: it is deliberately deploy configuration.
    /// </summary>
    public IList<Guid> UnlimitedRecipientPlanIds { get; set; } = [];
}
