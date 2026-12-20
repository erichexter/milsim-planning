using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Notifications;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Fields;

/// <summary>One side's places on K03: a name and counts, nothing from the side's plan.</summary>
public sealed record SignUpSideView(string Name, string? Color, int? Cap, int Taken);

/// <summary>
/// The public sign-up page, K03 (#1090). Only what a stranger may read: the event, the field's rules and
/// waiver link, the organizer's name and each side's counts. No roster name, no briefing, no map.
/// </summary>
public sealed record SignUpPageView(
    Guid EventId, string Name, string? FieldName, string? Location, DateOnly StartsOn, TimeOnly? StartsAtTime, TimeOnly? EndsAtTime,
    string? TimeZone, bool IsOpen, DateOnly ClosesOn, IReadOnlyList<SignUpSideView> Sides, string? EyeProtection, string? FpsLimits,
    string? WaiverUrl, string? Organizer, IReadOnlyList<string> Questions);

/// <summary>Where the person asking stands. <c>Status</c> is "none" or "signedUp". About them only.</summary>
public sealed record MySignUp(string Status, Guid? PlanId, string? Callsign);

/// <summary>
/// <c>EmergencyContact</c> is NOT a question (M3 review M2, #1156): it is a third person's phone number, and no
/// screen shows it to anyone. The property exists only so a client that still sends it is refused, not ignored.
/// Nothing is stored for it.
/// </summary>
public sealed record SignUpRequest(string? Name, string? Callsign, string? Team, string? PlayWith, string? EmergencyContact = null);

/// <summary><c>AlreadyOnTheList</c>: the field's ticket export (or an earlier sign-up) had this email already.</summary>
public sealed record SignUpDone(Guid PlanId, bool AlreadyOnTheList);

public sealed record SignUpPublished(DateTimeOffset PublishedAt, int Emailed);

