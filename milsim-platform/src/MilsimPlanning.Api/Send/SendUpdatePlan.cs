namespace MilsimPlanning.Api.Send;

/// <summary>What a leader asked an update to send (#1065): the ticked change keys, and how each conflict was settled.</summary>
/// <param name="Keys">The ticked <see cref="SendChange.Key"/> values.</param>
/// <param name="Choices">A move key to "tracking" (keep the field move) or "planning" (put the player where Planning has them).</param>
/// <param name="DoneKeys">Filled in by the job when the roster part ends: the keys the game now agrees with, so the saved baseline moves only for them.</param>
public sealed record UpdateRequest(List<string> Keys, Dictionary<string, string> Choices, List<string>? DoneKeys = null);

/// <summary>
/// A move Planning wants to make for a player who was moved in Tracking since the last send (board G06's amber row).
/// <c>Key</c> is the move's change key. It stays held until a leader picks a side.
/// </summary>
public sealed record RosterConflict(string Key, string Email, string Callsign, string PlanningUnit, string TrackingUnit, string Title, string Detail);

/// <summary>What an update does to the roster, worked out before anything is written.</summary>
public sealed record UpdateActions(
    IReadOnlyList<TrackingRosterRow> Rows, IReadOnlyList<(uint Wire, string Callsign)> Revokes,
    IReadOnlyList<RosterConflict> Held, IReadOnlySet<string> Done, IReadOnlyList<string> Notes,
    IReadOnlyList<RoleChange>? RoleChanges = null, IReadOnlyList<(uint Wire, string Callsign)>? Unrevokes = null)
{
    /// <summary>People Planning put back after a removal (#1291). Each is un-revoked first, then sent as a row.</summary>
    public IReadOnlyList<(uint Wire, string Callsign)> Restores => Unrevokes ?? [];

    /// <summary>Role changes sent by Tracking's own route (T11). Empty when the route is missing: those go as rows.</summary>
    public IReadOnlyList<RoleChange> Roles => RoleChanges ?? [];
}

/// <summary>A role-only change for the T11 route: no unit and no callsign, so a field move cannot be undone by it.</summary>
public sealed record RoleChange(uint Wire, string Email, string Callsign, string Role);

/// <summary>
/// How an update changes the roster of a game that is already running (#1065, review 2 M8, README Q5), as plain
/// functions with no database and no network, so every rule has its own test.
///
/// <para><b>TRACKING'S ROSTER IS READ FIRST, AND A FIELD MOVE WINS.</b> Tracking's import overwrites a member's unit
/// and callsign with whatever the row says. So an update never sends Planning's idea of a unit unless the leader
/// asked for that move. A role change is sent with the unit and callsign Tracking has NOW, so it cannot undo a
/// move a marshal made in the field. A move for a player who was moved in Tracking since the last send is a
/// conflict. It is held, not sent, until a leader chooses "Keep Tracking" or "Use Planning".</para>
///
/// <para><b>REMOVAL IS REVOKE, AND ONLY A TICKED "ADD" UN-REVOKES.</b> Tracking's import is an upsert, so a removed player
/// cannot be taken out with it. A removal goes through the revoke route. A member who is revoked in Tracking is
/// never sent in a row, because the import would bring them back; that holds for role, move and callsign changes.
/// The one exception is an "add" a leader ticked (#1291): a leader put the person back, so the job calls Tracking's
/// unrevoke route and then sends their row. The list promised "they can be added back by a leader".</para>
///
/// <para>The owner's row is never written: an import cannot raise it, and it would lower it.</para>
/// </summary>
public static class SendUpdatePlan
{
    public static readonly string[] RosterKinds = ["add", "move", "role", "callsign", "remove", "coleaderAdd", "coleaderRemove"];

    /// <summary>True for a change to a player (#1065).</summary>
    public static bool IsRosterKey(string key) => RosterKinds.Contains(Split(key).Kind);

