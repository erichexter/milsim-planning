using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Send;

/// <summary>One squad's coverage: does somebody in it run Tracking? <c>Leader</c> is who to ask when nobody does.</summary>
public sealed record SquadCoverageRow(
    Guid SquadId, string Squad, string Platoon, bool Covered, int Trackers, string? Leader,
    Guid? LeaderPlayerId = null, IReadOnlyList<SquadMemberView>? Members = null);

/// <summary>A person in a squad, for the "mark a tracker" control. <c>IsTracker</c> is the leader's mark, not who is in Tracking.</summary>
public sealed record SquadMemberView(Guid PlayerId, string Name, bool IsTracker, bool IsLeader);

/// <summary>
/// Squads with a tracker, for G03 and the send check (#1207). Absent when every player runs Tracking:
/// those sides keep the per-player counts. <c>Basis</c> is <c>tracking</c> when the squads were matched to
/// Tracking's own roster, or <c>roster</c> when Tracking could not be read and Planning's roster stands in.
/// </summary>
public sealed record TrackingCoverageView(string Setting, string Basis, int Covered, int Total, IReadOnlyList<SquadCoverageRow> Squads);

/// <summary>
/// Who is expected to run BLUFOR Tracking on a side (#1207). ONE function decides it, and the email, G03
/// and the send check all read it, so the three never disagree about who the app is for.
///
/// <para><b>WHY A SETTING AND NOT A RULE.</b> At TCA and AMS one player in a squad runs Tracking and the
/// leaders watch squads, not soldiers. Other promoters differ, and two factions of one promoter differ. So
/// the leaders choose, per side. A person who is not expected to run it is still in Tracking's roster:
/// this only changes what Planning tells them and what it counts.</para>
/// </summary>
public static class TrackingRunnersPolicy
{
    public const string Every = "everyPlayer", PerSquad = "onePerSquad", Leaders = "leadersOnly";

    public static string Word(TrackingRunners r) => r switch { TrackingRunners.EveryPlayer => Every, TrackingRunners.LeadersOnly => Leaders, _ => PerSquad };

    public static bool TryParse(string? word, out TrackingRunners value)
    {
        value = word switch { Every => TrackingRunners.EveryPlayer, PerSquad => TrackingRunners.OnePerSquad, Leaders => TrackingRunners.LeadersOnly, _ => (TrackingRunners)(-1) };
        return Enum.IsDefined(value);
    }

    /// <summary>
    /// Is this person expected to run Tracking? Squad and platoon leaders: yes, unless the side said every
    /// player (then everybody). Marked trackers count only in "at least one per squad".
    /// </summary>
    public static bool Runs(TrackingRunners setting, UnitRole role, bool isTracker) => setting switch
    {
        TrackingRunners.EveryPlayer => true,
        TrackingRunners.LeadersOnly => role >= UnitRole.SquadLeader,
        _ => role >= UnitRole.SquadLeader || isTracker,
    };

    public sealed record Member(Guid Id, string Name, string? Callsign, string? Email, Guid? SquadId, UnitRole Role, bool IsTracker);

    /// <summary>
    /// Coverage for each squad that has people in it. A squad is covered when one of its expected runners is in the game. In the game
    /// means: their email is in <paramref name="liveEmails"/> (Tracking's roster), or, when that is null
    /// because Tracking could not be read, they have an email on Planning's roster. A person with no email
    /// cannot be matched by Tracking, so they never cover a squad.
    /// </summary>
    public static TrackingCoverageView Coverage(
        TrackingRunners setting, IEnumerable<(Guid Id, string Name, string Platoon)> squads, IReadOnlyList<Member> players, ISet<string>? liveEmails)
    {
        var rows = new List<SquadCoverageRow>();
        foreach ((Guid id, string name, string platoon) in squads)
        {
            List<Member> inSquad = players.Where(p => p.SquadId == id).ToList();
            if (inSquad.Count == 0) continue;   // a squad nobody is in needs no tracker
            int trackers = inSquad.Count(p => Runs(setting, p.Role, p.IsTracker) && p.Email is { } e && (liveEmails is null || liveEmails.Contains(e.ToLowerInvariant())));
            Member? lead = inSquad.FirstOrDefault(p => p.Role == UnitRole.SquadLeader);
            // A person with no email cannot get Tracking, so only people with an email are offered as trackers.
            var members = inSquad.Where(p => p.Email is { Length: > 0 }).OrderBy(p => p.Name)
                .Select(p => new SquadMemberView(p.Id, p.Callsign is { Length: > 0 } cs ? cs : p.Name, p.IsTracker, p.Role >= UnitRole.SquadLeader)).ToList();
            rows.Add(new SquadCoverageRow(id, name, platoon, trackers > 0, trackers, lead is null ? null : lead.Callsign is { Length: > 0 } c ? c : lead.Name, lead?.Id, members));
        }
        return new TrackingCoverageView(Word(setting), liveEmails is null ? "roster" : "tracking", rows.Count(r => r.Covered), rows.Count, rows);
    }

    /// <summary>
    /// Squads with a tracker for one plan (#1207), read the same way by G03 and G05. The sender is not a roster member here
    /// but may be on the roster as a player, and counts like any other person: Tracking lists them in its roster.
    /// </summary>
    public static async Task<TrackingCoverageView> CoverageForPlanAsync(AppDbContext db, FactionPlan plan, IEnumerable<EventPlayer> players, ISet<string>? liveEmails, CancellationToken ct)
    {
        var squads = await db.Squads.AsNoTracking().Where(s => s.Platoon.FactionPlanId == plan.Id)
            .OrderBy(s => s.Platoon.Order).ThenBy(s => s.Order).Select(s => new { s.Id, s.Name, Platoon = s.Platoon.Name }).ToListAsync(ct);
        return Coverage(plan.TrackingRunners, squads.Select(s => (s.Id, s.Name, s.Platoon)),
            [.. players.Select(p => new Member(p.Id, p.Name, p.Callsign, p.Email, p.SquadId, p.UnitRole, p.IsTracker))], liveEmails);
    }
}
