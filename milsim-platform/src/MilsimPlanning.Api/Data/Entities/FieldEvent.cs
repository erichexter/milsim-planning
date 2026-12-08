namespace MilsimPlanning.Api.Data.Entities;

/*
 * ONE YEAR'S EVENT AT A FIELD (path B, M3, #1088, board K01).
 *
 * Two plans, one sign-up. Each side is an ordinary FactionPlan with FieldEventId set, so the faction
 * tools (briefing, map, radio, send to Tracking) work on a side unchanged. This row holds only what
 * belongs to the event as a whole: the date and hours, the sign-up questions, and whether last year's
 * players get an email when sign-up is published.
 *
 * NOTHING IS EMAILED WHEN THIS ROW IS MADE. K01 says so: "Nothing is emailed until you publish." The
 * flag below is a choice kept for the publish step (K03); creating or copying an event sends nothing.
 *
 * PLAYERS ARE NEVER COPIED. Each player said yes to one year. The copy brings the sides, the briefing
 * and the questions, and CopiedFromId lets the publish step find last year's players to ask again.
 */
public class FieldEvent
{
    public Guid Id { get; set; }

    /// <summary>The field. Null after the field is deleted: the event and its plans stay, as in #1087.</summary>
    public Guid? FieldId { get; set; }

    public string Name { get; set; } = null!;
    public DateOnly StartsOn { get; set; }
    /// <summary>The hours of play, local to <see cref="TimeZone"/>. K01: "10:00 – 15:00 Central".</summary>
    public TimeOnly? StartsAtTime { get; set; }
    public TimeOnly? EndsAtTime { get; set; }
    /// <summary>IANA time zone id.</summary>
    public string? TimeZone { get; set; }

    /// <summary>
    /// What the sign-up page asks, as keys from <c>FieldEventService.QuestionKeys</c>, in order. K01:
    /// "name, callsign, play-with, emergency contact". Copied from last year.
    /// </summary>
    public List<string> SignUpQuestions { get; set; } = [];

    /// <summary>Last year's event, when this one was copied from it. Null for an event made from the template.</summary>
    public Guid? CopiedFromId { get; set; }

    /// <summary>
    /// K01's "Email last year's players when you publish sign-up". A choice kept for the publish step.
    /// Nothing reads it at create time.
    /// </summary>
    public bool EmailPastPlayersOnPublish { get; set; }

    /// <summary>When sign-up was published (K03). Null until then, so nobody has been emailed.</summary>
    public DateTimeOffset? SignUpPublishedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public Guid CreatedByAccountId { get; set; }
}