/// <summary>
/// The sign-up page, K03 (path B, #1090): one page for the whole event, and the field assigns sides.
///
/// <para><b>NO SIDE PICKER.</b> The player names who they play with, and the event's placement rule puts them on
/// a side: the friend's side when it has a place, else the smaller side (<see cref="FieldEventPageService.PlaceAsync"/>,
/// the same rule as a walk-up). The auto-balance on K02 may move them again before the send.</para>
///
/// <para><b>THE WAIVER IS A LINK ONLY</b> (README Q22). Nothing here records an acceptance: there is no waiver field
/// in the request and no column for one. The field signs players in at its own gate.</para>
///
/// <para><b>CONFIRMED EMAIL FIRST</b> (Q18). Signing up puts an address on a roster that the organizer mails and
/// sends to Tracking, so the #990 gate runs before anything is written.</para>
///
/// <para><b>NOT OPEN UNTIL PUBLISHED.</b> Before the organizer publishes sign-up, the page is a 404, the same as an
/// event that does not exist: K01 copies last year's event, and a copy is not yet an invitation.</para>
/// </summary>
public sealed class SignUpService(
    AppDbContext db, ConfirmedEmailGate gate, FieldEventPageService events, IActivityLog activity, TimeProvider clock,
    INotificationQueue notifications, IConfiguration config)
{
    /// <summary>Where a sign-up row came from, as the roster's FROM column shows it.</summary>
    public const string SignUpSource = "Sign-up page";

    public async Task<SignUpPageView> PageAsync(Guid eventId, CancellationToken ct)
    {
        (FieldEvent ev, List<FactionPlan> sides) = await PublishedAsync(eventId, ct);
        Field? field = ev.FieldId is { } f ? await db.Fields.AsNoTracking().FirstOrDefaultAsync(x => x.Id == f, ct) : null;

        /* The organizer by NAME, as K03 draws it ("Cedar Hill Airsoft · Dee Marsh"). Never the address: the
         * page is public, and an account email is not the field's contact address. */
        string? organizer = field is null ? null : await db.FieldStaff.AsNoTracking()
            .Where(s => s.FieldId == field.Id && s.Role == FieldRole.Owner).Select(s => s.Account.DisplayName).FirstOrDefaultAsync(ct);

        Guid[] ids = sides.Select(s => s.Id).ToArray();
        var taken = await db.EventPlayers.AsNoTracking()
            .Where(p => ids.Contains(p.FactionPlanId) && (p.Status == RosterStatus.OnTheSide || p.Status == RosterStatus.Offered))
            .GroupBy(p => p.FactionPlanId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);

        return new SignUpPageView(ev.Id, ev.Name, field?.Name, field?.Location, ev.StartsOn, ev.StartsAtTime, ev.EndsAtTime, ev.TimeZone,
            IsOpen(ev, sides), ClosesOn(ev),
            sides.Select(s => new SignUpSideView(s.SideName, s.SideColor, s.Cap, taken.FirstOrDefault(t => t.Key == s.Id)?.Count ?? 0)).ToList(),
            field?.EyeProtection, field?.FpsLimits, field?.WaiverUrl, organizer, ev.SignUpQuestions);
    }

    public async Task<MySignUp> MineAsync(Guid eventId, CancellationToken ct)
    {
        Account account = await gate.RequireAsync(ct);
        (_, List<FactionPlan> sides) = await PublishedAsync(eventId, ct);
        EventPlayer? row = await MyRowAsync(sides, account.Email, ct);
        return row is null ? new MySignUp("none", null, null) : new MySignUp("signedUp", row.FactionPlanId, row.Callsign);
    }

    public async Task<SignUpDone> SignUpAsync(Guid eventId, SignUpRequest body, CancellationToken ct)
    {
        Account account = await gate.RequireAsync(ct);
        (FieldEvent ev, List<FactionPlan> sides) = await PublishedAsync(eventId, ct);
        if (!IsOpen(ev, sides)) throw new ApiProblemException(409, "signUpClosed", "Sign-up for this event is closed.");

        /* Only the questions the organizer asks (K01 copies them from last year). A question the event does not
         * ask is ignored, not stored: the page did not show it, so the player did not answer it. */
        bool Asks(string key) => ev.SignUpQuestions.Contains(key);
        string name = Problems.Required(body.Name, "name", "your name", 100);
        string? callsign = Asks("callsign") ? Problems.Required(body.Callsign, "callsign", "a callsign", 50) : null;
        string? team = Asks("team") ? Problems.Optional(body.Team, "team", 100) : null;
        string? playWith = Asks("playWith") ? Problems.Optional(body.PlayWith, "playWith", 200) : null;
        if (body.EmergencyContact is not null)
            throw new ApiProblemException(400, "emergencyContactNotAsked", "This page does not collect an emergency contact.");

        EventPlayer? row = await MyRowAsync(sides, account.Email, ct, tracked: true);

        /* ONE DUPLICATE-CALLSIGN RULE (README review 2, M3): a later sign-up is asked to pick another. Checked
         * across the whole event, because the auto-balance can put any two players on one side. */
        if (callsign is not null)
        {
            Guid[] ids = sides.Select(s => s.Id).ToArray();
            string lower = callsign.ToLower();
            bool taken = await db.EventPlayers.AnyAsync(p => ids.Contains(p.FactionPlanId) && p.Status == RosterStatus.OnTheSide
                && p.Callsign != null && p.Callsign.ToLower() == lower && (row == null || p.Id != row.Id), ct);
            if (taken) throw new ApiProblemException(409, "callsignTaken", $"Somebody at this event already plays as {callsign}. Pick another callsign.");
        }

        if (row is not null)
        {
            /* ONE LIST. The field's ticket export put this address on a side already ("Bought a ticket on our site?
             * You're already on the list"). The sign-up binds the row and fills what the export left empty; it
             * does not move them, because the organizer may have balanced the sides already. */
            if (row.Status == RosterStatus.Declined)
                throw new ApiProblemException(409, "declined", "The organizer did not accept your sign-up.");
            row.AccountId ??= account.Id;
            row.Callsign ??= callsign;
            row.TeamAffiliation ??= team;
            row.PlayWith ??= playWith;
            await db.SaveChangesAsync(ct);
            return new SignUpDone(row.FactionPlanId, AlreadyOnTheList: true);
        }

        (EventPlayer added, FactionPlan plan, _) = await events.PlaceAsync(sides, name, callsign, account.Email, playWith, SignUpSource, refuseWhenFull: true, ct);
        added.AccountId = account.Id;
        added.TeamAffiliation = team;
        added.JoinedByLinkAt = clock.GetUtcNow();
        activity.Record(plan.Id, "event.signUp", callsign is null ? name : $"{name} ({callsign})");
        await db.SaveChangesAsync(ct);
        return new SignUpDone(plan.Id, AlreadyOnTheList: false);
    }

    /// <summary>
    /// "Publish sign-up": the page opens, and last year's players are emailed when K01's box was ticked. The owner
    /// of every side only, like "Send both". A second publish changes nothing and emails nobody.
    /// </summary>
    public async Task<SignUpPublished> PublishAsync(Guid eventId, CancellationToken ct)
    {
        (_, List<FactionPlan> readOnlySides) = await events.RequireAsync(eventId, PlanRole.Owner, ct);
        FieldEvent ev = await db.FieldEvents.FirstAsync(e => e.Id == eventId, ct);
        if (ev.SignUpPublishedAt is { } already) return new SignUpPublished(already, 0);

        ev.SignUpPublishedAt = clock.GetUtcNow();
        Guid[] ids = readOnlySides.Select(s => s.Id).ToArray();
        foreach (FactionPlan side in await db.FactionPlans.Where(p => ids.Contains(p.Id) && p.Status == PlanStatus.Draft).ToListAsync(ct))
            side.Status = PlanStatus.Recruiting;   // K00's "sign-up open"

        /* LAST YEAR'S PLAYERS, ONCE, AND ONLY WHEN ASKED. The recipient list is fixed here, so a roster that
         * changes while the queue drains cannot widen it. Nobody who declined an invitation, and nobody already
         * on this year's event (the ticket export), is emailed. */
        List<string> to = [];
        if (ev.EmailPastPlayersOnPublish && ev.CopiedFromId is { } last)
        {
            List<string> thisYear = await db.EventPlayers.Where(p => ids.Contains(p.FactionPlanId) && p.Email != null)
                .Select(p => p.Email!).ToListAsync(ct);
            to = await db.EventPlayers
                .Where(p => p.FactionPlan.FieldEventId == last && p.Email != null && p.InvitationDeclinedAt == null
                    && p.Status == RosterStatus.OnTheSide && !thisYear.Contains(p.Email))
                .Select(p => p.Email!).Distinct().OrderBy(e => e).ToListAsync(ct);
        }
        foreach (Guid id in ids) activity.Record(id, "event.signUpPublished", to.Count == 0 ? "Sign-up published" : $"Sign-up published · {to.Count} emailed");
        await db.SaveChangesAsync(ct);

        if (to.Count > 0)
        {
            string? fieldName = ev.FieldId is { } f ? await db.Fields.Where(x => x.Id == f).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
            await notifications.EnqueueAsync(new SignUpOpenJob(ev.Name, fieldName, ev.StartsOn,
                PublicUrls.SignUpPage(PublicUrls.PlanBase(config), ev.Id), to), ct);
        }
        return new SignUpPublished(ev.SignUpPublishedAt.Value, to.Count);
    }

    // ── Reading ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>The event and its sides, or 404 when there is no such event OR sign-up is not published yet.</summary>
    private async Task<(FieldEvent, List<FactionPlan>)> PublishedAsync(Guid eventId, CancellationToken ct)
    {
        FieldEvent? ev = await db.FieldEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId && e.SignUpPublishedAt != null, ct);
        List<FactionPlan> sides = ev is null ? [] : await db.FactionPlans.AsNoTracking()
            .Where(p => p.FieldEventId == eventId).OrderBy(p => p.CreatedAt).ToListAsync(ct);
        if (ev is null || sides.Count == 0) throw new ApiProblemException(404, "noSuchEvent", "That sign-up page does not exist.");
        return (ev, sides);
    }

    private Task<EventPlayer?> MyRowAsync(List<FactionPlan> sides, string email, CancellationToken ct, bool tracked = false)
    {
        Guid[] ids = sides.Select(s => s.Id).ToArray();
        string lower = email.ToLowerInvariant();
        IQueryable<EventPlayer> q = tracked ? db.EventPlayers : db.EventPlayers.AsNoTracking();
        return q.Where(p => ids.Contains(p.FactionPlanId) && p.Email == lower)
            .OrderBy(p => p.Status).FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// The last day to sign up: the day before the event. K03: "Sign-up open until Jan 15" for a Jan 16 event. The
    /// gate takes walk-ups on the day.
    /// </summary>
    public static DateOnly ClosesOn(FieldEvent ev) => ev.StartsOn.AddDays(-1);

    /// <summary>Open until the end of <see cref="ClosesOn"/> in the event's zone, and until a side goes to Tracking.</summary>
    private bool IsOpen(FieldEvent ev, List<FactionPlan> sides)
    {
        TimeZoneInfo zone = ev.TimeZone is { } tz && TimeZoneInfo.TryFindSystemTimeZoneById(tz, out var z) ? z : TimeZoneInfo.Utc;
        DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);
        return today <= ClosesOn(ev) && sides.All(s => s.Status is PlanStatus.Draft or PlanStatus.Recruiting);
    }
}
