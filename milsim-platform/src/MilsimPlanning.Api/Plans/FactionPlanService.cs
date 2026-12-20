using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Plans;

public sealed record PlanFacts(
    string? EventName,
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    string? TimeZone,
    string? FieldName,
    string? EventSiteUrl,
    string? Description,
    string? SideName,
    string? ShortName,
    string? SideColor,
    string? OpforName,
    int? Cap,
    /// <summary>Optional times of day within the dates (#993, board C01).</summary>
    TimeOnly? StartsAtTime = null,
    TimeOnly? EndsAtTime = null,
    TimeOnly? GateOpensAtTime = null,
    /// <summary>The side you play against (#994, board C02). A name on your map, nothing more.</summary>
    string? OpforColor = null,
    int? OpforSize = null,
    string? OpforLeaderEmail = null,
    /// <summary>
    /// Addresses to ask to co-lead, from C02 (#994). Create only: an update does not re-invite.
    /// The invitations are the #1010 ones, and they never block making the plan.
    /// </summary>
    IReadOnlyList<string>? CoLeaderEmails = null,
    /// <summary>
    /// The field this event is held at (path B, #1087). Create only, and only for the field's own
    /// staff. The plan starts with the field's name and map.
    /// </summary>
    Guid? FieldId = null);

public sealed record DuplicatePlanRequest(Guid[]? CopyInfoSectionIds);

public sealed record PlanDto(
    Guid Id,
    string EventName,
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    string? TimeZone,
    string? FieldName,
    string? EventSiteUrl,
    string? Description,
    string SideName,
    string? ShortName,
    string SideColor,
    string OpforName,
    int? Cap,
    string Status,
    string MyRole,
    TimeOnly? StartsAtTime,
    TimeOnly? EndsAtTime,
    TimeOnly? GateOpensAtTime,
    string? OpforColor,
    int? OpforSize,
    string? OpforLeaderEmail);

public sealed record PlanSummary(
    Guid Id,
    string EventName,
    string SideName,
    /// <summary>
    /// The short name, or the full one when there is none. O01 writes "164 / 200 on Raven", not
    /// "on Task Force Raven": the row title already says the long form, so repeating it there is
    /// noise in the one line that carries a number.
    /// </summary>
    string ShortName,
    string SideColor,
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    string? FieldName,
    string Status,
    string MyRole,
    /// <summary>
    /// Places held on this side, and the side's own cap (#1003). O01 draws them as "164 / 200 on
    /// Raven" on a row the person leads.
    ///
    /// <para>Counted with the SAME rule the cap enforces, so the number a leader reads on this
    /// list is the number that decides whether the next person is waitlisted. A separate count
    /// would drift from the one in RecruitingService, and the two would disagree on the day it
    /// matters.</para>
    /// </summary>
    int OnTheSide,
    int? Cap,
    /// <summary>
    /// "Ready to send" for a side the person leads that has not been sent yet (#1050): the same
    /// readiness the send check says, in the same words. Null for every other row.
    /// </summary>
    Send.SendReadiness? Readiness = null);

/// <summary>O01/O03: "Sides I lead", "Sides I help plan" (co-leader, review 2 M12), "I play in".</summary>
public sealed record MyPlans(IReadOnlyList<PlanSummary> Lead, IReadOnlyList<PlanSummary> HelpPlan, IReadOnlyList<PlanSummary> PlayIn);

/// <summary>
/// Faction plans: the root aggregate (BUILD-PLAN 1.2, adapted from the old EventService). Every method
/// asks <see cref="IPlanAccess"/> first. Used by the REST controller and the MCP tools alike.
/// </summary>
public sealed class FactionPlanService(AppDbContext db, ICurrentUser me, IPlanAccess access, IActivityLog activity, TimeProvider clock, Send.SendCheckService sendCheck)
{
    /// <summary>Plans one account may own. Far above a real faction leader; stops a script (or a looping assistant).</summary>
    public const int MaxOwnedPlans = 50;

    private static readonly Regex HexColor = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

