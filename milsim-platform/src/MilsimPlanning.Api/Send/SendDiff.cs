using System.Globalization;
using System.Text.Json;

namespace MilsimPlanning.Api.Send;

/// <summary>
/// One line of G06's list. <c>Key</c> is stable (the same change has the same key on every read), so the
/// update send (#1065, #1066) can be told which ones a leader ticked. <c>Sendable</c> is false for a change
/// Tracking cannot take yet: it shows greyed, with <c>Detail</c> saying why, and is not counted.
/// <c>Tag</c> is "NEW TRACKING WORK" for a change that needs Tracking's event briefing (T1).
/// </summary>
public sealed record SendChange(string Key, string Kind, string Title, string Detail, bool Sendable = true, string? Tag = null);

/// <summary>
/// What changed between two <see cref="SentState"/>s, as plain functions with no database (#1064, G06).
/// Every rule has a test of its own. Order follows the board: people, map, briefing, points, units, start.
/// </summary>
public static class SendDiff
{
    private const string MapAgain = "Map changed: players are told to download the event map again.";

    // Tracking has no route to edit or remove a point, and none to edit a zone (airsoft-app GameplanEndpoints.cs, ZoneEndpoints.cs).
    // Sending a changed point would add a second one beside the old. So only a NEW point or zone is sendable; the rest shows greyed.
    private const string NoEdit = "Tracking cannot edit or remove this yet. Stays in Planning.";

    /// <summary>
    /// What Tracking's /meta allows (#1066). A unit rename needs <c>units.rename</c> (T5), the Event briefing needs
    /// <c>events.briefing</c> (T1). Without the feature the row stays on the list, greyed, with the reason, and is not counted.
    /// Not being able to ask /meta counts as "no": a leader is never promised a send that could not be made.
    /// </summary>
    public static List<SendChange> Gate(IEnumerable<SendChange> changes, bool canRename, bool canBriefing, string side, bool canRole = false) => [.. changes.Select(c => c.Kind switch
    {
        "unitRename" when canRename => c with { Sendable = true, Detail = $"The new name goes to {side}'s game." },
        "role" when canRole => c with { Detail = "Tracking's role route changes only the role. Their unit and callsign in Tracking are not touched." },
        "briefing" when !canBriefing => c with { Sendable = false, Detail = "Tracking cannot take the Event briefing yet. Stays in Planning." },
        _ => c,
    })];

    public static List<SendChange> Compute(SentState then, SentState now, string side)
    {
        var all = new List<SendChange>();
        all.AddRange(CoLeaders(then, now, side));
        all.AddRange(Moves(then, now, side));
        all.AddRange(Ao(then, now, side));
        all.AddRange(Briefing(then, now));
        all.AddRange(Points(then, now));
        all.AddRange(Units(then, now));
        all.AddRange(Start(then, now, side));
        all.AddRange(Removals(then, now, side));
        return all;
    }

    /// <summary>How many a leader can send now: the greyed ones are shown and not counted.</summary>
    public static int Count(IEnumerable<SendChange> changes) => changes.Count(c => c.Sendable);

    // ── People ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>The last part of a unit label: "1st Platoon/1-1 Viper" is "1-1 Viper", as the board writes it.</summary>
    private static string Short(string? label) => string.IsNullOrWhiteSpace(label) ? "no unit" : label[(label.LastIndexOf('/') + 1)..];

    private static string RoleWord(string role) => role switch { "SquadLeader" => "Squad leader", "PlatoonLeader" => "Platoon leader", _ => "Player" };

    private static IEnumerable<SendChange> Moves(SentState then, SentState now, string side)
    {
        Dictionary<string, SentPlayer> before = then.Players.ToDictionary(p => p.Email);
        foreach (SentPlayer p in now.Players)
        {
            if (!before.TryGetValue(p.Email, out SentPlayer? was))
            {
                // Taken off the co-leaders: the "co-leader removed" row lowers them to this player's role, so "added" would repeat it.
                if (then.CoLeaders?.Any(c => c.Email == p.Email) == true) continue;
                yield return new SendChange($"add:{p.Email}", "add", $"{p.Callsign} added to {side}", $"{Short(p.Unit)} · {RoleWord(p.Role)}. Added to {side}'s game.");
                continue;
            }
            if (was.UnitId != p.UnitId)
                yield return new SendChange($"move:{p.Email}", "move", $"{p.Callsign}: {Short(was.Unit)} → {Short(p.Unit)} ({side})",
                    $"The move is made in {side}'s game. Players who move get a message.");
            if (!string.Equals(was.Role, p.Role, StringComparison.Ordinal))
                yield return new SendChange($"role:{p.Email}", "role", $"{p.Callsign}: {RoleWord(was.Role)} → {RoleWord(p.Role)}",
                    $"We read {side}'s roster in Tracking first and resend with their current unit and callsign, so only the role changes.");
            if (!string.Equals(was.Callsign, p.Callsign, StringComparison.Ordinal))
                yield return new SendChange($"callsign:{p.Email}", "callsign", $"{was.Callsign} is now called {p.Callsign}", $"The new callsign goes to {side}'s game.");
        }
    }

