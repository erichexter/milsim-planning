using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Send;

/// <summary>
/// The roster rows a send puts in Tracking, in ONE place so the send job and G01's merge preview cannot
/// disagree about who is sent. A person with no email is a place nobody claimed and is not sent. The
/// sender and the co-leaders are left out: the sender is the owner already, and a co-leader's row went in
/// with the game at its own role, which a player row would lower. A role above Soldier goes only for a
/// confirmed email (Q18).
/// </summary>
public static class SendRosterRows
{
    /// <summary><c>Problems</c> name a person whose callsign Tracking would refuse; their row is not in <c>Rows</c>.</summary>
    public static async Task<(List<TrackingRosterRow> Rows, List<string> Problems)> BuildAsync(
        AppDbContext db, Guid planId, string senderEmail, CancellationToken ct)
    {
        var players = await db.EventPlayers.AsNoTracking().Include(p => p.Platoon).Include(p => p.Squad).ThenInclude(s => s!.Platoon)
            .Where(p => p.FactionPlanId == planId && p.Status == RosterStatus.OnTheSide && p.Email != null)
            .OrderBy(p => p.Email).ToListAsync(ct);
        List<Guid> ids = players.Where(p => p.AccountId != null).Select(p => p.AccountId!.Value).ToList();
        Dictionary<Guid, Account> accounts = await db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        HashSet<string> leaders = (await db.FactionStaff.AsNoTracking().Where(s => s.FactionPlanId == planId)
                .Join(db.Accounts, s => s.AccountId, a => a.Id, (s, a) => a.Email).ToListAsync(ct))
            .Select(e => e.ToLowerInvariant()).ToHashSet();
        leaders.Add(senderEmail.ToLowerInvariant());

        var rows = new List<TrackingRosterRow>();
        var problems = new List<string>();
        foreach (EventPlayer p in players)
        {
            if (leaders.Contains(p.Email!.ToLowerInvariant())) continue;
            bool confirmed = p.AccountId is { } id && accounts.TryGetValue(id, out Account? a) && a.IsEmailConfirmed;
            if (TrackingCaps.Callsign("callsign", p.Callsign) is { } bad) { problems.Add($"{p.Name}: {bad.Message}"); continue; }
            rows.Add(new TrackingRosterRow(p.Email!, p.Callsign!.Trim(), TrackingSendPlan.UnitLabel(p.Platoon, p.Squad), TrackingSendPlan.Role(p.UnitRole, confirmed)));
        }
        return (rows, problems);
    }
}