    /// <summary>
    /// The parts of an update (#1066), in the order they run, and which changes feed each. The map and briefing parts send
    /// their whole area (the AO, grid and base layer together; a whole new briefing version), so a part that ends settles its
    /// whole area in the baseline (the "area:" markers). The points part does NOT (#1291): it sends only the points and
    /// zones that are new by id and settles those ids, because Tracking cannot edit or remove one.
    ///
    /// <para>RENAME RUNS BEFORE ROSTER (#1288 B2). A roster row names a unit by its label. If a player is moved into a
    /// renamed squad, the roster part would make a new unit with the new name, and the rename part would then stop
    /// ("already exists next to"). Renaming first means the roster row finds the renamed unit and adds no second one.</para>
    /// </summary>
    public static readonly string[] PartOrder = ["rename", "roster", "map", "points", "briefing", "start"];

    public static string PartOf(SendChange c) => c.Kind switch
    {
        "add" or "move" or "role" or "callsign" or "remove" or "coleaderAdd" or "coleaderRemove" => "roster",
        "unitRename" => "rename",
        "ao" or "grid" or "basemap" => "map",
        "point" or "zone" => "points",
        "briefing" => "briefing",
        "start" => "start",
        _ => "",   // a kind no part sends (a unit added or removed): never ticked, because the list marks it not sendable
    };

    /// <summary>The words for a player removed in Tracking by someone other than Planning. Nothing is sent for them.</summary>
    public const string FieldRemoval = "Removed in Tracking by a marshal. Restore them in Tracking.";

    public const string AreaMap = "area:map", AreaPoints = "area:points", AreaBriefing = "area:briefing";

    public static (string Kind, string Who) Split(string key)
    {
        int i = key.IndexOf(':');
        return i < 0 ? (key, "") : (key[..i], key[(i + 1)..]);
    }

