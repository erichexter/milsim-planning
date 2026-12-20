using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Plans;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Fields;

public sealed record EventSquadView(Guid Id, string Name, int Players);

/// <summary>
/// One side on K02. <c>Send</c> is "notSent", "scheduled", "sending", "stopped" or "inTracking".
/// <c>NotInSquad</c> counts players with no squad yet: the auto-balance places them.
/// </summary>
public sealed record EventSideView(
    Guid PlanId, string Name, string? Color, int? Cap, int Players, int NotInSquad, string Send, IReadOnlyList<EventSquadView> Squads);

/// <summary>K02's cards, in counts. No section text, no point names: the page links to each side's own tools.</summary>
public sealed record EventBriefingView(int Sections, int Published, bool Copied);
public sealed record EventMapView(bool HasAo, int Points);

/// <summary>The event page, K02 (#1089).</summary>
public sealed record FieldEventPage(
    Guid Id, Guid? FieldId, string? FieldName, string Name, DateOnly StartsOn, TimeOnly? StartsAtTime, TimeOnly? EndsAtTime, string? TimeZone,
    string? CopiedFrom, int Imported, int? WalkUpsLastYear, int FriendGroups, IReadOnlyList<EventSideView> Sides,
    EventBriefingView Briefing, EventMapView Map, int RadioNets, DateTimeOffset? SignUpPublishedAt = null);

/// <summary>What the auto-balance did, for K02's line under the sides: "4 pairs moved to keep them together".</summary>
public sealed record BalanceDone(FieldEventPage Event, int Groups, int Moved, bool Pairs);

/// <summary>A walk-up for the event, from the gate or the organizer.</summary>
public sealed record NewWalkUp(string? Name, string? Callsign, string? Email, string? PlayWith);
public sealed record WalkUpPlaced(Guid PlayerId, Guid PlanId, string Side, string? Squad);

/// <summary>"Send both": "now", or "evening" (the evening before, G02's default).</summary>
public sealed record SendBothRequest(string? When);
public sealed record SideSendStarted(Guid PlanId, string Side, SendJobView Job);

