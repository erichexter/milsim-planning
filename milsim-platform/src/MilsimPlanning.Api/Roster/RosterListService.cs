using System.Globalization;
using System.Linq.Expressions;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Roster;

/// <summary>
/// The roster screen, R01/R02/R06 (#1007).
/// </summary>
public sealed class RosterListService(AppDbContext db, IPlanAccess access, ICurrentUser me)
{
    /// <summary>
    /// R01 says it plainly under the heading: "Emails are shown to co-leaders and unit leaders
    /// only." S03 narrows it: a unit leader sees the addresses of their OWN unit (#1226, M5).
    ///
    /// <para>A side has hundreds of players and every one of them can read the roster. Handing all
    /// of them every address turns a roster into a mailing list for whoever asks.</para>
    /// </summary>
    private static bool MaySeeAnyEmail(PlanRole role) => role >= PlanRole.SquadLeader;

    public async Task<RosterPage> ListAsync(
        Guid planId, string? tab, string? search, int page, int perPage, CancellationToken ct,
        string? sort = null, string? dir = null)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.Player, ct);
        bool staffView = PlanAccess.IsStaff(role);
        bool emails = MaySeeAnyEmail(role);

        /* WHOSE ADDRESS THIS CALLER MAY READ. Staff: all. A platoon leader: their platoon. A squad
         * leader: their squad. Anybody else, or a leader not yet put in a unit: nobody's. One
         * predicate, used for the column and for the search, so the search cannot read what the
         * column hides. */
        Guid? myPlatoon = null, mySquad = null;
        if (emails && !staffView)
        {
            Guid accountId = me.AccountId;
            var mine = await db.EventPlayers.AsNoTracking()
                .Where(p => p.FactionPlanId == planId && p.AccountId == accountId
                            && p.Status == RosterStatus.OnTheSide)
                .Select(p => new { p.PlatoonId, p.SquadId })
                .FirstOrDefaultAsync(ct);
            myPlatoon = mine?.PlatoonId;
            mySquad = mine?.SquadId;
        }
        bool platoonLeader = role == PlanRole.PlatoonLeader;

        IQueryable<EventPlayer> all = db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId);

        /* An unclaimed place is not a player. It has nobody behind it, so it belongs on C03b and
         * not on the roster: a leader counting heads must not count names nobody has taken. */
        all = all.Where(p => p.Email != null);

        /* A PLAYER SEES ONLY WHO HOLDS A PLACE (#1226, M4). Somebody a leader turned away, somebody
         * waiting for approval and somebody on the waitlist are not on the side. The board's P02b
         * promises a waiting player "sees nothing of the plan", and the same must hold for
         * everybody else's view of them. Staff keep every row: they decide those cases. */
        if (!staffView) all = all.Where(p => p.Status == RosterStatus.OnTheSide);

        /* The four working counts are staff business too: "waiting 1" tells a player somebody is
         * being held back, and "email not confirmed" tells them whose address is unchecked. */
        var counts = new RosterCounts(
            All: await all.CountAsync(ct),
            /* "ON THE SIDE" HAS ONE MEANING: holding a place (OnTheSide or Offered), the same rule
             * Recruiting and the overview use. `All` also counts waiting, waitlisted, declined and
             * lapsed rows, so printing it as "on the side" showed BARON 230 here against 200 of 200
             * on the overview (M6, #1229). `All` stays for the empty state and the tab. */
            OnTheSide: await all.CountAsync(
                p => p.Status == RosterStatus.OnTheSide || p.Status == RosterStatus.Offered, ct),
            NotAssigned: await all.CountAsync(p => p.SquadId == null, ct),
            EmailNotConfirmed: staffView ? await all.CountAsync(p => p.AccountId == null, ct) : 0,
            JoinedByLink: staffView ? await all.CountAsync(p => p.JoinedByLinkAt != null, ct) : 0,
            WaitingApproval: staffView ? await all.CountAsync(p => p.Status == RosterStatus.WaitingForApproval, ct) : 0,
            Waitlisted: staffView ? await all.CountAsync(p => p.Status == RosterStatus.Waitlisted, ct) : 0);

        IQueryable<EventPlayer> rows = tab switch
        {
            "notAssigned" => all.Where(p => p.SquadId == null),
            "emailNotConfirmed" when staffView => all.Where(p => p.AccountId == null),
            "joinedByLink" when staffView => all.Where(p => p.JoinedByLinkAt != null),
            "waitingApproval" when staffView => all.Where(p => p.Status == RosterStatus.WaitingForApproval),
            "waitlisted" when staffView => all.Where(p => p.Status == RosterStatus.Waitlisted),
            _ => all,
        };

        if (!string.IsNullOrWhiteSpace(search))
        {
            string q = search.Trim().ToLowerInvariant();
            /* Searching an address is a STAFF search. Letting a player type a guess and watch the
             * count change would hand them the addresses the column already hides. */
            rows = rows.Where(p => p.Name.ToLower().Contains(q)
                                   || (p.Callsign != null && p.Callsign.ToLower().Contains(q))
                                   || (p.TeamAffiliation != null && p.TeamAffiliation.ToLower().Contains(q))
                                   || (emails && p.Email != null && p.Email.ToLower().Contains(q)
                                       && (staffView
                                           || (platoonLeader
                                               ? myPlatoon != null && p.PlatoonId == myPlatoon
                                               : mySquad != null && p.SquadId == mySquad))));
        }

        /* R01 and R06 both show ONE role column, and for staff it shows their plan role, not
         * their unit role. Without this the faction leader reads as "Player", which is how the
         * first version shot the board. Staff is a short list, so it is one lookup and not a
         * join per row. */
        var staff = await db.FactionStaff.AsNoTracking()
            .Where(f => f.FactionPlanId == planId)
            .Select(f => new { f.AccountId, f.Role })
            .ToDictionaryAsync(f => f.AccountId, f => f.Role, ct);

        int matching = await rows.CountAsync(ct);
        perPage = Math.Clamp(perPage, 1, 200);
        page = Math.Max(1, page);

        var items = await Sorted(rows, planId, sort, dir == "desc", staffView)
            .Skip((page - 1) * perPage)
            .Take(perPage)
            .Select(p => new RosterRow(
                p.Id,
                p.Name,
                emails && (staffView
                           || (platoonLeader
                               ? myPlatoon != null && p.PlatoonId == myPlatoon
                               : mySquad != null && p.SquadId == mySquad))
                    ? p.Email : null,
                p.Callsign,
                p.TeamAffiliation,
                p.Platoon != null ? p.Platoon.Name : null,
                p.Squad != null ? p.Squad.Name : null,
                p.UnitRole.ToString(),
                staffView && p.AccountId != null,
                staffView && p.JoinedByLinkAt != null,
                staffView ? p.Status.ToString() : null,
                p.AccountId))
            .ToListAsync(ct);

        var withRole = items
            .Select(r => r with
            {
                UnitRole = StaffOrUnitRole(r, staff),
                /* THE ACCOUNT ID IS TRACKING'S USER ID. It was only here to work out the role above,
                 * and it went to every player (#1226, M4). Staff keep it; nobody else gets it. */
                AccountIdForRole = staffView ? r.AccountIdForRole : null,
            })
            .ToList();

        return new RosterPage(withRole, counts, matching, page, perPage, emails);
    }

    /// <summary>
    /// R01 column sort (#1082, Review 2 Minor 24).
    ///
    /// <para>THE SERVER SORTS, NOT THE BROWSER. The roster comes 50 to a page, and a side has 300
    /// and more. Sorting one page in the browser would show "A to Z" that is only A to Z of the
    /// first 50 names.</para>
    ///
    /// <para>STABLE: every order ends on the name and then the row id. Two players with the same
    /// team keep the same places on every load and on every page, so paging never skips or
    /// repeats a row.</para>
    ///
    /// <para>EMPTY LAST: "Not assigned" and "—" go to the bottom in both directions. A leader who
    /// sorts by unit wants the units, not 26 blanks at the top.</para>
    ///
    /// <para>CASE DOES NOT COUNT. Postgres on Alpine (dev, CI and production) compares text byte by
    /// byte, so "Zulu" came before "alpha" and a pasted "mike smith" went below every capital
    /// letter. Each text key is compared in lower case (second review of #1082).</para>
    /// </summary>
    private IOrderedQueryable<EventPlayer> Sorted(
        IQueryable<EventPlayer> rows, Guid planId, string? sort, bool desc, bool staffView)
    {
        IOrderedQueryable<EventPlayer> ordered;
        switch (sort)
        {
            case "callsign":
                ordered = rows.OrderBy(p => p.Callsign == null);
                ordered = desc ? ordered.ThenByDescending(p => p.Callsign!.ToLower()) : ordered.ThenBy(p => p.Callsign!.ToLower());
                break;
            case "team":
                ordered = rows.OrderBy(p => p.TeamAffiliation == null);
                ordered = desc ? ordered.ThenByDescending(p => p.TeamAffiliation!.ToLower()) : ordered.ThenBy(p => p.TeamAffiliation!.ToLower());
                break;
            case "unit":
                /* The order the leader gave the units on H01, not the alphabet: "10th Plt" must
                 * not come before "2nd Plt". The squad comes after its platoon. */
                ordered = rows.OrderBy(p => p.Platoon == null);
                ordered = desc
                    ? ordered.ThenByDescending(p => p.Platoon!.Order).ThenByDescending(p => p.Platoon!.Name.ToLower())
                             .ThenBy(p => p.Squad == null)
                             .ThenByDescending(p => p.Squad!.Order).ThenByDescending(p => p.Squad!.Name.ToLower())
                    : ordered.ThenBy(p => p.Platoon!.Order).ThenBy(p => p.Platoon!.Name.ToLower())
                             .ThenBy(p => p.Squad == null)
                             .ThenBy(p => p.Squad!.Order).ThenBy(p => p.Squad!.Name.ToLower());
                break;
            case "role":
                /* The role the column SHOWS: faction leader, co-leader, platoon leader, squad
                 * leader, player. A staff row is ranked by its plan role, the same rule as
                 * StaffOrUnitRole, so the sort agrees with what is printed. Ascending is the
                 * chain of command from the top. */
                Expression<Func<EventPlayer, int>> rank = p =>
                    db.FactionStaff
                        .Where(f => f.FactionPlanId == planId && f.AccountId == p.AccountId)
                        .Select(f => (int?)(10 + (int)f.Role))
                        .FirstOrDefault() ?? (int)p.UnitRole;
                ordered = desc ? rows.OrderBy(rank) : rows.OrderByDescending(rank);
                break;
            /* STAFF ONLY. A player's view prints no email state, so a sort on it would hand them
             * what the column hides: who has confirmed, read off the row order. A player who asks
             * for it gets the plain name order. Ascending puts the unconfirmed first, because
             * those are the rows a leader has to chase. */
            case "email" when staffView:
                ordered = desc ? rows.OrderBy(p => p.AccountId == null) : rows.OrderByDescending(p => p.AccountId == null);
                break;
            default:
                return desc
                    ? rows.OrderByDescending(p => p.Name.ToLower()).ThenByDescending(p => p.Id)
                    : rows.OrderBy(p => p.Name.ToLower()).ThenBy(p => p.Id);
        }
        return ordered.ThenBy(p => p.Name.ToLower()).ThenBy(p => p.Id);
    }

    /// <summary>
    /// One role for the board's one column. A co-leader is a co-leader whatever squad they are in.
    /// </summary>
    private static string StaffOrUnitRole(RosterRow row, IReadOnlyDictionary<Guid, StaffRole> staff)
    {
        if (row.AccountIdForRole is Guid id && staff.TryGetValue(id, out StaffRole s))
        {
            return s == StaffRole.Owner ? "FactionLeader" : "CoLeader";
        }
        return row.UnitRole;
    }

    /// <summary>
    /// The roster as a CSV, for the beta rollback: a leader must be able to take their list and
    /// run the event from a spreadsheet if Planning is not there on the day.
    /// </summary>
    public async Task<string> ExportCsvAsync(Guid planId, CancellationToken ct)
    {
        /* STAFF ONLY. The export carries every address in one file, which is the thing R01 keeps
         * off a player's screen. */
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);

        var rows = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.Email != null)
            .OrderBy(p => p.Name)
            .Select(p => new
            {
                p.Name, p.Email, p.Callsign, p.TeamAffiliation,
                Platoon = p.Platoon != null ? p.Platoon.Name : null,
                Squad = p.Squad != null ? p.Squad.Name : null,
                Role = p.UnitRole.ToString(),
                Confirmed = p.AccountId != null,
                Status = p.Status.ToString(),
            })
            .ToListAsync(ct);

        var sb = new StringBuilder();
        sb.AppendLine("Name,Email,Callsign,Team,Platoon,Squad,Role,Email confirmed,Status");
        foreach (var r in rows)
        {
            sb.AppendLine(string.Join(',', new[]
            {
                Csv(r.Name), Csv(r.Email), Csv(r.Callsign), Csv(r.TeamAffiliation),
                Csv(r.Platoon), Csv(r.Squad), Csv(r.Role),
                r.Confirmed ? "yes" : "no", Csv(r.Status),
            }));
        }
        return sb.ToString();
    }

    /// <summary>
    /// One CSV field.
    ///
    /// <para>A leading =, +, - or @ is prefixed with an apostrophe. Excel reads those as formulas,
    /// so a callsign like "=cmd" becomes code the moment a leader opens their own roster.</para>
    /// </summary>
    private static string Csv(string? value)
    {
        string v = value ?? "";
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
        return v.Contains(',') || v.Contains('"') || v.Contains('\n') || v.Contains('\r')
            ? '"' + v.Replace("\"", "\"\"") + '"'
            : v;
    }
}

public sealed record RosterRow(
    Guid Id, string Name, string? Email, string? Callsign, string? Team,
    string? Platoon, string? Squad, string UnitRole,
    bool EmailConfirmed, bool JoinedByLink, string? Status, Guid? AccountIdForRole = null);

public sealed record RosterCounts(
    int All, int OnTheSide, int NotAssigned, int EmailNotConfirmed, int JoinedByLink, int WaitingApproval, int Waitlisted);

public sealed record RosterPage(
    IReadOnlyList<RosterRow> Players, RosterCounts Counts,
    int Matching, int Page, int PerPage, bool ShowsEmails);