    private static readonly string[] RoleRank = ["Soldier", "SquadLeader", "PlatoonLeader", "FactionLeader", "Marshal"];
    private static int Rank(string role) => Math.Max(0, Array.FindIndex(RoleRank, x => string.Equals(x, role, StringComparison.OrdinalIgnoreCase)));
    private static bool Same(string? a, string? b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
    private static string Short(string? label) => string.IsNullOrWhiteSpace(label) ? "no unit" : label[(label.LastIndexOf('/') + 1)..];

    private static Dictionary<string, TrackingMember> ByEmail(IReadOnlyList<TrackingMember> roster) =>
        roster.Where(m => !string.IsNullOrWhiteSpace(m.Email)).GroupBy(m => m.Email!.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());

    /// <summary>
    /// Every move that Planning wants and that Tracking has already changed: the player's unit in Tracking is neither the
    /// unit the last send put them in nor the unit Planning wants now.
    /// </summary>
    public static List<RosterConflict> FindConflicts(SentState then, SentState now, IReadOnlyList<TrackingMember> roster, uint? ownerWire)
    {
        Dictionary<string, TrackingMember> members = ByEmail(roster);
        Dictionary<string, SentPlayer> before = then.Players.ToDictionary(p => p.Email);
        var found = new List<RosterConflict>();
        foreach (SentPlayer p in now.Players)
        {
            if (!before.TryGetValue(p.Email, out SentPlayer? was) || was.UnitId == p.UnitId) continue;   // not a move
            if (!members.TryGetValue(p.Email, out TrackingMember? m) || m.Revoked || (ownerWire is { } o && m.WireId == o)) continue;
            if (Same(m.Unit, p.Unit) || Same(m.Unit, was.Unit)) continue;   // already there, or never moved in the field
            found.Add(new RosterConflict($"move:{p.Email}", p.Email, p.Callsign, p.Unit ?? "", m.Unit ?? "",
                $"{p.Callsign}: you put them in {Short(p.Unit)}; in Tracking they are in {Short(m.Unit)}",
                "Field moves win until you choose."));
        }
        return found;
    }

    /// <summary>What an update of <paramref name="keys"/> writes, given Tracking's roster as it is now.</summary>
    public static UpdateActions Compute(SentState then, SentState now, IReadOnlyList<TrackingMember> roster, uint? ownerWire,
        IReadOnlyCollection<string> keys, IReadOnlyDictionary<string, string> choices, bool roleRoute = false)
    {
        Dictionary<string, TrackingMember> members = ByEmail(roster);
        Dictionary<string, SentPlayer> before = then.Players.ToDictionary(p => p.Email);
        Dictionary<string, SentPlayer> after = now.Players.ToDictionary(p => p.Email);
        var rows = new List<TrackingRosterRow>();
        var revokes = new List<(uint, string)>();
        var held = new List<RosterConflict>();
        var done = new HashSet<string>();
        var notes = new List<string>();
        var roleChanges = new List<RoleChange>();
        var unrevokes = new List<(uint, string)>();

        List<RosterConflict> conflicts = FindConflicts(then, now, roster, ownerWire);

        foreach (IGrouping<string, string> person in keys.Where(IsRosterKey).GroupBy(k => Split(k).Who.ToLowerInvariant()).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            string email = person.Key;
            HashSet<string> kinds = person.Select(k => Split(k).Kind).ToHashSet();
            string Key(string kind) => $"{kind}:{email}";
            void Finish() { foreach (string k in person) done.Add(k); }

            members.TryGetValue(email, out TrackingMember? m);
            bool isOwner = m is not null && ((ownerWire is { } o && m.WireId == o) || string.Equals(email, then.SenderEmail, StringComparison.OrdinalIgnoreCase));
            string name = (after.GetValueOrDefault(email) ?? before.GetValueOrDefault(email))?.Callsign ?? email;

            if (isOwner) { notes.Add($"{name} owns the game. Their own row is never changed."); continue; }

            /* CO-LEADERS (#1292). A co-leader is a Faction leader in Tracking, so an addition raises the member and a removal
             * lowers them to their player role, or revokes them when they are not on the roster. Both are sent with the unit
             * and callsign Tracking has now, so a field move is not undone. Tracking's higher rank (a marshal) is left alone. */
            if (kinds.Contains("coleaderRemove") || kinds.Contains("coleaderAdd"))
            {
                bool adding = kinds.Contains("coleaderAdd");
                SentCoLeader? listed = (adding ? now.CoLeaders : then.CoLeaders)?.FirstOrDefault(c => c.Email == email);
                if (listed is null) { notes.Add($"{name} is no longer a change to make."); continue; }
                string target;
                if (adding) target = "FactionLeader";
                else if (after.TryGetValue(email, out SentPlayer? stays)) target = stays.Role;
                else
                {
                    if (m is null || m.Revoked) { Finish(); continue; }
                    revokes.Add((m.WireId, listed.Name));
                    Finish();
                    continue;
                }
                if (m is null)
                {
                    if (!adding) { Finish(); continue; }
                    rows.Add(new TrackingRosterRow(email, listed.Callsign, null, target));
                    Finish();
                    continue;
                }
                if (m.Revoked) { notes.Add($"{listed.Name} was removed in Tracking. They are not added back."); continue; }
                if (Rank(m.Role) > Rank("FactionLeader")) { notes.Add($"{listed.Name} has a higher role in Tracking. It stays."); Finish(); continue; }
                if (!Same(m.Role, target))
                {
                    if (roleRoute) roleChanges.Add(new RoleChange(m.WireId, m.Email!, m.Callsign, target));
                    else rows.Add(new TrackingRosterRow(m.Email!, m.Callsign, string.IsNullOrWhiteSpace(m.Unit) ? null : m.Unit, target));
                }
                Finish();
                continue;
            }

            if (kinds.Contains("remove"))
            {
                // ONLY SOMEONE PLANNING SENT: they are in the saved baseline. A member who exists only in Tracking
                // (a walk-up, or a marshal added there) is not Planning's to remove, whatever key was asked for.
                if (!before.ContainsKey(email)) { notes.Add($"{name} was not sent by Planning, so Planning does not remove them."); continue; }
                if (m is null || m.Revoked)
                {
                    // Tracking already agrees, but Planning did not make the removal: it settles as "gone", which is NOT Planning's
                    // evidence (a marshal may have revoked them). Only a revoke this job sent is recorded as Planning's.
                    foreach (string k in person) done.Add(Split(k).Kind == "remove" ? $"gone:{email}" : k);
                    continue;
                }
                revokes.Add((m.WireId, name));
                Finish();
                continue;
            }

            if (m is null)
            {
                if (!kinds.Contains("add") || !after.TryGetValue(email, out SentPlayer? np))
                {
                    notes.Add($"{name} is not in Tracking's game, so there is nothing to change.");
                    continue;
                }
                rows.Add(new TrackingRosterRow(np.Email, np.Callsign, np.Unit, np.Role));
                Finish();
                continue;
            }

            // The rule that holds everywhere: a member revoked in Tracking is never put in a row, because the import brings them back.
            if (m.Revoked)
            {
                // A leader ticked "added" for someone who is out of the game: un-revoke them, then send their row.
                // Any other change for a removed member is still refused, because the import would bring them back unasked.
                // ONLY A REMOVAL PLANNING SENT. A field removal (cheating, safety) outranks a leader's roster tick, so a member
                // revoked in Tracking by anyone else is never un-revoked from here.
                if (kinds.Contains("add") && !then.PlanningRemoved.Contains(email, StringComparer.OrdinalIgnoreCase))
                {
                    notes.Add($"{name}: {FieldRemoval}");
                    continue;
                }
                if (kinds.Contains("add") && after.TryGetValue(email, out SentPlayer? back))
                {
                    unrevokes.Add((m.WireId, name));
                    rows.Add(new TrackingRosterRow(back.Email, back.Callsign, back.Unit, back.Role));
                    Finish();
                    continue;
                }
                notes.Add($"{name} was removed in Tracking. They are not added back.");
                continue;
            }
            if (!after.TryGetValue(email, out SentPlayer? planned)) { continue; }
            before.TryGetValue(email, out SentPlayer? sent);

            string unit = m.Unit ?? "", callsign = m.Callsign, role = m.Role;
            if (kinds.Contains("move"))
            {
                if (Same(m.Unit, planned.Unit)) done.Add(Key("move"));   // already there
                else if (conflicts.Any(c => c.Key == Key("move")))
                {
                    string choice = choices.GetValueOrDefault(Key("move"), "");
                    if (choice == "planning") { unit = planned.Unit ?? ""; done.Add(Key("move")); }
                    else if (choice == "tracking") done.Add(Key("move"));   // the leader kept the field move: nothing is written
                    else held.Add(conflicts.First(c => c.Key == Key("move")));   // unit stays as Tracking has it
                }
                else { unit = planned.Unit ?? ""; done.Add(Key("move")); }
            }
            if (kinds.Contains("role"))
            {
                // Tracking's higher rank was given in the field; Planning's change does not lower it. A rank Planning sent itself can be lowered.
                if (Rank(m.Role) > Rank(planned.Role) && !Same(m.Role, sent?.Role)) notes.Add($"{name} has a higher role in Tracking. It stays.");
                else role = planned.Role;
                done.Add(Key("role"));
            }
            if (kinds.Contains("callsign")) { callsign = planned.Callsign; done.Add(Key("callsign")); }
            if (kinds.Contains("add")) done.Add(Key("add"));   // they are in the game already

            bool onlyRole = Same(unit, m.Unit) && Same(callsign, m.Callsign);
            if (onlyRole && !Same(role, m.Role) && roleRoute)
                // Tracking has the route (T11): change the role and nothing else. No unit or callsign travels, so there is no
                // window in which a marshal's move made after the roster was read could be written back over.
                roleChanges.Add(new RoleChange(m.WireId, m.Email!, callsign, role));
            else if (!onlyRole || !Same(role, m.Role))
                rows.Add(new TrackingRosterRow(m.Email!, callsign, string.IsNullOrWhiteSpace(unit) ? null : unit, role));
        }
        return new UpdateActions(rows, revokes.Select(r => (r.Item1, r.Item2)).ToList(), held, done, notes, roleChanges, unrevokes.Select(r => (r.Item1, r.Item2)).ToList());
    }

    /// <summary>
    /// The saved baseline after an update: <paramref name="then"/> with ONLY the players the update settled brought
    /// up to date. Everything not sent (the map, the briefing, an unticked change) stays as it was, so the next
    /// list still shows it.
    /// </summary>
    public static SentState Settle(SentState then, SentState now, IEnumerable<string> doneKeys)
    {
        Dictionary<string, SentPlayer> players = then.Players.ToDictionary(p => p.Email);
        Dictionary<string, SentPlayer> after = now.Players.ToDictionary(p => p.Email);
        List<string> removed = [.. then.PlanningRemoved];
        foreach (string key in doneKeys)
        {
            (string kind, string email) = Split(key);
            email = email.ToLowerInvariant();
            if (kind == "start") { then = then with { StartsOn = now.StartsOn, StartsAt = now.StartsAt, Zone = now.Zone }; continue; }
            if (key == AreaMap) { then = then with { Ao = now.Ao, Grid = now.Grid, Basemap = now.Basemap }; continue; }
            if (key == AreaPoints) { then = then with { Points = now.Points, Zones = now.Zones }; continue; }
            if (kind == "point")
            {
                // By id (#1291): only the point that was sent joins the baseline. A greyed (moved or removed) point keeps its old record, so it stays on the list.
                if (Guid.TryParse(email, out Guid pid) && now.Points.FirstOrDefault(x => x.Id == pid) is { } sent && then.Points.All(x => x.Id != pid))
                    then = then with { Points = [.. then.Points, sent] };
                continue;
            }
            if (kind == "zone")
            {
                if (Guid.TryParse(email, out Guid zid) && now.Zones.FirstOrDefault(x => x.Id == zid) is { } sentZone && then.Zones.All(x => x.Id != zid))
                    then = then with { Zones = [.. then.Zones, sentZone] };
                continue;
            }
            if (key == AreaBriefing) { then = then with { Sections = now.Sections }; continue; }
            if (kind == "rename")
            {
                // Units are matched by id: the saved name moves to the new one for that unit only.
                if (Guid.TryParse(email, out Guid unitId) && now.Units.FirstOrDefault(u => u.Id == unitId) is { } renamed)
                    then = then with { Units = [.. then.Units.Select(u => u.Id == unitId ? u with { Name = renamed.Name } : u)] };
                continue;
            }
            if (kind == "gone") { players.Remove(email); continue; }
            if (!RosterKinds.Contains(kind)) continue;
            if (kind == "remove")
            {
                players.Remove(email);
                if (!removed.Contains(email)) removed.Add(email);   // Planning's own removal: the evidence an add may un-revoke on
                continue;
            }
            if (kind == "coleaderAdd" || kind == "coleaderRemove")
            {
                List<SentCoLeader> list = [.. (then.CoLeaders ?? []).Where(c => c.Email != email)];
                if (kind == "coleaderAdd" && now.CoLeaders?.FirstOrDefault(c => c.Email == email) is { } added) list.Add(added);
                then = then with { CoLeaders = list };
                // Back on the roster as a player: kept in the baseline, so "added" is not shown for someone Tracking already holds.
                if (kind == "coleaderRemove" && after.TryGetValue(email, out SentPlayer? back)) players[email] = back;
                continue;
            }
            if (!after.TryGetValue(email, out SentPlayer? planned)) continue;
            if (kind == "add") { players[email] = planned; removed.Remove(email); continue; }
            if (!players.TryGetValue(email, out SentPlayer? was)) continue;
            players[email] = kind switch
            {
                "move" => was with { Unit = planned.Unit, UnitId = planned.UnitId },
                "role" => was with { Role = planned.Role },
                _ => was with { Callsign = planned.Callsign },
            };
        }
        return then with { Players = [.. players.Values.OrderBy(p => p.Email, StringComparer.Ordinal)], Removed = removed };
    }
}
