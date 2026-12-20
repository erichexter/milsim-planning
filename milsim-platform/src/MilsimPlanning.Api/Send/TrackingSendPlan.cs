using System.Text.Json;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Send;

/// <summary>
/// How Planning's data becomes what Tracking is sent (#1051), as plain functions with no database and no
/// network, so each rule has a test of its own.
/// </summary>
public static class TrackingSendPlan
{
    public const string FirstOrderLead = "Download the event map before you drive out.";

    /// <summary>
    /// The first order (#1060, T7): the lead line, then the help page that shows how to download the map.
    /// An order is plain text in Tracking, so the link is the full URL, after a space: one line, as every
    /// other order is, so a phone that shows one line per order still shows the address. With no help URL
    /// (no public base configured) the order is the lead line alone, as before. At most 1000 characters.
    /// </summary>
    public static string FirstOrderText(string helpUrl) =>
        string.IsNullOrEmpty(helpUrl) ? FirstOrderLead : $"{FirstOrderLead} Help page: {helpUrl}";

    /// <summary>"OP: KESTREL RIDGE · Raven": the game's name in Tracking, the same words as G01's preview. At most 120 characters.</summary>
    public static string GameName(string eventName, string shortName)
    {
        string name = $"{eventName.Trim()} · {shortName.Trim()}";
        if (name.Length <= TrackingCaps.EventNameMax) return name;
        string tail = $" · {shortName.Trim()}";
        int room = Math.Max(1, TrackingCaps.EventNameMax - tail.Length - 1);
        return eventName.Trim()[..Math.Min(eventName.Trim().Length, room)].TrimEnd() + "…" + tail;
    }

    /// <summary>
    /// The start as Tracking wants it, one instant. The date and the time are the field's own, in the
    /// plan's time zone, so a Saturday 09:00 in Chicago is 15:00 UTC in December and 14:00 in July.
    /// Null when something is missing or the zone is not one this server knows.
    /// </summary>
    public static DateTimeOffset? StartUtc(DateOnly? startsOn, TimeOnly? at, string? ianaZone)
    {
        if (startsOn is null || at is null || string.IsNullOrWhiteSpace(ianaZone)) return null;
        try
        {
            TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(ianaZone);
            DateTime local = startsOn.Value.ToDateTime(at.Value, DateTimeKind.Unspecified);
            // A time that does not exist (the hour skipped when clocks go forward) moves to the next that does.
            if (zone.IsInvalidTime(local)) local = local.AddHours(1);
            return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return null; }
    }

    /// <summary>
    /// The end as Tracking wants it (T2), by the same rule as <see cref="StartUtc"/>. Null when the end is not
    /// set, the zone is unknown, or it is not after <paramref name="start"/>: Tracking answers 400
    /// <c>endsBeforeStart</c> for that, and a wrong end time must never stop a send that works without one.
    /// </summary>
    public static DateTimeOffset? EndUtc(DateOnly? endsOn, TimeOnly? at, string? ianaZone, DateTimeOffset? start)
    {
        DateTimeOffset? end = StartUtc(endsOn, at, ianaZone);
        return end is { } e && start is { } s && e > s ? e : null;
    }

    /// <summary>A person's Planning role as the role Tracking gives them. Above Soldier only for a confirmed email (Q18).</summary>
    public static string Role(UnitRole role, bool confirmed) =>
        !confirmed ? "Soldier" : role switch { UnitRole.PlatoonLeader => "PlatoonLeader", UnitRole.SquadLeader => "SquadLeader", _ => "Soldier" };

    /// <summary>The unit label of a person's row: "platoon/squad", the platoon alone, or none.</summary>
    public static string? UnitLabel(Platoon? platoon, Squad? squad) =>
        squad is not null ? TrackingUnitLabels.Label(squad.Platoon.Name, squad.Name)
        : platoon is not null ? TrackingUnitLabels.Label(platoon.Name, null)
        : null;

    /// <summary>
    /// A callsign for a co-leader who has none on the roster: their name, folded to what Tracking stores,
    /// then made unique among every callsign already taken. Never an email address.
    /// </summary>
    public static string CoLeaderCallsign(string? rosterCallsign, string? displayName, string email, ISet<string> taken)
    {
        string? chosen = !string.IsNullOrWhiteSpace(rosterCallsign) && TrackingCaps.Callsign("c", rosterCallsign) is null ? rosterCallsign.Trim() : null;
        chosen ??= MilsimPlanning.Import.Rules.CallsignRules.Suggest(displayName?.Split(' ')[0])
                   ?? MilsimPlanning.Import.Rules.CallsignRules.Suggest(email.Split('@')[0]) ?? "LEADER";
        string key(string s) => MilsimPlanning.Import.Rules.CallsignRules.NormalizeForComparison(s);
        string result = chosen;
        for (int n = 2; taken.Contains(key(result)); n++)
        {
            string suffix = $"-{n}";
            result = chosen[..Math.Min(chosen.Length, TrackingCaps.CallsignMax - suffix.Length)] + suffix;
        }
        taken.Add(key(result));
        return result;
    }

