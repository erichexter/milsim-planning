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

    /// <summary>
    /// The leaders a send puts in Tracking as Faction leaders, in ONE place: the first send writes them, and G06's
    /// "co-leader added / removed" rows compare the same list (#1292, review M7). Only a CONFIRMED email counts (Q18).
    /// The sender owns the game in Tracking already, so is never listed. <c>Name</c> is for the list; <c>Callsign</c> is what Tracking gets.
    ///
    /// <para><b>EVERY LEADER BUT THE SENDER, THE PLAN OWNER TOO (#1383).</b> A co-leader can make the first send. This list
    /// was read as <c>Role == CoLeader</c>, so after a co-leader's send the plan owner was in no list: not in the game, not
    /// offered on G06, and locked out of Tracking and of updates. The owner leads the side, so the owner is a Faction
    /// leader in the game the same as a co-leader.</para>
    /// </summary>
    public static async Task<List<SentCoLeader>> CoLeadersAsync(AppDbContext db, Guid planId, Guid? senderAccountId, string? senderEmail, CancellationToken ct)
    {
        List<Guid> staff = await db.FactionStaff.AsNoTracking()
            .Where(s => s.FactionPlanId == planId && (s.Role == StaffRole.CoLeader || s.Role == StaffRole.Owner) && s.AccountId != senderAccountId)
            .Select(s => s.AccountId).ToListAsync(ct);
        if (staff.Count == 0) return [];
        List<Account> accounts = await db.Accounts.AsNoTracking().Where(a => staff.Contains(a.Id)).ToListAsync(ct);
        var rows = await db.EventPlayers.AsNoTracking().Where(p => p.FactionPlanId == planId && p.Callsign != null)
            .Select(p => new { p.AccountId, p.Callsign }).ToListAsync(ct);
        var taken = rows.Select(p => MilsimPlanning.Import.Rules.CallsignRules.NormalizeForComparison(p.Callsign!)).ToHashSet();
        var result = new List<SentCoLeader>();
        foreach (Account a in accounts.Where(a => a.IsEmailConfirmed && !string.Equals(a.Email, senderEmail, StringComparison.OrdinalIgnoreCase)).OrderBy(a => a.Email))
        {
            string? own = rows.FirstOrDefault(p => p.AccountId == a.Id)?.Callsign;
            // A callsign already on the roster is theirs and is not "taken" against themselves.
            if (own is not null) taken.Remove(MilsimPlanning.Import.Rules.CallsignRules.NormalizeForComparison(own));
            result.Add(new SentCoLeader(a.Email.ToLowerInvariant(), TrackingSendPlan.CoLeaderCallsign(own, a.DisplayName, a.Email, taken),
                string.IsNullOrWhiteSpace(a.DisplayName) ? a.Email : a.DisplayName));
        }
        return result;
    }

    /// <summary>A co-leader goes in as Faction leader, with no unit. The merge decides what Tracking already has.</summary>
    public static List<TrackingRosterRow> CoLeaderRows(IEnumerable<(string Email, string Callsign)> coLeaders) =>
        coLeaders.Select(c => new TrackingRosterRow(c.Email, c.Callsign, null, "FactionLeader")).ToList();
}
