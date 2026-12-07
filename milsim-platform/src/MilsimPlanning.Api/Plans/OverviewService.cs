using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Plans;

// ── The overview wire shapes (E01/E02, #1009) ─────────────────────────────────────────────────

/// <summary>The facts banner and the title block on E01: what the leader typed in (C01/C02).</summary>
public sealed record OverviewFacts(
    string EventName,
    string SideName,
    string ShortName,
    string SideColor,
    string Status,
    string OpforName,
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    string? FieldName,
    string? EventSiteUrl,
    string? JoinSlug,
    TimeOnly? GateOpensAtTime,
    TimeOnly? StartsAtTime,
    TimeOnly? EndsAtTime,
    string? TimeZone);

/// <summary>The four stat cards on E01. Every number is one a leader acts on, so each is plain.</summary>
public sealed record OverviewCounts(
    int SignedUp,
    int? Cap,
    int InASquad,
    int NotAssigned,
    int ChangeRequestsWaiting,
    /// <summary>Whole days from today to the start date, or null when no start date is set yet.</summary>
    int? DaysToEvent);

/// <summary>
/// A leader row in the "Leaders" panel (E01). The staff list, trimmed to the top of it. AccountId is
/// null, and left out of the JSON, in the player shell (#1245): an account id is not for a plain player.
/// </summary>
public sealed record OverviewLeader(
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Guid? AccountId, string Name, string? Callsign, string RoleLabel);

/// <summary>One line in "Recent activity" (E01). Rendered on the server so the web and an assistant read it the same.</summary>
public sealed record OverviewActivity(string Text, string Icon, DateTimeOffset At, string Via);

/// <summary>
/// One row of "Ready to send Raven to Tracking?" (E01).
///
/// <para>Only features that exist in this milestone get a row (#1009 acceptance: "Readiness rows for
/// later features hidden until they exist"). M1a ships Event facts, Recruiting and Roster, so those
/// three are here. Units, Briefing, Map and Radio add their own row in the issue that builds each,
/// next to the service it reads, so the panel never shows a check for a screen a leader cannot open.</para>
/// </summary>
public sealed record ReadinessRow(string Key, string Title, string State, string Detail, string? ActionLabel, string? ActionPath);

public sealed record OverviewView(
    Guid PlanId,
    string MyRole,
    /// <summary>The reader's own callsign on this side, for the E03 "signed in as …" line. Null for staff with no roster row.</summary>
    string? MyCallsign,
    OverviewFacts Facts,
    OverviewCounts Counts,
    IReadOnlyList<OverviewLeader> Leaders,
    int LeaderTotal,
    IReadOnlyList<OverviewActivity> Activity,
    IReadOnlyList<ReadinessRow> Readiness,
    /// <summary>
    /// Whether the "Review and send" action is live yet. Send to Tracking (G01) is a later milestone,
    /// so M1a shows the readiness rows without a send button rather than a button that does nothing
    /// (BUILD-PLAN 5: "do not show placeholder data a leader could plan around").
    /// </summary>
    bool SendAvailable,
    /// <summary>
    /// "sending" or "stopped" while a send of this side is live (#1052), else null. G04 draws "SENDING
    /// STOPPED" under the side's name, so the leader sees it from every page.
    /// </summary>
    string? SendState = null);

/// <summary>
/// The faction overview (E01/E02, #1009): the workspace home a leader lands on. It gathers the facts,
/// the four counts, the leaders and the recent activity in one query set, and the readiness rows for
/// the features that exist this milestone.
///
/// <para>Unit leaders and up may read it (<see cref="PlanRole.SquadLeader"/>): a squad or platoon
/// leader views the side here. A plain player may NOT: the page carries the staff's recent activity,
/// the change requests waiting, and a staffer's address when they have no display name, and R01 keeps
/// addresses to co-leaders and unit leaders. Editing lives behind its own routes, each of which asks
/// for CoLeader, which is where E03 ("Roster editing is for BARON and his co-leaders") comes from.</para>
/// </summary>
public sealed class OverviewService(AppDbContext db, ICurrentUser me, IPlanAccess access, TimeProvider clock)
{
    /// <summary>How many leader rows E01 draws before "Manage". The seed side has three.</summary>
    private const int LeadersShown = 6;

    /// <summary>How many activity lines E01 draws before "All".</summary>
    private const int ActivityShown = 6;