    /// <summary>Every number in a GeoJSON geometry, in order, to compare two polygons however each was written.</summary>
    public static IReadOnlyList<double> Numbers(JsonElement geometry)
    {
        var all = new List<double>();
        void Walk(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Number) all.Add(e.GetDouble());
            else if (e.ValueKind == JsonValueKind.Array) foreach (JsonElement c in e.EnumerateArray()) Walk(c);
            else if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("geometry", out JsonElement g)) Walk(g);
            else if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("coordinates", out JsonElement c)) Walk(c);
        }
        Walk(geometry);
        return all;
    }

    public static bool SamePolygon(JsonElement a, JsonElement b)
    {
        IReadOnlyList<double> x = Numbers(a), y = Numbers(b);
        return x.Count == y.Count && x.Count > 0 && x.Zip(y).All(p => Math.Abs(p.First - p.Second) < 1e-9);
    }

    // ── Merging the roster into a game that already has people (Q23) ─────────────────────────────

    private static readonly string[] RoleRank = ["Soldier", "SquadLeader", "PlatoonLeader", "FactionLeader", "Marshal"];

    private static int Rank(string role) => Math.Max(0, Array.FindIndex(RoleRank, x => string.Equals(x, role, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// What sending the side's rows into a game that already has a roster will do, by email (Tracking's key).
    /// <see cref="ToSend"/> is exactly what the send job posts, so the preview's counts are the job's counts:
    /// A member revoked in Tracking is never sent: the import would bring them back (#1065).
    /// Tracking answers Added for <see cref="Added"/> and Updated for <see cref="Updated"/>.
    ///
    /// <para><b>NEVER LOWER A ROLE.</b> Tracking's import lowers a role without complaint. The owner's row is
    /// never sent, found by Tracking's own wire id because the owner's Tracking email need not be the one on
    /// the Planning roster. A person Tracking already has at a higher role than Planning gives keeps it.</para>
    /// </summary>
    public sealed record RosterMerge(IReadOnlyList<TrackingRosterRow> ToSend, IReadOnlyList<TrackingRosterRow> All,
        int Added, int Updated, int Unchanged, int OwnerSkipped, int KeptHigherRole, int OnlyInTracking, int RevokedSkipped = 0);

    /// <summary>True for Faction leader and above: the role a co-leader must have in Tracking.</summary>
    public static bool AtLeastFactionLeader(string role) => Rank(role) >= Rank("FactionLeader");

    public static RosterMerge MergeRoster(IReadOnlyList<TrackingRosterRow> rows, IReadOnlyList<TrackingMember> members, uint? ownerWireId,
        bool keepNameAndUnitOnHigherRole = false)
    {
        Dictionary<string, TrackingMember> byEmail = members.Where(m => !string.IsNullOrEmpty(m.Email))
            .GroupBy(m => m.Email!.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
        var toSend = new List<TrackingRosterRow>();
        var all = new List<TrackingRosterRow>();
        int added = 0, updated = 0, same = 0, owner = 0, kept = 0, revoked = 0;
        var seen = new HashSet<string>();
        foreach (TrackingRosterRow row in rows)
        {
            string key = row.Email.Trim().ToLowerInvariant();
            seen.Add(key);
            if (!byEmail.TryGetValue(key, out TrackingMember? m)) { toSend.Add(row); all.Add(row); added++; continue; }
            if (ownerWireId is { } o && m.WireId == o) { owner++; continue; }
            if (m.Revoked) { revoked++; continue; }   // never un-revoke: the import would put them back
            // A co-leader is not a roster row: a higher role in Tracking comes with its own callsign and unit, which stay too (#1269).
            bool higher = keepNameAndUnitOnHigherRole ? Rank(m.Role) >= Rank(row.Role) : Rank(m.Role) > Rank(row.Role);
            TrackingRosterRow final = higher
                ? (keepNameAndUnitOnHigherRole ? row with { Role = m.Role, Callsign = m.Callsign, Unit = m.Unit } : row with { Role = m.Role })
                : row;
            if (!string.Equals(final.Role, row.Role, StringComparison.OrdinalIgnoreCase)) kept++;
            all.Add(final);
            bool same1 = string.Equals(m.Callsign, final.Callsign, StringComparison.OrdinalIgnoreCase)
                && string.Equals(m.Unit ?? "", final.Unit ?? "", StringComparison.OrdinalIgnoreCase)
                && string.Equals(m.Role, final.Role, StringComparison.OrdinalIgnoreCase);
            if (same1) same++; else { toSend.Add(final); updated++; }
        }
        int onlyThere = byEmail.Count(kv => !seen.Contains(kv.Key) && !(ownerWireId is { } w && kv.Value.WireId == w));
        return new RosterMerge(toSend, all, added, updated, same, owner, kept, onlyThere, revoked);
    }
}