    /// <summary>
    /// Co-leader changes (#1292, review M7). Tracking holds a co-leader as a Faction leader, who can move players and end the
    /// game, so an addition or a removal must reach it. Only a confirmed email counts, the same list the first send writes.
    /// A baseline from before this had no list (null): it shows nothing, and the next send fills it in.
    /// </summary>
    private static IEnumerable<SendChange> CoLeaders(SentState then, SentState now, string side)
    {
        if (then.CoLeaders is null || now.CoLeaders is null) yield break;
        HashSet<string> was = then.CoLeaders.Select(c => c.Email).ToHashSet(), here = now.CoLeaders.Select(c => c.Email).ToHashSet();
        foreach (SentCoLeader c in now.CoLeaders.Where(c => !was.Contains(c.Email)))
            yield return new SendChange($"coleaderAdd:{c.Email}", "coleaderAdd", $"{c.Name} added as co-leader",
                $"They become a Faction leader in {side}'s game. They can then move players and end the game.");
        foreach (SentCoLeader c in then.CoLeaders.Where(c => !here.Contains(c.Email)))
            yield return new SendChange($"coleaderRemove:{c.Email}", "coleaderRemove", $"{c.Name} removed as co-leader",
                now.Players.Any(p => p.Email == c.Email)
                    ? $"They stay in {side}'s game at their player role. They lose the Faction leader role."
                    : $"They are removed from {side}'s game (revoked), as they are not on the roster.");
    }

    private static IEnumerable<SendChange> Removals(SentState then, SentState now, string side)
    {
        HashSet<string> here = now.Players.Select(p => p.Email).ToHashSet();
        foreach (SentPlayer was in then.Players.Where(p => !here.Contains(p.Email)))
        {
            // A person who became a co-leader (or the sender) leaves the player rows and is still in the game.
            if (now.Leaders.Contains(was.Email)) continue;
            yield return new SendChange($"remove:{was.Email}", "remove", $"{was.Callsign} removed",
                $"Removed from {side}'s game (revoked). They can be added back by a leader.");
        }
    }

    // ── Start ───────────────────────────────────────────────────────────────────────────────────

    private static IEnumerable<SendChange> Start(SentState then, SentState now, string side)
    {
        DateTimeOffset? a = TrackingSendPlan.StartUtc(then.StartsOn, then.StartsAt, then.Zone);
        DateTimeOffset? b = TrackingSendPlan.StartUtc(now.StartsOn, now.StartsAt, now.Zone);
        if (a is null || b is null || a == b) yield break;
        string day(DateOnly d) => d.ToString("ddd MMM d", CultureInfo.InvariantCulture);
        string at = now.StartsAt is { } t ? t.ToString("HH:mm", CultureInfo.InvariantCulture) : "";
        yield return new SendChange("start", "start", $"Start moved: {day(then.StartsOn!.Value)} → {day(now.StartsOn!.Value)}, {at}",
            $"{side}'s game is rescheduled; its walk-up code moves with it. We offer an announcement draft.");
    }

    // ── The AO ──────────────────────────────────────────────────────────────────────────────────

    private static IEnumerable<SendChange> Ao(SentState then, SentState now, string side)
    {
        if (then.Ao is not null && now.Ao is not null && SameShape(then.Ao, now.Ao) is false)
        {
            yield return new SendChange("ao", "ao", Edge(then.Ao, now.Ao), $"You redrew it from the event's map. {side}'s game gets the new boundary.");
        }
        if (then.Grid != now.Grid) yield return new SendChange("grid", "grid", "Grid changed", MapAgain);
        if (then.Basemap != now.Basemap) yield return new SendChange("basemap", "basemap", "Base layer changed", MapAgain);
    }

