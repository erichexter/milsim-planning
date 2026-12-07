using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Announcements;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Plans;
using MilsimPlanning.Api.Radio;
using MilsimPlanning.Api.Recruiting;

namespace MilsimPlanning.Api.Roster;

public sealed record SquadMate(string Name, string? Callsign, string? Role, bool IsMe, bool AskedToMove);
public sealed record HomeNet(string Name, string UnitName, string Primary, string? Alternate);
public sealed record HomeAnnouncement(string Subject, string Body, DateTime SentAt);

/// <summary>
/// The player home, boards P05 (phone) and P06 (desktop), for ONE person on ONE side (#1037).
///
/// <para><b>ONLY THEIR OWN.</b> Their own row, their own squad's names and callsigns (never an
/// address), the nets the Radio page would show them, and the announcements sent to them. Every part
/// comes from the service that owns it, so the home cannot show more than those screens would.</para>
/// </summary>
public sealed record PlayerHome(
    string SideName,
    string ShortName,
    string EventName,
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    TimeOnly? StartsAtTime,
    TimeOnly? GateOpensAtTime,
    /// <summary>The gate time as an instant, from the field's time zone, for the countdown. Null without a date.</summary>
    DateTimeOffset? GateOpensAt,
    string? Status,
    string Name,
    string? Callsign,
    string? Role,
    string UnitRole,
    string? PlatoonName,
    string? SquadName,
    string? PlatoonLeader,
    string? FactionLeader,
    IReadOnlyList<SquadMate> Squad,
    IReadOnlyList<HomeNet> Nets,
    IReadOnlyList<HomeAnnouncement> Announcements,
    bool ChangeRequestPending);

