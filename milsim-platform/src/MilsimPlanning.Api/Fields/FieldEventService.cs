using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Fields;

/// <summary>K01's "Create" body. <see cref="CopyFrom"/> null means "Start from the template".</summary>
public sealed record NewFieldEvent(
    Guid? CopyFrom, DateOnly? StartsOn, TimeOnly? StartsAtTime, TimeOnly? EndsAtTime, string? TimeZone,
    bool EmailPastPlayers, string? Name = null);

public sealed record FieldEventSide(string Name, int? Cap);

/// <summary>Last year's event, as K01's "Copy last year's event" list shows it.</summary>
public sealed record FieldEventSource(
    Guid Id, string Name, DateOnly StartsOn, TimeOnly? StartsAtTime, TimeOnly? EndsAtTime, string? TimeZone,
    int Players, IReadOnlyList<FieldEventSide> Sides, IReadOnlyList<string> Questions, string SuggestedName);

public sealed record FieldEventMade(Guid Id, string Name, IReadOnlyList<Guid> PlanIds, bool EmailPastPlayersOnPublish);

/// <summary>
/// "Copy last year's event", K01 (path B, #1088). A field's staff start this year's event in one step:
/// two sides, the one-page briefing and the sign-up questions, on the field's own map.
///
/// <para><b>NO EMAIL.</b> Create sends nothing and queues nothing. "Email last year's players" is a
/// choice kept on the event for the publish step (K03). A test checks the outbox after a create.</para>
///
/// <para><b>PLAYERS STAY BEHIND</b>, as in C06 (<see cref="PlanCopyService"/>): each player said yes to
/// one year. Copied briefing sections are drafts, so last year's text reaches nobody until the
/// organizer publishes it, and each section keeps its audience.</para>
///
/// <para><b>WHO MAY COPY.</b> Field staff, and only from an event whose sides they lead. A briefing
/// can hold a leaders-only section, and being on the field's staff does not make a person a leader of
/// a side somebody else ran. This is the rule <see cref="FieldService.MapFromPlanAsync"/> uses.</para>
/// </summary>
public sealed class FieldEventService(AppDbContext db, ICurrentUser me, IPlanAccess access, IActivityLog activity,
    TimeProvider clock, FieldService fields)
{
    /// <summary>The questions a sign-up page can ask, in K03's order. Name is always asked.</summary>
    public static readonly string[] QuestionKeys = ["name", "callsign", "team", "playWith"];

    /// <summary>K01's template: two sides, 5 hours, the K03 questions.</summary>
    private static readonly TimeOnly TemplateStart = new(10, 0), TemplateEnd = new(15, 0);

    private const string BluforColor = "#2EC4B6", OpforColor = "#F97316";

    public async Task<IReadOnlyList<FieldEventSource>> SourcesAsync(Guid fieldId, CancellationToken ct)
    {
        await fields.RequireAsync(fieldId, FieldRole.Staff, ct);
        Guid accountId = me.AccountId;

        var events = await db.FieldEvents.AsNoTracking()
            .Where(e => e.FieldId == fieldId)
            .OrderByDescending(e => e.StartsOn)
            .ToListAsync(ct);
        if (events.Count == 0) return [];
        Guid[] ids = events.Select(e => e.Id).ToArray();

        var sides = await db.FactionPlans.AsNoTracking()
            .Where(p => p.FieldEventId != null && ids.Contains(p.FieldEventId.Value))
            .Select(p => new
            {
                EventId = p.FieldEventId!.Value, p.SideName, p.Cap, p.CreatedAt,
                Players = p.Players.Count(x => x.Status == RosterStatus.OnTheSide),
                Leads = p.Staff.Any(s => s.AccountId == accountId),
            })
            .ToListAsync(ct);

        /* Only events whose every side the caller leads: see "WHO MAY COPY" above. An event left
         * with no sides (both plans deleted) has nothing to copy, so it is not offered either. */
        return events
            .Select(e => (Event: e, Sides: sides.Where(s => s.EventId == e.Id).OrderBy(s => s.CreatedAt).ToList()))
            .Where(x => x.Sides.Count > 0 && x.Sides.All(s => s.Leads))
            .Select(x => new FieldEventSource(
                x.Event.Id, x.Event.Name, x.Event.StartsOn, x.Event.StartsAtTime, x.Event.EndsAtTime, x.Event.TimeZone,
                x.Sides.Sum(s => s.Players),
                x.Sides.Select(s => new FieldEventSide(s.SideName, s.Cap)).ToList(),
                x.Event.SignUpQuestions,
                NextName(x.Event.Name, x.Event.StartsOn.Year, x.Event.StartsOn.Year + 1)))
            .ToList();
    }

    public async Task<FieldEventMade> CreateAsync(Guid fieldId, NewFieldEvent body, CancellationToken ct)
    {
        await fields.RequireAsync(fieldId, FieldRole.Staff, ct);
        DateOnly startsOn = body.StartsOn ?? throw Problems.Invalid("startsOnBlank", "Choose the new date.");
        string? zone = Problems.Optional(body.TimeZone, "timeZone", 64);
        if (zone is not null && !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _))
            throw new ApiProblemException(400, "badTimeZone", "That time zone is not known.");
        if (body.StartsAtTime is { } a && body.EndsAtTime is { } b && b <= a)
            throw Problems.Invalid("badHours", "The event must end after it starts.");

        Field field = await db.Fields.AsNoTracking().FirstAsync(f => f.Id == fieldId, ct);
        int owned = await db.FactionStaff.CountAsync(s => s.AccountId == me.AccountId && s.Role == StaffRole.Owner, ct);
        if (owned + 2 > FactionPlanService.MaxOwnedPlans)
            throw new ApiProblemException(409, "tooManyPlans", $"An account can own at most {FactionPlanService.MaxOwnedPlans} plans. Delete old drafts first.");

        DateTimeOffset now = clock.GetUtcNow();
        var ev = new FieldEvent
        {
            Id = Guid.NewGuid(), FieldId = fieldId, StartsOn = startsOn, CreatedAt = now, CreatedByAccountId = me.AccountId,
            EmailPastPlayersOnPublish = body.EmailPastPlayers,
        };

        List<FactionPlan> plans;
        if (body.CopyFrom is { } sourceId)
            plans = await CopyAsync(ev, sourceId, body, zone, field, now, ct);
        else
        {
            ev.Name = Problems.Required(body.Name ?? $"{field.Name} {startsOn.Year}", "name", "the event's name", 200);
            ev.StartsAtTime = body.StartsAtTime ?? TemplateStart;
            ev.EndsAtTime = body.EndsAtTime ?? TemplateEnd;
            ev.TimeZone = zone;
            ev.SignUpQuestions = [.. QuestionKeys];
            /* A plan made from the template cannot email "last year's players": there is no last year. */
            ev.EmailPastPlayersOnPublish = false;
            plans =
            [
                Side(ev, field, 0, "BLUFOR", BluforColor, "OPFOR", OpforColor, null, now),
                Side(ev, field, 1, "OPFOR", OpforColor, "BLUFOR", BluforColor, null, now),
            ];
            foreach (FactionPlan p in plans)
            {
                p.InfoSections.Add(new InfoSection { Title = "Briefing", BodyMarkdown = TemplateBriefing(ev, field), Order = 1 });
                activity.Record(p.Id, "plan.created", $"{p.SideName} · {p.EventName}");
            }
        }

        db.FieldEvents.Add(ev);
        db.FactionPlans.AddRange(plans);
        await db.SaveChangesAsync(ct);
        return new FieldEventMade(ev.Id, ev.Name, plans.Select(p => p.Id).ToList(), ev.EmailPastPlayersOnPublish);
    }

    private async Task<List<FactionPlan>> CopyAsync(FieldEvent ev, Guid sourceId, NewFieldEvent body, string? zone,
        Field field, DateTimeOffset now, CancellationToken ct)
    {
        /* The same 404 for "no such event" and "an event at another field": an id from another field
         * must not tell this caller it exists. */
        FieldEvent source = await db.FieldEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == sourceId && e.FieldId == ev.FieldId, ct)
            ?? throw new ApiProblemException(404, "noSuchEvent", "That event is not one of this field's events.");
        List<FactionPlan> sides = await db.FactionPlans.AsNoTracking()
            .Include(p => p.InfoSections)
            .Where(p => p.FieldEventId == sourceId)
            .OrderBy(p => p.CreatedAt)
            .ToListAsync(ct);
        if (sides.Count == 0)
            throw new ApiProblemException(409, "noSides", "That event has no sides left to copy. Start from the template.");
        foreach (FactionPlan s in sides) await access.RequireAsync(s.Id, PlanRole.CoLeader, ct);

        ev.Name = Problems.Required(body.Name ?? NextName(source.Name, source.StartsOn.Year, ev.StartsOn.Year), "name", "the event's name", 200);
        ev.StartsAtTime = body.StartsAtTime ?? source.StartsAtTime;
        ev.EndsAtTime = body.EndsAtTime ?? source.EndsAtTime;
        ev.TimeZone = zone ?? source.TimeZone;
        ev.SignUpQuestions = [.. source.SignUpQuestions.Where(QuestionKeys.Contains)];
        ev.CopiedFromId = source.Id;

        var plans = new List<FactionPlan>();
        foreach (FactionPlan s in sides)
        {
            FactionPlan p = Side(ev, field, plans.Count, s.SideName, s.SideColor, s.OpforName, s.OpforColor, s.Cap, now);
            p.ShortName = s.ShortName;
            p.Description = s.Description is null ? null : UpdateDates(s.Description, source, ev);
            foreach (InfoSection x in s.InfoSections.OrderBy(x => x.Order))
            {
                /* A DRAFT, as in C06: last year's text must not reach this year's players the moment it
                 * is copied. The audience comes with it, so a leaders-only section stays leaders-only.
                 * Text only: an attachment is a file stored under last year's plan. */
                p.InfoSections.Add(new InfoSection
                {
                    Title = UpdateDates(x.Title, source, ev),
                    BodyMarkdown = x.BodyMarkdown is null ? null : UpdateDates(x.BodyMarkdown, source, ev),
                    Order = x.Order, Audience = x.Audience, InTracking = x.InTracking,
                });
            }
            activity.Record(p.Id, "plan.copied", $"from {s.SideName} · {source.Name}");
            plans.Add(p);
        }
        return plans;
    }

    /// <summary>
    /// One side's plan. The field's map comes with it, as K00's "New event at this field" does
    /// (<c>FactionPlanService.AtFieldAsync</c>): a copy, so this year's AO edit never moves last year's.
    /// </summary>
    private FactionPlan Side(FieldEvent ev, Field field, int order, string side, string color, string opfor, string? opforColor, int? cap, DateTimeOffset now)
    {
        var p = new FactionPlan
        {
            Id = Guid.NewGuid(),
            EventName = ev.Name,
            StartsOn = ev.StartsOn, EndsOn = ev.StartsOn,
            StartsAtTime = ev.StartsAtTime, EndsAtTime = ev.EndsAtTime,
            TimeZone = ev.TimeZone,
            FieldId = field.Id, FieldEventId = ev.Id,
            FieldName = field.Location is null ? field.Name : $"{field.Name}, {field.Location}",
            AoBoundaryGeoJson = field.AoBoundaryGeoJson, BasemapJson = field.BasemapJson,
            SideName = side, SideColor = color, OpforName = opfor, OpforColor = opforColor, Cap = cap,
            Status = PlanStatus.Draft, UpdatedAt = now,
            /* The sides' order is their CreatedAt (BLUFOR first, as K02 draws them, and as a copy keeps
             * them). One save makes both, so the second side is one microsecond later: Postgres keeps
             * microseconds, and two equal times would leave the order to chance. */
            CreatedAt = now.AddMicroseconds(order),
        };
        /* The organizer owns both sides (README Q3, path B). */
        p.Staff.Add(new FactionStaff { AccountId = me.AccountId, Role = StaffRole.Owner, AddedAt = now, AddedByAccountId = me.AccountId });
        return p;
    }

    private static string TemplateBriefing(FieldEvent ev, Field field)
    {
        var lines = new List<string> { $"**{ev.Name}** · {Day(ev.StartsOn, "ddd, MMM d, yyyy")}{Hours(ev)} · {field.Name}", "" };
        if (field.EyeProtection is { } eyes) lines.Add($"- Eye protection: {eyes}");
        if (field.FpsLimits is { } fps) lines.Add($"- FPS limits: {fps}");
        if (field.WaiverUrl is { } waiver) lines.Add($"- The field's waiver: {waiver}. You sign it at the gate.");
        return string.Join("\n", lines).TrimEnd();
    }

    private static string Hours(FieldEvent ev) =>
        ev.StartsAtTime is { } s ? $" · {s:HH\\:mm}" + (ev.EndsAtTime is { } e ? $" – {e:HH\\:mm}" : "") : "";

    private static string Day(DateOnly d, string format) => d.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>
    /// "Winter Op 2026" becomes "Winter Op 2027", and a name with no year gets one, so K00 never lists
    /// two events with one name. The web page's <c>nextName</c> does the same.
    /// </summary>
    internal static string NextName(string name, int oldYear, int newYear)
    {
        string year = newYear.ToString(CultureInfo.InvariantCulture);
        var old = new Regex($@"\b{oldYear}\b");
        string next = old.IsMatch(name) ? old.Replace(name, year) : $"{name} {year}";
        return next.Length > 200 ? next[..200] : next;
    }

    /// <summary>
    /// K01's "last year's text; dates updated for you". Replaces last year's event name and its date,
    /// in the ways people write a date, with this year's. Longest forms first, so "Saturday, January
    /// 17, 2026" is replaced whole and not as "January 17" inside it. Other dates are left alone: a
    /// date that is not the event's date cannot be moved safely.
    /// </summary>
    internal static string UpdateDates(string text, FieldEvent from, FieldEvent to)
    {
        if (from.Name != to.Name) text = text.Replace(from.Name, to.Name, StringComparison.Ordinal);
        string[] formats =
        [
            "dddd, MMMM d, yyyy", "ddd, MMM d, yyyy", "ddd MMM d, yyyy", "dddd MMMM d, yyyy",
            "MMMM d, yyyy", "MMM d, yyyy", "d MMMM yyyy", "d MMM yyyy", "yyyy-MM-dd", "M/d/yyyy",
            "dddd, MMMM d", "ddd, MMM d", "ddd MMM d", "MMMM d", "MMM d",
        ];
        foreach (string f in formats)
        {
            string old = Day(from.StartsOn, f), now = Day(to.StartsOn, f);
            if (old == now) continue;
            /* Word edges, so "Jan 1" never matches inside "Jan 17". */
            text = Regex.Replace(text, $@"(?<![\w/-]){Regex.Escape(old)}(?![\w/-])", now.Replace("$", "$$"));
        }
        return text;
    }
}