    public async Task<PlanDto> CreateAsync(PlanFacts facts, CancellationToken ct = default)
    {
        await EnsureAccountAsync(ct);
        DateTimeOffset now = clock.GetUtcNow();
        var plan = new FactionPlan { Id = Guid.NewGuid(), CreatedAt = now, UpdatedAt = now };
        Apply(plan, facts, creating: true);
        if (facts.FieldId is { } fieldId) await AtFieldAsync(plan, fieldId, ct);

        plan.Staff.Add(new FactionStaff
        {
            AccountId = me.AccountId,
            Role = StaffRole.Owner,
            AddedAt = now,
            AddedByAccountId = me.AccountId,
        });
        db.FactionPlans.Add(plan);
        activity.Record(plan.Id, "plan.created", $"{plan.SideName} · {plan.EventName}");
        await db.SaveChangesAsync(ct);
        return ToDto(plan, PlanRole.Owner);
    }

    /// <summary>
    /// Does <see cref="ListMineAsync"/> return at least one plan? The same question, answered with two
    /// cheap existence checks instead of the whole list and its readiness work (#1133). My plans asks it
    /// through the account, which is a single-row read, so a new account sees O02 at once instead of the
    /// list chrome for as long as the plans query runs. Keep the two in step: a plan on one side and not
    /// the other would show the wrong first screen. A player row counts only for a confirmed email, as in
    /// the list.
    /// </summary>
    public async Task<bool> HasAnyPlanAsync(Guid accountId, CancellationToken ct = default)
    {
        if (await db.FactionStaff.AnyAsync(s => s.AccountId == accountId, ct)) return true;
        Account? account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId, ct);
        if (account is null || !account.IsEmailConfirmed) return false;
        return await db.EventPlayers.AnyAsync(p => p.AccountId == accountId && p.Email == account.Email, ct);
    }

    public async Task<MyPlans> ListMineAsync(CancellationToken ct = default)
    {
        Guid accountId = me.AccountId;
        var staffRows = await db.FactionStaff
            .Where(s => s.AccountId == accountId)
            .Select(s => new { s.Role, Plan = s.FactionPlan })
            .ToListAsync(ct);

        Account? account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId, ct);
        var playRows = new List<(FactionPlan Plan, UnitRole Unit)>();
        if (account is not null && account.IsEmailConfirmed)
        {
            var staffPlanIds = staffRows.Select(s => s.Plan.Id).ToHashSet();
            var rows = await db.EventPlayers
                .Where(p => p.AccountId == accountId && p.Email == account.Email)
                .Select(p => new { p.UnitRole, Plan = p.FactionPlan })
                .ToListAsync(ct);
            playRows = rows.Where(r => !staffPlanIds.Contains(r.Plan.Id)).Select(r => (r.Plan, r.UnitRole)).ToList();
        }

        /* ONE grouped query for every plan on this page, not one per row. A leader with twenty
         * sides would otherwise make twenty round trips just to draw a list. */
        var planIds = staffRows.Select(x => x.Plan.Id).Concat(playRows.Select(r => r.Plan.Id)).Distinct().ToList();
        Dictionary<Guid, int> held = await db.EventPlayers
            .Where(p => planIds.Contains(p.FactionPlanId)
                        && (p.Status == RosterStatus.OnTheSide || p.Status == RosterStatus.Offered))
            .GroupBy(p => p.FactionPlanId)
            .Select(g => new { PlanId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.PlanId, x => x.Count, ct);

        int Held(Guid planId) => held.GetValueOrDefault(planId);

        /* READINESS for the sides this person owns that are not sent yet: the one number O01 draws as "Ready
         * to send". A side already in Tracking or ended has nothing left to be ready for. */
        var readiness = new Dictionary<Guid, Send.SendReadiness>();
        foreach (var owned in staffRows.Where(s => s.Role == StaffRole.Owner && s.Plan.Status is PlanStatus.Draft or PlanStatus.Recruiting))
            readiness[owned.Plan.Id] = await sendCheck.ReadinessForLeaderAsync(owned.Plan.Id, ct);

        static IReadOnlyList<PlanSummary> Sorted(IEnumerable<PlanSummary> s) =>
            s.OrderBy(p => p.StartsOn ?? DateOnly.MaxValue).ThenBy(p => p.EventName).ToList();

        return new MyPlans(
            Sorted(staffRows.Where(s => s.Role == StaffRole.Owner).Select(s => Summary(s.Plan, PlanRole.Owner, Held(s.Plan.Id), readiness.GetValueOrDefault(s.Plan.Id)))),
            Sorted(staffRows.Where(s => s.Role == StaffRole.CoLeader).Select(s => Summary(s.Plan, PlanRole.CoLeader, Held(s.Plan.Id)))),
            Sorted(playRows.Select(r => Summary(r.Plan, r.Unit switch
            {
                UnitRole.PlatoonLeader => PlanRole.PlatoonLeader,
                UnitRole.SquadLeader => PlanRole.SquadLeader,
                _ => PlanRole.Player,
            }, Held(r.Plan.Id)))));
    }

    public async Task<PlanDto> GetAsync(Guid planId, CancellationToken ct = default)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.Player, ct);
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        return ToDto(plan, role);
    }

    public async Task<PlanDto> UpdateAsync(Guid planId, PlanFacts facts, CancellationToken ct = default)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == planId, ct);
        string before = When(plan);

        /* WHERE THE LINK WOULD CLOSE UNDER THE OLD DATES, worked out before they change. A close
         * time equal to that was never set by hand: it came from the event, so it follows the
         * event. A different one is the leader's own and is left alone (#1232, M10). */
        DateTimeOffset? oldDefault = Recruiting.RecruitingService.DefaultCloseFor(plan);
        Apply(plan, facts, creating: false);
        plan.UpdatedAt = clock.GetUtcNow();
        activity.Record(plan.Id, "plan.updated");

        /* THE DATES MOVED, so the side needs telling (CM1, #1034). The text is written here, where
         * both the old and the new times are known; Announcements offers it as a draft until the
         * leader sends something. */
        string after = When(plan);
        if (after != before)
            activity.Record(plan.Id, DatesMovedAction, $"The event moved.\nWas: {before}\nNow: {after}");

        if (plan.JoinSlug is not null && (plan.JoinLinkClosesAt is null || plan.JoinLinkClosesAt == oldDefault))
        {
            DateTimeOffset? moved = Recruiting.RecruitingService.DefaultCloseFor(plan);
            if (moved != plan.JoinLinkClosesAt)
            {
                plan.JoinLinkClosesAt = moved;
                activity.Record(plan.Id, "recruiting.closeMoved", moved is { } m
                    ? $"The join link now closes {m:yyyy-MM-dd HH:mm} UTC, because the event moved."
                    : "The join link has no close time now, because the event has no start date.");
            }
        }

        await db.SaveChangesAsync(ct);
        return ToDto(plan, role);
    }

    /// <summary>The activity entry a date or time change writes. Announcements reads it for its draft.</summary>
    public const string DatesMovedAction = "plan.datesMoved";

    /// <summary>"Sat Dec 12, 2026 09:00 – Sun Dec 13, 2026 13:00, gate 06:30", or "dates not set".</summary>
    internal static string When(FactionPlan p)
    {
        static string Day(DateOnly d, TimeOnly? t) =>
            d.ToString("ddd MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture) + (t is { } x ? $" {x:HH\\:mm}" : "");
        if (p.StartsOn is not { } start) return "dates not set";
        string text = Day(start, p.StartsAtTime);
        if (p.EndsOn is { } end && (end != start || p.EndsAtTime is not null))
            text += " – " + (end == start ? $"{p.EndsAtTime:HH\\:mm}" : Day(end, p.EndsAtTime));
        if (p.GateOpensAtTime is { } gate) text += $", gate {gate:HH\\:mm}";
        return text;
    }

    /// <summary>
    /// "Copy from a past plan" (C06; old EventService.DuplicateEventAsync). Copies units and the chosen
    /// briefing sections, never players or dates. Fixed: the copy now has an owner. The old code added no
    /// membership, so whoever duplicated an event was locked out of the copy.
    /// </summary>
    public async Task<PlanDto> DuplicateAsync(Guid sourceId, DuplicatePlanRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(sourceId, PlanRole.CoLeader, ct);
        await EnsureAccountAsync(ct);
        FactionPlan source = await db.FactionPlans
            .Include(p => p.Platoons).ThenInclude(pl => pl.Squads)
            .AsNoTracking()
            .FirstAsync(p => p.Id == sourceId, ct);

        DateTimeOffset now = clock.GetUtcNow();
        var copy = new FactionPlan
        {
            Id = Guid.NewGuid(),
            EventName = Trunc($"{source.EventName} (copy)", 200),
            StartsOn = null,
            EndsOn = null,
            TimeZone = source.TimeZone,
            FieldName = source.FieldName,
            EventSiteUrl = source.EventSiteUrl,
            Description = source.Description,
            SideName = source.SideName,
            ShortName = source.ShortName,
            SideColor = source.SideColor,
            OpforName = source.OpforName,
            Cap = source.Cap,
            Status = PlanStatus.Draft,
            CreatedAt = now,
            UpdatedAt = now,
            Platoons = source.Platoons.Select(p => new Platoon
            {
                Name = p.Name,
                Order = p.Order,
                IsCommandElement = p.IsCommandElement,
                Squads = p.Squads.Select(s => new Squad { Name = s.Name, Order = s.Order }).ToList(),
            }).ToList(),
        };
        copy.Staff.Add(new FactionStaff { AccountId = me.AccountId, Role = StaffRole.Owner, AddedAt = now, AddedByAccountId = me.AccountId });

        Guid[] sectionIds = request.CopyInfoSectionIds ?? [];
        if (sectionIds.Length > 0)
        {
            List<InfoSection> sections = await db.InfoSections
                .Include(s => s.Attachments)
                .AsNoTracking()
                .Where(s => s.FactionPlanId == sourceId && sectionIds.Contains(s.Id))
                .ToListAsync(ct);
            copy.InfoSections = sections.Select(s => new InfoSection
            {
                Title = s.Title,
                BodyMarkdown = s.BodyMarkdown,
                Order = s.Order,
                // A duplicated section is a draft (no published copy): see PlanCopyService.
                Audience = s.Audience,
                InTracking = s.InTracking,
                Attachments = s.Attachments.Select(a => new InfoSectionAttachment
                {
                    R2Key = a.R2Key,
                    FriendlyName = a.FriendlyName,
                    ContentType = a.ContentType,
                    FileSizeBytes = a.FileSizeBytes,
                }).ToList(),
            }).ToList();
        }

        db.FactionPlans.Add(copy);
        activity.Record(copy.Id, "plan.copied", $"from {sourceId}");
        await db.SaveChangesAsync(ct);
        return ToDto(copy, PlanRole.Owner);
    }

    /// <summary>The staff list (S03). Staff only.</summary>
    public async Task<IReadOnlyList<StaffDto>> StaffAsync(Guid planId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        return await db.FactionStaff
            .Where(s => s.FactionPlanId == planId)
            .OrderByDescending(s => s.Role).ThenBy(s => s.AddedAt)
            .Select(s => new StaffDto(s.AccountId, s.Account.DisplayName, s.Account.Email, s.Role.ToString(), s.AddedAt))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Start the plan at a field (#1087). Only the field's staff may: a field's past events list
    /// every plan that names it, so a stranger must not be able to put their plan on that list.
    /// The field's map is copied, which is what K00 means by "reused by every event here". A
    /// copy, not a link: an edit to this year's AO must not move last year's.
    /// </summary>
    private async Task AtFieldAsync(FactionPlan plan, Guid fieldId, CancellationToken ct)
    {
        Field? field = await db.FieldStaff
            .Where(s => s.FieldId == fieldId && s.AccountId == me.AccountId)
            .Select(s => s.Field)
            .FirstOrDefaultAsync(ct);
        if (field is null)
            throw new ApiProblemException(404, "noSuchField", "That field does not exist, or you are not on its staff.");

        plan.FieldId = field.Id;
        plan.FieldName ??= field.Location is null ? field.Name : $"{field.Name}, {field.Location}";
        plan.AoBoundaryGeoJson = field.AoBoundaryGeoJson;
        plan.BasemapJson = field.BasemapJson;
    }

    private async Task EnsureAccountAsync(CancellationToken ct)
    {
        if (!await db.Accounts.AnyAsync(a => a.Id == me.AccountId, ct))
            throw new InvalidOperationException("The signed-in account has no Planning row.");
        int owned = await db.FactionStaff.CountAsync(s => s.AccountId == me.AccountId && s.Role == StaffRole.Owner, ct);
        if (owned >= MaxOwnedPlans)
            throw new ApiProblemException(409, "tooManyPlans", $"An account can own at most {MaxOwnedPlans} plans. Delete old drafts first.");
    }

    /// <summary>
    /// The wizard's checks, with nothing saved: throws the same refusal a create would. The MCP tool
    /// runs this before it shows a preview, so an assistant never asks a person to confirm a plan the
    /// create would then refuse (#1017).
    /// </summary>
    public static void Validate(PlanFacts facts) => Apply(new FactionPlan(), facts, creating: true);

    private static void Apply(FactionPlan plan, PlanFacts f, bool creating)
    {
        string eventName = Required(f.EventName, "eventName", "Give the event a name.", 200);
        string sideName = Required(f.SideName, "sideName", "Name your side.", 120);
        /* END AFTER START, comparing the TIME as well when both days are the same. A one-day game
         * that ends before it starts is the case a date-only check waves through, and it is the
         * common one: most games are a single day. */
        if (f.StartsOn is { } s && f.EndsOn is { } e)
        {
            if (e < s)
                throw new ApiProblemException(400, "endsBeforeStart", "The end date is before the start date.");
            if (e == s && f.StartsAtTime is { } st && f.EndsAtTime is { } et && et <= st)
                throw new ApiProblemException(400, "endsBeforeStart", "The end time is before the start time.");
        }
        if (f.TimeZone is { Length: > 0 } tz && !TimeZoneInfo.TryFindSystemTimeZoneById(tz, out _))
            throw new ApiProblemException(400, "badTimeZone", "That time zone is not known.");
        if (f.EventSiteUrl is { Length: > 0 } url &&
            (!Uri.TryCreate(url, UriKind.Absolute, out Uri? u) || (u.Scheme != "https" && u.Scheme != "http") || url.Length > 500))
            throw new ApiProblemException(400, "badUrl", "The event site must be a web address (https://…).");
        if (f.SideColor is { Length: > 0 } color && !HexColor.IsMatch(color))
            throw new ApiProblemException(400, "badColor", "The side color must look like #2EC4B6.");
        if (f.Cap is < 1 or > 5000)
            throw new ApiProblemException(400, "badCap", "The cap must be between 1 and 5,000 players.");
        if (f.OpforColor is { Length: > 0 } opforColor && !HexColor.IsMatch(opforColor))
            throw new ApiProblemException(400, "badOpforColor", "The OPFOR color must look like #E0A040.");

        /* THE OPFOR SIZE NEVER BLOCKS. C02 calls it "For your briefing only", so a leader guessing
         * badly must not be stopped. The ceiling is only there to keep a typo out of a briefing. */
        if (f.OpforSize is < 0 or > 100_000)
            throw new ApiProblemException(400, "badOpforSize", "That is not a real number of players.");

        /* NOTHING BLOCKS ON THE OPFOR LEADER'S ADDRESS either, beyond it looking like one. The
         * board says the tick never stops the leader finishing their own plan. */
        if (f.OpforLeaderEmail is { Length: > 0 } opforEmail &&
            (!opforEmail.Contains('@') || opforEmail.Length > 320))
            throw new ApiProblemException(400, "badOpforLeaderEmail", "That does not look like an email address.");

        plan.EventName = eventName;
        plan.SideName = sideName;
        plan.StartsOn = f.StartsOn;
        plan.EndsOn = f.EndsOn;
        plan.TimeZone = Optional(f.TimeZone, 64, "timeZone");
        plan.OpforColor = Optional(f.OpforColor, 7, "opforColor");
        plan.OpforSize = f.OpforSize;
        plan.OpforLeaderEmail = Optional(f.OpforLeaderEmail, 320, "opforLeaderEmail")?.ToLowerInvariant();
        plan.StartsAtTime = f.StartsAtTime;
        plan.EndsAtTime = f.EndsAtTime;
        plan.GateOpensAtTime = f.GateOpensAtTime;
        plan.FieldName = Optional(f.FieldName, 200, "fieldName");
        plan.EventSiteUrl = Optional(f.EventSiteUrl, 500, "eventSiteUrl");
        plan.Description = Optional(f.Description, 20_000, "description");
        plan.ShortName = Optional(f.ShortName, 32, "shortName");
        if (!string.IsNullOrWhiteSpace(f.SideColor)) plan.SideColor = f.SideColor.ToUpperInvariant();
        plan.OpforName = Optional(f.OpforName, 120, "opforName") ?? (creating ? "OPFOR" : plan.OpforName);
        plan.Cap = f.Cap;
    }

    private static string Required(string? value, string field, string message, int max)
    {
        string v = (value ?? "").Trim();
        if (v.Length == 0) throw new ApiProblemException(400, field + "Blank", message);
        if (v.Length > max) throw new ApiProblemException(400, field + "TooLong", $"At most {max} characters.");
        return v;
    }

    /// <summary>
    /// An optional text fact, trimmed, with a ceiling.
    ///
    /// <para>The refusal names the FIELD: <c>fieldNameTooLong</c>, not a bare <c>tooLong</c>. C01
    /// has five text inputs on one screen, and a form cannot mark the offending one from a reason
    /// that does not say which it was. <see cref="Required"/> already worked this way.</para>
    /// </summary>
    private static string? Optional(string? value, int max, string field)
    {
        string v = (value ?? "").Trim();
        if (v.Length == 0) return null;
        if (v.Length > max)
            throw new ApiProblemException(400, field + "TooLong", $"At most {max} characters.");
        return v;
    }

    private static string Trunc(string s, int max) => s.Length <= max ? s : s[..max];

    public static string RoleName(PlanRole role) => role switch
    {
        PlanRole.Owner => "owner",
        PlanRole.CoLeader => "coLeader",
        PlanRole.PlatoonLeader => "platoonLeader",
        PlanRole.SquadLeader => "squadLeader",
        PlanRole.Player => "player",
        _ => "none",
    };

    private static PlanSummary Summary(FactionPlan p, PlanRole role, int onTheSide, Send.SendReadiness? readiness = null) =>
        new(p.Id, p.EventName, p.SideName, p.ShortName ?? p.SideName, p.SideColor, p.StartsOn, p.EndsOn, p.FieldName, p.Status.ToString(),
            RoleName(role), onTheSide, p.Cap, readiness);

    private static PlanDto ToDto(FactionPlan p, PlanRole role) =>
        new(p.Id, p.EventName, p.StartsOn, p.EndsOn, p.TimeZone, p.FieldName, p.EventSiteUrl, p.Description,
            p.SideName, p.ShortName, p.SideColor, p.OpforName, p.Cap, p.Status.ToString(), RoleName(role),
            p.StartsAtTime, p.EndsAtTime, p.GateOpensAtTime,
            p.OpforColor, p.OpforSize,
            /* STAFF ONLY. This is a THIRD PARTY's address: that person does not use the product,
             * agreed to nothing, and is not on the roster. A side can have hundreds of players and
             * every one of them may read the plan, so returning it to all of them hands somebody
             * else's personal data to a crowd. The leaders who typed it still see it, because they
             * may need to correct it. */
            PlanAccess.IsStaff(role) ? p.OpforLeaderEmail : null);
}

public sealed record StaffDto(Guid AccountId, string? DisplayName, string Email, string Role, DateTimeOffset AddedAt);