    private static bool? SameShape(string a, string b)
    {
        try { return TrackingSendPlan.SamePolygon(JsonDocument.Parse(a).RootElement, JsonDocument.Parse(b).RootElement); }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// "AO edge moved 80 m north" when ONE edge of the box around the AO moved and the others stayed (within 5 m),
    /// and "AO redrawn" for any other change. The box, not the corners: a leader who drags one side wants to hear that.
    /// </summary>
    private static string Edge(string before, string after)
    {
        (double s0, double w0, double n0, double e0)? x = Box(before), y = Box(after);
        if (x is null || y is null) return "AO redrawn";
        double lat = (x.Value.s0 + x.Value.n0) / 2, mPerLon = 111_320 * Math.Cos(lat * Math.PI / 180), mPerLat = 110_540;
        (string Word, double Meters)[] edges =
        [
            (y.Value.n0 >= x.Value.n0 ? "north" : "south", Math.Abs(y.Value.n0 - x.Value.n0) * mPerLat),
            (y.Value.s0 >= x.Value.s0 ? "north" : "south", Math.Abs(y.Value.s0 - x.Value.s0) * mPerLat),
            (y.Value.e0 >= x.Value.e0 ? "east" : "west", Math.Abs(y.Value.e0 - x.Value.e0) * mPerLon),
            (y.Value.w0 >= x.Value.w0 ? "east" : "west", Math.Abs(y.Value.w0 - x.Value.w0) * mPerLon),
        ];
        var moved = edges.Where(e => e.Meters >= 5).ToList();
        return moved.Count == 1 ? $"AO edge moved {Math.Round(moved[0].Meters):0} m {moved[0].Word}" : "AO redrawn";
    }

    private static (double S, double W, double N, double E)? Box(string geometry)
    {
        IReadOnlyList<double> n = TrackingSendPlan.Numbers(JsonDocument.Parse(geometry).RootElement);
        if (n.Count < 2) return null;
        var lons = Enumerable.Range(0, n.Count / 2).Select(i => n[i * 2]).ToList();   // GeoJSON order: lon, lat
        var lats = Enumerable.Range(0, n.Count / 2).Select(i => n[i * 2 + 1]).ToList();
        return (lats.Min(), lons.Min(), lats.Max(), lons.Max());
    }

    // ── Briefing ────────────────────────────────────────────────────────────────────────────────

    private static IEnumerable<SendChange> Briefing(SentState then, SentState now)
    {
        const string tag = "NEW TRACKING WORK";
        const string detail = "Replaces the Event briefing version; it is not an order.";
        Dictionary<Guid, SentSection> before = then.Sections.ToDictionary(s => s.Id);
        foreach (SentSection s in now.Sections)
        {
            if (!before.TryGetValue(s.Id, out SentSection? was)) yield return new SendChange($"briefing:{s.Id}", "briefing", $"Event briefing › {s.Title} added", detail, true, tag);
            else if (was != s) yield return new SendChange($"briefing:{s.Id}", "briefing", $"Event briefing › {s.Title} edited", detail, true, tag);
        }
        HashSet<Guid> here = now.Sections.Select(s => s.Id).ToHashSet();
        foreach (SentSection was in then.Sections.Where(s => !here.Contains(s.Id)))
            yield return new SendChange($"briefing:{was.Id}", "briefing", $"Event briefing › {was.Title} removed", detail, true, tag);
    }

    // ── Points and zones ────────────────────────────────────────────────────────────────────────

    private static IEnumerable<SendChange> Points(SentState then, SentState now)
    {
        Dictionary<Guid, SentPoint> before = then.Points.ToDictionary(p => p.Id);
        foreach (SentPoint p in now.Points)
        {
            if (!before.TryGetValue(p.Id, out SentPoint? was)) yield return new SendChange($"point:{p.Id}", "point", $"New point: {p.Name} ({p.Audience})", MapAgain);
            else if (was with { Audience = p.Audience } != p) yield return new SendChange($"point:{p.Id}", "point", $"Point changed: {p.Name} ({p.Audience})", NoEdit, false);
        }
        HashSet<Guid> here = now.Points.Select(p => p.Id).ToHashSet();
        foreach (SentPoint was in then.Points.Where(p => !here.Contains(p.Id)))
            yield return new SendChange($"point:{was.Id}", "point", $"Point removed: {was.Name}", NoEdit, false);

        Dictionary<Guid, SentZone> zb = then.Zones.ToDictionary(z => z.Id);
        foreach (SentZone z in now.Zones)
        {
            if (!zb.TryGetValue(z.Id, out SentZone? was)) yield return new SendChange($"zone:{z.Id}", "zone", $"New zone: {z.Label} ({z.Audience})", MapAgain);
            else if (was.Label != z.Label || was.Type != z.Type || was.Audience != z.Audience || SameShape(was.Polygon, z.Polygon) is not true)
                yield return new SendChange($"zone:{z.Id}", "zone", $"Zone changed: {z.Label} ({z.Audience})", NoEdit, false);
        }
        HashSet<Guid> zh = now.Zones.Select(z => z.Id).ToHashSet();
        foreach (SentZone was in then.Zones.Where(z => !zh.Contains(z.Id)))
            yield return new SendChange($"zone:{was.Id}", "zone", $"Zone removed: {was.Label}", NoEdit, false);
    }

    // ── Units ───────────────────────────────────────────────────────────────────────────────────

    private static IEnumerable<SendChange> Units(SentState then, SentState now)
    {
        Dictionary<Guid, SentUnit> before = then.Units.ToDictionary(u => u.Id);
        foreach (SentUnit u in now.Units)
        {
            if (!before.TryGetValue(u.Id, out SentUnit? was)) yield return new SendChange($"unit:{u.Id}", "unitAdd", $"New unit: {u.Name}", "The unit is made in the game when its first player is sent.", false);
            else if (was.Name != u.Name)
                // Tracking has no rename yet (T5, #1066). It shows greyed and is not counted, so a leader sees it and is not promised it.
                yield return new SendChange($"unit:{u.Id}", "unitRename", $"Unit renamed: {was.Name} → {u.Name}", "Tracking cannot rename a unit yet. Stays in Planning.", false);
        }
        HashSet<Guid> here = now.Units.Select(u => u.Id).ToHashSet();
        foreach (SentUnit was in then.Units.Where(u => !here.Contains(u.Id)))
            yield return new SendChange($"unit:{was.Id}", "unitRemove", $"Unit removed: {was.Name}", "Tracking cannot remove a unit. Stays in Planning.", false);
    }
}