    public async Task<OverviewView> GetAsync(Guid planId, CancellationToken ct = default)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.SquadLeader, ct);
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);

        /* COUNT PLACES WITH THE SAME RULE THE CAP ENFORCES (RecruitingService: OnTheSide + Offered).
         * A separate count would drift from the one that decides whether the next person waits, and
         * the two would disagree on the day it matters (BUILD-PLAN 5). */
        List<EventPlayer> held = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId
                        && (p.Status == RosterStatus.OnTheSide || p.Status == RosterStatus.Offered))
            .Select(p => new EventPlayer { Id = p.Id, SquadId = p.SquadId })
            .ToListAsync(ct);
        int signedUp = held.Count;
        int inASquad = held.Count(p => p.SquadId is not null);
        int notAssigned = signedUp - inASquad;

        int changeRequestsWaiting = await db.RosterChangeRequests.AsNoTracking()
            .CountAsync(r => r.FactionPlanId == planId && r.Status == RosterChangeStatus.Pending, ct);

        int? daysToEvent = plan.StartsOn is { } starts
            ? starts.DayNumber - DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).DayNumber
            : null;

        var counts = new OverviewCounts(signedUp, plan.Cap, inASquad, notAssigned, changeRequestsWaiting, daysToEvent);

        var staffRows = await db.FactionStaff.AsNoTracking()
            .Where(s => s.FactionPlanId == planId)
            .OrderByDescending(s => s.Role).ThenBy(s => s.AddedAt)
            .Select(s => new { s.AccountId, s.Account.DisplayName, s.Account.Email, s.Role })
            .ToListAsync(ct);
        int leaderTotal = staffRows.Count;

        /* The leaders' callsigns in ONE query, not one round trip per row: a leader is a roster row
         * too, and the card draws "ATLAS · Jo Park". A staffer who is not on the roster has none. */
        Dictionary<Guid, string?> callsigns = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.AccountId != null && p.Callsign != null)
            .GroupBy(p => p.AccountId!.Value)
            .Select(g => new { AccountId = g.Key, Callsign = g.Max(p => p.Callsign) })
            .ToDictionaryAsync(x => x.AccountId, x => x.Callsign, ct);

        List<OverviewLeader> leaders = staffRows.Take(LeadersShown).Select(s => new OverviewLeader(
            s.AccountId,
            s.DisplayName ?? s.Email,
            callsigns.GetValueOrDefault(s.AccountId),
            s.Role == StaffRole.Owner ? "Faction leader" : "Co-leader")).ToList();

        List<OverviewActivity> activity = await ActivityAsync(planId, ct);

        var readiness = Readiness(plan, counts);

        string? myCallsign = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.AccountId == me.AccountId && p.Callsign != null)
            .Select(p => p.Callsign)
            .FirstOrDefaultAsync(ct);

        return new OverviewView(
            planId, FactionPlanService.RoleName(role), myCallsign, Facts(plan), counts, leaders, leaderTotal, activity, readiness,
            SendAvailable: false,
            SendState: await SendStateAsync(planId, ct));
    }

    /// <summary>
    /// The workspace shell for a plain player (#1245). Every plan page sits inside the shell, and the shell
    /// used to load the staff overview, which refuses a plain player (403). So no player could open any
    /// player page. This is the small view that shell needs and nothing else.
    ///
    /// <para>It has the SAME shape as the overview, so the pages keep one type, but it carries none of the
    /// staff's data: the counts are zero, and there are no activity lines or readiness rows. The only
    /// leader is the faction leader, by display name and callsign, never an email address (R01 keeps
    /// addresses to co-leaders and unit leaders). The join link is left out: a player has no use for it.</para>
    /// </summary>
    public async Task<OverviewView> GetPlayerShellAsync(Guid planId, CancellationToken ct = default)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.Player, ct);
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);

        var owner = await db.FactionStaff.AsNoTracking()
            .Where(s => s.FactionPlanId == planId && s.Role == StaffRole.Owner)
            .Select(s => new { s.AccountId, s.Account.DisplayName })
            .FirstOrDefaultAsync(ct);
        string? ownerCallsign = owner is null ? null : await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.AccountId == owner.AccountId && p.Callsign != null)
            .Select(p => p.Callsign).FirstOrDefaultAsync(ct);
        List<OverviewLeader> leaders = owner is null
            ? []
            : [new OverviewLeader(null, owner.DisplayName ?? "Faction leader", ownerCallsign, "Faction leader")];

        string? myCallsign = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.AccountId == me.AccountId && p.Callsign != null)
            .Select(p => p.Callsign)
            .FirstOrDefaultAsync(ct);

        return new OverviewView(
            planId, FactionPlanService.RoleName(role), myCallsign,
            Facts(plan) with { JoinSlug = null },
            new OverviewCounts(0, plan.Cap, 0, 0, 0, null),
            leaders, leaders.Count, [], [],
            SendAvailable: false,
            SendState: null);
    }

    private async Task<string?> SendStateAsync(Guid planId, CancellationToken ct)
    {
        SendJobState? live = await db.SendJobs.AsNoTracking().Where(j => j.FactionPlanId == planId && j.State != SendJobState.Done)
            .Select(j => (SendJobState?)j.State).FirstOrDefaultAsync(ct);
        return live switch { SendJobState.Stopped => "stopped", null => null, _ => "sending" };
    }

    private static OverviewFacts Facts(FactionPlan p) => new(
        p.EventName, p.SideName, p.ShortName ?? p.SideName, p.SideColor, p.Status.ToString(), p.OpforName,
        p.StartsOn, p.EndsOn, p.FieldName, p.EventSiteUrl, p.JoinSlug, p.GateOpensAtTime, p.StartsAtTime, p.EndsAtTime, p.TimeZone);

    private async Task<List<OverviewActivity>> ActivityAsync(Guid planId, CancellationToken ct)
    {
        /* PlanActivity has no Account navigation, so join by hand to name the actor. A left join keeps
         * a row whose account was deleted; the renderer falls back to "A leader". */
        var rows = await (from a in db.PlanActivities.AsNoTracking()
                          where a.FactionPlanId == planId
                          orderby a.At descending
                          join acct in db.Accounts on a.AccountId equals acct.Id into j
                          from acct in j.DefaultIfEmpty()
                          select new { a.Action, a.Detail, a.Via, a.At, Actor = acct != null ? acct.DisplayName : null })
            .Take(ActivityShown)
            .ToListAsync(ct);
        return rows.Select(a => new OverviewActivity(
            ActivityText.Render(a.Action, a.Detail, a.Actor), ActivityText.Icon(a.Action), a.At, a.Via)).ToList();
    }

    /// <summary>
    /// The readiness rows for M1a. Event facts, Recruiting and Roster are the three screens this
    /// milestone ships; the later features add their own row when they land.
    /// </summary>
    private static IReadOnlyList<ReadinessRow> Readiness(FactionPlan p, OverviewCounts c)
    {
        var rows = new List<ReadinessRow>();

        bool factsReady = p.StartsOn is not null && !string.IsNullOrWhiteSpace(p.FieldName);
        rows.Add(new ReadinessRow("facts", "Event facts",
            factsReady ? "ok" : "todo",
            factsReady
                ? $"{DatesLine(p)} · {FieldName(p)}"
                : "Add the dates and the field so the game can be made.",
            "Edit", "facts"));

        bool recruitingReady = !string.IsNullOrWhiteSpace(p.JoinSlug) || c.SignedUp > 0;
        rows.Add(new ReadinessRow("recruiting", "Recruiting",
            recruitingReady ? "ok" : "todo",
            c.SignedUp > 0 ? $"{c.SignedUp} on {p.ShortName ?? p.SideName}" : "No one on the side yet.",
            "Open", "recruiting"));

        bool rosterReady = c.SignedUp > 0 && c.NotAssigned == 0;
        rows.Add(new ReadinessRow("roster", "Roster",
            c.SignedUp == 0 ? "todo" : rosterReady ? "ok" : "warn",
            c.SignedUp == 0
                ? "No players to assign yet."
                : $"{c.SignedUp} signed up · {c.InASquad} in a squad · {c.NotAssigned} not assigned",
            c.NotAssigned > 0 ? $"Assign {c.NotAssigned}" : "Open", "roster"));

        return rows;
    }

    private static string FieldName(FactionPlan p) => string.IsNullOrWhiteSpace(p.FieldName) ? "no field yet" : p.FieldName!;

    private static string DatesLine(FactionPlan p)
    {
        if (p.StartsOn is not { } s) return "no dates yet";
        string start = s.ToString("MMM d");
        if (p.EndsOn is { } e && e != s) return $"{start}–{e.ToString("MMM d")}";
        return start;
    }
}
