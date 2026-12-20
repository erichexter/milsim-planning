using System.Text.RegularExpressions;

namespace MilsimPlanning.Api.Fields;

/// <summary>One player as the auto-balance sees them. <c>Side</c> and <c>Squad</c> are where they are now: -1 and null for nowhere.</summary>
public sealed record BalancePlayer(Guid Id, string Name, string? Callsign, string? Team, string? PlayWith, int Side, Guid? Squad);

/// <summary>Where one player goes: the side's index and the squad's index on that side.</summary>
public sealed record BalancePlace(int Side, int Squad);

/// <summary>
/// The result. <c>Squads</c> is how many squads each side needs. <c>Groups</c> is how many friend groups
/// (two or more people) there are, and <c>Moved</c> how many of them were not in one squad before and are now.
/// <c>Pairs</c> is true when every moved group is two people, so the page can say "pairs".
/// </summary>
public sealed record BalanceResult(IReadOnlyDictionary<Guid, BalancePlace> Places, IReadOnlyList<int> Squads, int Groups, int Moved, bool Pairs);

/// <summary>
/// K02's "Auto-balance" (path B, #1089): two sides of about the same size, cut into squads of eight,
/// with friends kept together. A pure function, so the unit tests can try every shape quickly.
///
/// <para><b>WHO ARE FRIENDS.</b> Two players are in one group when they wrote the same team, or when
/// one named the other in "Play with" (a callsign or a full name, as K03 asks for it). Groups join up:
/// if Ana names Ben and Ben names Cy, all three play together. A name nobody on the event has is ignored,
/// because the friend may not have signed up yet.</para>
///
/// <para><b>HOW.</b> Largest group first, each to the side with fewer players that still has room for
/// the whole group, so the sides end within one group of each other. Then the same on each side over
/// its squads. A group never splits unless it is bigger than a squad. When no squad has room for a
/// group, it goes whole into the emptiest squad: a squad of nine is better than splitting two friends.</para>
///
/// <para><b>CAPS.</b> A side is not filled past its places. If no side has room for a group, the group
/// goes whole to the smaller side, and the page shows the count against the cap. That only happens
/// when the event already has more players than places.</para>
/// </summary>
public static class SideBalancer
{
    public const int SquadSize = 8;

    public static BalanceResult Balance(IReadOnlyList<BalancePlayer> players, IReadOnlyList<int?> caps)
    {
        int sides = caps.Count;
        if (sides == 0) throw new ArgumentException("An event needs at least one side.", nameof(caps));
        List<List<BalancePlayer>> groups = Groups(players);

        // 1. Sides. Ordinal ties on the first name keep the result the same from one run to the next.
        var onSide = new List<List<BalancePlayer>>[sides];
        int[] count = new int[sides];
        for (int s = 0; s < sides; s++) onSide[s] = [];
        foreach (List<BalancePlayer> g in groups)
        {
            int side = Smallest(count, s => caps[s] is not { } cap || count[s] + g.Count <= cap) ?? Smallest(count, _ => true)!.Value;
            onSide[side].Add(g);
            count[side] += g.Count;
        }

        // 2. Squads, on each side.
        var places = new Dictionary<Guid, BalancePlace>();
        var squads = new int[sides];
        for (int s = 0; s < sides; s++)
        {
            int n = Math.Max(1, (count[s] + SquadSize - 1) / SquadSize);
            squads[s] = n;
            int[] size = new int[n];
            foreach (List<BalancePlayer> g in onSide[s])
            {
                if (g.Count > SquadSize)
                {
                    /* A group bigger than a squad (a whole team) fills squads in turn, emptiest first. */
                    foreach (BalancePlayer p in g)
                    {
                        int q = Smallest(size, _ => true)!.Value;
                        places[p.Id] = new BalancePlace(s, q);
                        size[q]++;
                    }
                    continue;
                }
                int squad = Smallest(size, q => size[q] + g.Count <= SquadSize) ?? Smallest(size, _ => true)!.Value;
                foreach (BalancePlayer p in g) places[p.Id] = new BalancePlace(s, squad);
                size[squad] += g.Count;
            }
        }

        List<List<BalancePlayer>> friends = groups.Where(g => g.Count > 1).ToList();
        List<List<BalancePlayer>> moved = friends
            .Where(g => !(g.All(p => p.Side == g[0].Side && p.Squad is not null && p.Squad == g[0].Squad)))
            .ToList();
        return new BalanceResult(places, squads, friends.Count, moved.Count, moved.Count > 0 && moved.All(g => g.Count == 2));
    }