public sealed class PlayerHomeService(
    AppDbContext db, ICurrentUser me, IPlanAccess access, IActivityLog activity,
    RadioService radio, AnnouncementService announcements, RecruitingService recruiting)
{
    public async Task<PlayerHome> HomeAsync(Guid planId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.Player, ct);
        EventPlayer row = await MyRowAsync(planId, ct);
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);

        string? platoonName = null, squadName = null;
        Guid? platoonId = row.PlatoonId;
        if (row.SquadId is { } sq)
        {
            var s = await db.Squads.AsNoTracking().Where(x => x.Id == sq).Select(x => new { x.Name, x.PlatoonId, Platoon = x.Platoon.Name }).FirstAsync(ct);
            squadName = s.Name;
            platoonName = s.Platoon;
            platoonId = s.PlatoonId;
        }
        else if (row.PlatoonId is { } pl)
            platoonName = await db.Platoons.Where(p => p.Id == pl).Select(p => p.Name).FirstAsync(ct);

        List<SquadMate> mates = [];
        if (row.SquadId is { } squad)
        {
            /* WHO ASKED TO MOVE IS THE LEADERS' BUSINESS (Wolf, review of #1165). P06 draws "asked to
             * move" beside WREN on the home of VIPER, the squad leader, who also sees the request on
             * R05 (#1038). A plain player sees the flag on their own row only: that a teammate asked
             * to leave the squad is not theirs to read. */
            bool leads = row.UnitRole is UnitRole.SquadLeader or UnitRole.PlatoonLeader;
            Guid myRow = row.Id;
            var asked = await db.RosterChangeRequests
                .Where(r => r.FactionPlanId == planId && r.Status == RosterChangeStatus.Pending && (leads || r.EventPlayerId == myRow))
                .Select(r => r.EventPlayerId).ToListAsync(ct);
            mates = await db.EventPlayers.AsNoTracking()
                .Where(p => p.FactionPlanId == planId && p.SquadId == squad && p.Status == RosterStatus.OnTheSide)
                .OrderByDescending(p => p.UnitRole).ThenBy(p => p.Callsign ?? p.Name)
                .Select(p => new SquadMate(p.Name, p.Callsign, p.Role, p.Id == row.Id, asked.Contains(p.Id)))
                .ToListAsync(ct);
        }

        string? platoonLeader = platoonId is null ? null : await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.UnitRole == UnitRole.PlatoonLeader && p.Status == RosterStatus.OnTheSide
                        && (p.PlatoonId == platoonId || (p.Squad != null && p.Squad.PlatoonId == platoonId)))
            .Select(p => p.Callsign ?? p.Name).FirstOrDefaultAsync(ct);
        string? leader = await db.FactionStaff.Where(s => s.FactionPlanId == planId && s.Role == StaffRole.Owner)
            .Select(s => s.Account.DisplayName ?? "the faction leader").FirstOrDefaultAsync(ct);

        RadioView nets = await radio.ViewAsync(planId, ct);
        List<AnnouncementDto> news = await announcements.ListAsync(planId, ct);
        bool pending = await db.RosterChangeRequests.AnyAsync(r => r.EventPlayerId == row.Id && r.Status == RosterChangeStatus.Pending, ct);

        return new PlayerHome(
            plan.SideName, plan.ShortName ?? plan.SideName, plan.EventName, plan.StartsOn, plan.EndsOn, plan.StartsAtTime,
            plan.GateOpensAtTime, GateInstant(plan), plan.Status.ToString(),
            row.Name, row.Callsign, row.Role, row.UnitRole.ToString(), platoonName, squadName, platoonLeader, leader,
            mates,
            nets.Nets.Select(n => new HomeNet(n.Name, n.UnitName, n.Primary.Label, n.Alternate?.Label)).ToList(),
            news.Take(3).Select(a => new HomeAnnouncement(a.Subject, a.Body, a.SentAt)).ToList(),
            pending);
    }

    /// <summary>
    /// "I can't come: give up my place" (P05, P06). The place goes back to the side at once, and the
    /// waitlist is offered it the same way any freed place is (#1003), longest wait first.
    ///
    /// <para><b>THE PERSON ONLY.</b> Giving up a place is a person's decision about themselves, so an
    /// API token (an assistant) cannot do it. A leader removes a player from the roster instead.</para>
    /// </summary>
    public async Task GiveUpPlaceAsync(Guid planId, CancellationToken ct = default)
    {
        if (me.IsApiToken) throw new InteractiveSessionRequiredException();
        await access.RequireAsync(planId, PlanRole.Player, ct);
        EventPlayer row = await MyRowAsync(planId, ct, tracked: true);

        /* "They turned the place down" is exactly this, so the existing status is used: a lapsed row
         * holds no place, grants no access, and is not offered again. The person MAY join again, but
         * only through the join rules (cap, waitlist, approval), so giving up a place cannot be
         * undone past the cap (#1250, review M4; the rules came with #1224). */
        row.Status = RosterStatus.Lapsed;
        row.SquadId = null;
        row.PlatoonId = null;
        db.RosterChangeRequests.RemoveRange(await db.RosterChangeRequests
            .Where(r => r.EventPlayerId == row.Id && r.Status == RosterChangeStatus.Pending).ToListAsync(ct));
        activity.Record(planId, "roster.gaveUpPlace", row.Callsign ?? row.Name);
        await db.SaveChangesAsync(ct);

        // The freed place goes to the waitlist, through the same rule as every other freed place.
        await recruiting.SettleOffersAsync(planId, ct);
    }

    private async Task<EventPlayer> MyRowAsync(Guid planId, CancellationToken ct, bool tracked = false)
    {
        Guid accountId = me.AccountId;
        IQueryable<EventPlayer> rows = tracked ? db.EventPlayers : db.EventPlayers.AsNoTracking();
        return await rows.FirstOrDefaultAsync(p => p.FactionPlanId == planId && p.AccountId == accountId && p.Status == RosterStatus.OnTheSide, ct)
            ?? throw Problems.NotOnRoster();
    }

    private static DateTimeOffset? GateInstant(FactionPlan p)
    {
        if (p.StartsOn is not { } day) return null;
        TimeOnly time = p.GateOpensAtTime ?? p.StartsAtTime ?? new TimeOnly(0, 0);
        var local = day.ToDateTime(time);
        TimeZoneInfo zone = p.TimeZone is { } tz && TimeZoneInfo.TryFindSystemTimeZoneById(tz, out var z) ? z : TimeZoneInfo.Utc;
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }
}