/// <summary>
/// The event page, K02 (path B, #1089): the two sides of one field event on one page, the auto-balance,
/// walk-ups, and "Send both".
///
/// <para><b>WHO.</b> A co-leader of EVERY side. Field staff are not leaders of a side by default, as in
/// K01's copy rule, and a page that shows both rosters must not open for someone who leads one. Anyone
/// else gets the same 404 as an event that does not exist, so event ids cannot be probed. "Send both"
/// needs the OWNER of every side: README Q3 says the organizer owns both games, and the sender becomes
/// the Tracking game's owner.</para>
///
/// <para><b>MOVING A PLAYER MOVES THEIR ROW.</b> Each side is its own plan with its own roster, so the
/// auto-balance changes the row's plan. Nothing is sent: a side already in Tracking is not balanced
/// here, because Tracking would keep the old side until a send changed it.</para>
/// </summary>
public sealed class FieldEventPageService(
    AppDbContext db, IPlanAccess access, ICurrentUser me, IActivityLog activity, SendCheckService check, SendJobService sends)
{
    /// <summary>Squad names for a single-level squad list, as K02 draws them.</summary>
    private static readonly string[] Nato =
        ["Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel", "India", "Juliet", "Kilo", "Lima", "Mike",
         "November", "Oscar", "Papa", "Quebec", "Romeo", "Sierra", "Tango", "Uniform", "Victor", "Whiskey", "X-ray", "Yankee", "Zulu"];

    private static readonly Regex EmailShape = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.IgnoreCase);

    /// <summary>The roster source a walk-up row carries. Next year's page counts last year's walk-ups by it.</summary>
    public const string WalkUpSource = "Walk-up";

    public async Task<FieldEventPage> ViewAsync(Guid eventId, CancellationToken ct)
    {
        (FieldEvent ev, List<FactionPlan> sides) = await RequireAsync(eventId, PlanRole.CoLeader, ct);
        return await PageAsync(ev, sides, ct);
    }

    public async Task<BalanceDone> BalanceAsync(Guid eventId, CancellationToken ct)
    {
        (FieldEvent ev, List<FactionPlan> sides) = await RequireAsync(eventId, PlanRole.CoLeader, ct);
        if (sides.Any(s => s.Status is PlanStatus.InTracking or PlanStatus.Ended)
            || await db.SendJobs.AnyAsync(j => sides.Select(s => s.Id).Contains(j.FactionPlanId) && j.State != SendJobState.Done, ct))
            throw new ApiProblemException(409, "alreadySent",
                "A side is sent to BLUFOR Tracking, or a send is under way. Move players on each side's roster instead.");

        Guid[] ids = sides.Select(s => s.Id).ToArray();
        List<EventPlayer> rows = await db.EventPlayers
            .Where(p => ids.Contains(p.FactionPlanId) && (p.Status == RosterStatus.OnTheSide || p.Status == RosterStatus.Offered))
            .ToListAsync(ct);

        /* One address on both sides cannot be moved: the roster allows an address once per plan. Say who,
         * so the organizer removes the extra row first. */
        List<string> twice = rows.Where(p => p.Email is not null).GroupBy(p => p.Email!)
            .Where(g => g.Select(p => p.FactionPlanId).Distinct().Count() > 1).Select(g => g.First().Name).ToList();
        if (twice.Count > 0)
            throw new ApiProblemException(409, "onBothSides", $"On both sides: {string.Join(", ", twice.Take(5))}. Remove them from one side first.");

        /* An offered place is held for one person on one side. It stays there and counts against that side. */
        List<EventPlayer> moving = rows.Where(p => p.Status == RosterStatus.OnTheSide).ToList();
        int[] held = sides.Select(s => rows.Count(p => p.Status == RosterStatus.Offered && p.FactionPlanId == s.Id)).ToArray();
        List<int?> caps = sides.Select((s, i) => s.Cap is { } c ? Math.Max(0, c - held[i]) : (int?)null).ToList();

        BalanceResult result = SideBalancer.Balance(
            moving.Select(p => new BalancePlayer(p.Id, p.Name, p.Callsign, p.TeamAffiliation, p.PlayWith,
                Array.IndexOf(ids, p.FactionPlanId), p.SquadId)).ToList(),
            caps);

        for (int s = 0; s < sides.Count; s++)
        {
            List<Squad> squads = await SquadsAsync(sides[s], result.Squads[s], ct);
            foreach (EventPlayer p in moving.Where(p => result.Places[p.Id].Side == s))
            {
                Squad q = squads[result.Places[p.Id].Squad];
                p.FactionPlanId = sides[s].Id;
                p.PlatoonId = q.PlatoonId;
                p.SquadId = q.Id;
            }
            activity.Record(sides[s].Id, "event.balanced", $"{moving.Count(p => result.Places[p.Id].Side == s)} players in {result.Squads[s]} squads");
        }
        await db.SaveChangesAsync(ct);
        return new BalanceDone(await PageAsync(ev, sides, ct), result.Groups, result.Moved, result.Pairs);
    }

    public async Task<WalkUpPlaced> AddWalkUpAsync(Guid eventId, NewWalkUp body, CancellationToken ct)
    {
        (_, List<FactionPlan> sides) = await RequireAsync(eventId, PlanRole.CoLeader, ct);
        string name = Problems.Required(body.Name, "name", "the player's name", 100);
        string? callsign = Problems.Optional(body.Callsign, "callsign", 50);
        string? playWith = Problems.Optional(body.PlayWith, "playWith", 200);
        string? email = Problems.Optional(body.Email, "email", 320)?.ToLowerInvariant();
        if (email is not null && !EmailShape.IsMatch(email)) throw Problems.Invalid("badEmail", "That email does not look right.");

        Guid[] ids = sides.Select(s => s.Id).ToArray();
        if (email is not null && await db.EventPlayers.AnyAsync(p => ids.Contains(p.FactionPlanId)
                && (p.Status == RosterStatus.OnTheSide || p.Status == RosterStatus.Offered) && p.Email == email, ct))
            throw new ApiProblemException(409, "alreadyOnTheEvent", "That email is already on this event.");

        (EventPlayer row, FactionPlan plan, Squad? squad) = await PlaceAsync(sides, name, callsign, email, playWith, WalkUpSource, refuseWhenFull: false, ct);
        activity.Record(plan.Id, "event.walkUp", squad is null ? name : $"{name} · {squad.Name}");
        await db.SaveChangesAsync(ct);
        return new WalkUpPlaced(row.Id, plan.Id, plan.SideName, squad?.Name);
    }

    /// <summary>
    /// "Send both": one Tracking game per side, both sent by the organizer, who becomes owner of both.
    ///
    /// <para><b>EVERY SIDE IS CHECKED BEFORE ANY SIDE STARTS.</b> A side that would refuse is found
    /// before the other side's game exists, so the common failure (a side not ready) starts nothing. A
    /// failure after the first start (Tracking down, a lock taken that second) leaves the first side
    /// sending; the page shows each side's state and its own send page retries it.</para>
    /// </summary>
    public async Task<IReadOnlyList<SideSendStarted>> SendBothAsync(Guid eventId, SendBothRequest body, CancellationToken ct)
    {
        (_, List<FactionPlan> sides) = await RequireAsync(eventId, PlanRole.Owner, ct);
        string when = (body.When ?? "evening").Trim().ToLowerInvariant();
        if (when is not ("now" or "evening")) throw Problems.Invalid("badWhen", "Choose now or the evening before.");

        var problems = new List<string>();
        foreach (FactionPlan s in sides)
        {
            if (s.Status is PlanStatus.InTracking or PlanStatus.Ended
                || await db.SendJobs.AnyAsync(j => j.FactionPlanId == s.Id && (j.State != SendJobState.Done || j.Kind == SendJobKinds.Send), ct))
            {
                problems.Add($"{s.SideName} is already sent or sending");
                continue;
            }
            SendCheck c = await check.CheckAsync(s.Id, ct);
            if (!c.CanSend) problems.Add($"{s.SideName}: {c.Readiness.Text}");
        }
        if (problems.Count > 0)
            throw new ApiProblemException(409, "notReady", $"Nothing was sent. {string.Join(". ", problems)}.");

        var started = new List<SideSendStarted>();
        foreach (FactionPlan s in sides)
            started.Add(new SideSendStarted(s.Id, s.SideName, await sends.StartAsync(s.Id, new StartSendRequest("new", when), ct)));
        return started;
    }

    /// <summary>
    /// Puts one new player on the event, unsaved: the walk-up (K02) and the sign-up page (K03) share it. The
    /// side is the named friend's when it has a place, else the smaller side with a place (#1089 acceptance).
    /// The squad is the friend's on that side, else the side's smallest; none when the side has no squads yet,
    /// and the auto-balance places them later.
    ///
    /// <para><paramref name="refuseWhenFull"/>: the sign-up page refuses when every side is at its cap. The gate
    /// does not: a walk-up is standing at the gate, and the organizer decides there.</para>
    /// </summary>
    internal async Task<(EventPlayer Row, FactionPlan Plan, Squad? Squad)> PlaceAsync(
        IReadOnlyList<FactionPlan> sides, string name, string? callsign, string? email, string? playWith, string source,
        bool refuseWhenFull, CancellationToken ct)
    {
        Guid[] ids = sides.Select(s => s.Id).ToArray();
        var rows = await db.EventPlayers.AsNoTracking()
            .Where(p => ids.Contains(p.FactionPlanId) && (p.Status == RosterStatus.OnTheSide || p.Status == RosterStatus.Offered))
            .Select(p => new { p.FactionPlanId, p.Name, p.Callsign, p.SquadId })
            .ToListAsync(ct);
        List<int> counts = sides.Select(s => rows.Count(r => r.FactionPlanId == s.Id)).ToList();
        if (refuseWhenFull && sides.Select((s, i) => s.Cap is { } cap && counts[i] >= cap).All(full => full))
            throw new ApiProblemException(409, "eventFull", "Every place is taken.");

        /* The friend they named, if one is here: the first match, on a callsign or a full name. */
        HashSet<string> named = SideBalancer.Named(playWith).ToHashSet();
        var friend = rows.FirstOrDefault(r => named.Contains(SideBalancer.Key(r.Callsign)) || named.Contains(SideBalancer.Key(r.Name)));
        int side = SideBalancer.WalkUpSide(counts, sides.Select(s => s.Cap).ToList(),
            friend is null ? null : Array.IndexOf(ids, friend.FactionPlanId));
        FactionPlan plan = sides[side];

        Squad? squad = friend?.SquadId is { } fs && friend.FactionPlanId == plan.Id
            ? await db.Squads.FirstAsync(q => q.Id == fs, ct)
            : (await db.Squads.Where(q => q.Platoon.FactionPlanId == plan.Id && !q.Platoon.IsCommandElement)
                .Select(q => new { Squad = q, q.Platoon.Order, Size = q.Players.Count(p => p.Status == RosterStatus.OnTheSide) })
                .ToListAsync(ct))
                .OrderBy(x => x.Size).ThenBy(x => x.Order).ThenBy(x => x.Squad.Order).Select(x => x.Squad).FirstOrDefault();

        var row = new EventPlayer
        {
            FactionPlanId = plan.Id, Name = name, Callsign = callsign, Email = email, PlayWith = playWith,
            Status = RosterStatus.OnTheSide, ImportSource = source, PlatoonId = squad?.PlatoonId, SquadId = squad?.Id,
        };
        db.EventPlayers.Add(row);
        return (row, plan, squad);
    }

    // ── Reading ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The event and its sides, or 404 when the caller is below <paramref name="minimum"/> on ANY side.
    /// One answer for "no such event" and "not yours", so ids cannot be probed.
    /// </summary>
    internal async Task<(FieldEvent, List<FactionPlan>)> RequireAsync(Guid eventId, PlanRole minimum, CancellationToken ct)
    {
        FieldEvent? ev = await db.FieldEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, ct);
        List<FactionPlan> sides = ev is null ? [] : await db.FactionPlans.AsNoTracking()
            .Where(p => p.FieldEventId == eventId).OrderBy(p => p.CreatedAt).ToListAsync(ct);
        foreach (FactionPlan s in sides)
            if (await access.RoleAsync(s.Id, ct) < minimum) { sides.Clear(); break; }
        if (ev is null || sides.Count == 0)
            throw new ApiProblemException(404, "noSuchEvent", "That event is not one you run.");
        return (ev, sides);
    }

    private async Task<FieldEventPage> PageAsync(FieldEvent ev, List<FactionPlan> sides, CancellationToken ct)
    {
        Guid[] ids = sides.Select(s => s.Id).ToArray();
        var players = await db.EventPlayers.AsNoTracking()
            .Where(p => ids.Contains(p.FactionPlanId) && p.Status == RosterStatus.OnTheSide)
            .Select(p => new { p.Id, p.FactionPlanId, p.SquadId, p.Name, p.Callsign, p.TeamAffiliation, p.PlayWith, p.ImportSource })
            .ToListAsync(ct);
        var squads = await db.Squads.AsNoTracking()
            .Where(q => ids.Contains(q.Platoon.FactionPlanId) && !q.Platoon.IsCommandElement)
            .OrderBy(q => q.Platoon.Order).ThenBy(q => q.Order)
            .Select(q => new { q.Id, q.Name, q.Platoon.FactionPlanId })
            .ToListAsync(ct);
        var jobs = await db.SendJobs.AsNoTracking()
            .Where(j => ids.Contains(j.FactionPlanId) && j.Kind == SendJobKinds.Send)
            .Select(j => new { j.FactionPlanId, j.State }).ToListAsync(ct);

        string SendState(FactionPlan s)
        {
            if (s.Status == PlanStatus.InTracking || jobs.Any(j => j.FactionPlanId == s.Id && j.State == SendJobState.Done)) return "inTracking";
            return jobs.FirstOrDefault(j => j.FactionPlanId == s.Id && j.State != SendJobState.Done)?.State switch
            {
                SendJobState.Scheduled => "scheduled",
                SendJobState.Stopped => "stopped",
                SendJobState.Queued or SendJobState.Running => "sending",
                _ => "notSent",
            };
        }

        List<EventSideView> sideViews = sides.Select(s => new EventSideView(
            s.Id, s.SideName, s.SideColor, s.Cap,
            players.Count(p => p.FactionPlanId == s.Id),
            players.Count(p => p.FactionPlanId == s.Id && p.SquadId is null),
            SendState(s),
            squads.Where(q => q.FactionPlanId == s.Id).Select(q => new EventSquadView(q.Id, q.Name, players.Count(p => p.SquadId == q.Id))).ToList()))
            .ToList();

        int friendGroups = SideBalancer.Groups(players
            .Select(p => new BalancePlayer(p.Id, p.Name, p.Callsign, p.TeamAffiliation, p.PlayWith, -1, null)).ToList())
            .Count(g => g.Count > 1);

        /* Last year's walk-ups, when this year was copied: K02's "last year: 18". Null when there is no last year. */
        int? walkUps = ev.CopiedFromId is { } from
            ? await db.EventPlayers.CountAsync(p => p.FactionPlan.FieldEventId == from && p.ImportSource == WalkUpSource, ct)
            : null;
        string? copiedFrom = ev.CopiedFromId is { } c ? await db.FieldEvents.Where(e => e.Id == c).Select(e => e.Name).FirstOrDefaultAsync(ct) : null;
        string? fieldName = ev.FieldId is { } f ? await db.Fields.Where(x => x.Id == f).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;

        /* Counts only. A leaders-only section or point is counted, never shown: the page is for co-leaders of
         * both sides, and the text stays behind each side's own briefing and map pages. */
        var sections = await db.InfoSections.AsNoTracking().Where(x => ids.Contains(x.FactionPlanId))
            .Select(x => new { x.PublishedAt }).ToListAsync(ct);
        int points = await db.MapPois.CountAsync(x => ids.Contains(x.FactionPlanId), ct);
        int nets = await db.RadioNets.CountAsync(x => ids.Contains(x.FactionPlanId), ct);

        return new FieldEventPage(ev.Id, ev.FieldId, fieldName, ev.Name, ev.StartsOn, ev.StartsAtTime, ev.EndsAtTime, ev.TimeZone,
            copiedFrom, players.Count(p => p.ImportSource == "Ticket export"), walkUps, friendGroups, sideViews,
            new EventBriefingView(sections.Count, sections.Count(x => x.PublishedAt is not null), ev.CopiedFromId is not null),
            new EventMapView(sides.Any(s => s.AoBoundaryGeoJson is not null), points), nets, ev.SignUpPublishedAt);
    }

    /// <summary>
    /// The side's squads, at least <paramref name="needed"/> of them: K02's single-level list. The squads
    /// live under one platoon, the side's first that is not a command element, made when there is none.
    /// Squads already there are kept, in their order; new ones take the next free NATO name.
    /// </summary>
    private async Task<List<Squad>> SquadsAsync(FactionPlan side, int needed, CancellationToken ct)
    {
        Platoon? platoon = await db.Platoons.Include(p => p.Squads)
            .Where(p => p.FactionPlanId == side.Id && !p.IsCommandElement).OrderBy(p => p.Order).FirstOrDefaultAsync(ct);
        if (platoon is null)
        {
            platoon = new Platoon { Id = Guid.NewGuid(), FactionPlanId = side.Id, Name = side.SideName, Order = 1 };
            db.Platoons.Add(platoon);
        }
        List<Squad> squads = platoon.Squads.OrderBy(q => q.Order).ToList();
        HashSet<string> used = squads.Select(q => q.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int order = squads.Count == 0 ? 0 : squads.Max(q => q.Order);
        IEnumerator<string> names = Nato.Where(n => !used.Contains(n)).Concat(Enumerable.Range(1, 999).Select(i => $"Squad {i}")).GetEnumerator();
        while (squads.Count < needed)
        {
            names.MoveNext();
            var q = new Squad { Id = Guid.NewGuid(), PlatoonId = platoon.Id, Platoon = platoon, Name = names.Current, Order = ++order };
            db.Squads.Add(q);
            squads.Add(q);
        }
        return squads;
    }
}