    /// <summary>
    /// Where a walk-up goes (#1089 acceptance): with the friend they named, if that side has a place;
    /// otherwise the side with fewer players that has a place; otherwise the smaller side. Returns the index.
    /// </summary>
    public static int WalkUpSide(IReadOnlyList<int> players, IReadOnlyList<int?> caps, int? friendSide)
    {
        bool Room(int s) => caps[s] is not { } cap || players[s] < cap;
        if (friendSide is { } f && Room(f)) return f;
        int[] count = [.. players];
        return Smallest(count, Room) ?? Smallest(count, _ => true)!.Value;
    }

    /// <summary>The names a "Play with" answer gives: "VIPER, Sam Cole & kite" is three.</summary>
    public static IEnumerable<string> Named(string? playWith) =>
        string.IsNullOrWhiteSpace(playWith)
            ? []
            : Regex.Split(playWith, @"\s*(?:[,;/&+]|\band\b)\s*", RegexOptions.IgnoreCase)
                .Select(Key).Where(k => k.Length > 0);

    /// <summary>A name or callsign for matching: trimmed, lower case, inner spaces made single.</summary>
    public static string Key(string? s) => s is null ? "" : Regex.Replace(s.Trim(), @"\s+", " ").ToLowerInvariant();

    /// <summary>The friend groups, largest first. A player with no friends is a group of one.</summary>
    internal static List<List<BalancePlayer>> Groups(IReadOnlyList<BalancePlayer> players)
    {
        int[] parent = Enumerable.Range(0, players.Count).ToArray();
        int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        void Join(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[Math.Max(a, b)] = Math.Min(a, b); }

        /* Callsigns and names point at players. A name two players share points at both, which joins
         * them: if two people are called "Sam Cole", the one who named Sam meant one of them, and keeping
         * all three together is the safe mistake. */
        var byName = new Dictionary<string, List<int>>();
        void Index(string key, int i) { if (key.Length == 0) return; if (!byName.TryGetValue(key, out List<int>? l)) byName[key] = l = []; if (!l.Contains(i)) l.Add(i); }
        var byTeam = new Dictionary<string, int>();
        for (int i = 0; i < players.Count; i++)
        {
            Index(Key(players[i].Callsign), i);
            Index(Key(players[i].Name), i);
            string team = Key(players[i].Team);
            if (team.Length == 0) continue;
            if (byTeam.TryGetValue(team, out int first)) Join(first, i); else byTeam[team] = i;
        }
        for (int i = 0; i < players.Count; i++)
            foreach (string name in Named(players[i].PlayWith))
                if (byName.TryGetValue(name, out List<int>? hits))
                    foreach (int j in hits) Join(i, j);

        return Enumerable.Range(0, players.Count)
            .GroupBy(Find)
            .Select(g => g.Select(i => players[i]).OrderBy(p => p.Name, StringComparer.Ordinal).ToList())
            .OrderByDescending(g => g.Count)
            .ThenBy(g => g[0].Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The index with the lowest value that passes <paramref name="ok"/>; the first one on a tie.</summary>
    private static int? Smallest(int[] values, Func<int, bool> ok)
    {
        int? best = null;
        for (int i = 0; i < values.Length; i++)
            if (ok(i) && (best is null || values[i] < values[best.Value])) best = i;
        return best;
    }
}
