namespace MilsimPlanning.Api.Send;

/// <summary>A unit label that Tracking cannot take, and why.</summary>
public sealed record UnitLabelProblem(string Label, string Reason);

/// <summary>
/// The unit labels Send to Tracking writes, and what breaks them (#1050).
///
/// <para>Tracking's roster import takes one free-text <c>unit</c> label for each player, and it BUILDS the
/// units from it: it splits the label at "/" and makes (or finds) a platoon, then a squad under it. That
/// label is stored in a 32-character column, so it is the WHOLE label that must fit: a squad's label is
/// <c>platoon/squad</c>, not just the squad's name. One label over 32 fails the whole import with a bare
/// 500 (FieldCoordDb.cs:100). And a "/" inside a unit's own name would split the label in the wrong place
/// and make a unit the leader never drew.</para>
///
/// <para>The send job and the check both use <see cref="Label"/>, so what is checked is what is sent.</para>
/// </summary>
public static class TrackingUnitLabels
{
    public const string Separator = "/";

    /// <summary>The label for a player in this platoon, and this squad when they have one.</summary>
    public static string Label(string platoon, string? squad) =>
        string.IsNullOrWhiteSpace(squad) ? platoon.Trim() : $"{platoon.Trim()}{Separator}{squad.Trim()}";

    /// <summary>
    /// THE UNIT A MEMBER IS IN NOW (#1287). Tracking's field-move route sets only the unit id. The <c>unit</c> text stays
    /// as the last roster import wrote it, so it is stale after a move. Build the label from the id and the unit list
    /// (parent name and own name, as <see cref="Label"/> does). A member with no id, or an id not in the list, keeps the text.
    /// </summary>
    public static IReadOnlyList<TrackingMember> Resolve(IReadOnlyList<TrackingMember> roster, IReadOnlyList<TrackingUnit> units)
    {
        Dictionary<uint, TrackingUnit> byWire = units.GroupBy(u => u.WireId).ToDictionary(g => g.Key, g => g.First());
        string? LabelOf(uint wire)
        {
            if (!byWire.TryGetValue(wire, out TrackingUnit? u)) return null;
            return u.ParentUnitWireId is { } pw && byWire.TryGetValue(pw, out TrackingUnit? parent) ? Label(parent.Name, u.Name) : Label(u.Name, null);
        }
        return [.. roster.Select(m => m.UnitWireId is { } w && LabelOf(w) is { } label ? m with { Unit = label } : m)];
    }

    /// <summary>Tracking's roster with each member's unit built from the unit id (see <see cref="Resolve"/>).</summary>
    public static async Task<IReadOnlyList<TrackingMember>> ReadRosterAsync(ITrackingApi tracking, TrackingToken token, Guid eventId, CancellationToken ct)
    {
        IReadOnlyList<TrackingMember> roster = await tracking.GetRosterAsync(token, eventId, ct);
        return Resolve(roster, await tracking.ListUnitsAsync(token, eventId, ct));
    }

    /// <summary>Every label of the side that Tracking would fail on, or merge, in the order given.</summary>
    public static IReadOnlyList<UnitLabelProblem> Problems(IEnumerable<(string Platoon, IReadOnlyList<string> Squads)> platoons)
    {
        platoons = platoons.ToList();
        var found = new List<UnitLabelProblem>();
        foreach ((string platoon, IReadOnlyList<string> squads) in platoons)
        {
            if (platoon.Contains('/')) found.Add(new(platoon, "slash"));
            else if (Label(platoon, null).Length > TrackingCaps.UnitLabelMax) found.Add(new(Label(platoon, null), "tooLong"));
            foreach (string squad in squads)
            {
                if (squad.Contains('/')) found.Add(new(squad, "slash"));
                else if (!platoon.Contains('/') && Label(platoon, squad).Length > TrackingCaps.UnitLabelMax) found.Add(new(Label(platoon, squad), "tooLong"));
            }
        }
        // Tracking reuses a unit by (kind, parent, name) ignoring case, so two siblings with one name would become one unit.
        var list = platoons.ToList();
        foreach (var g in list.GroupBy(p => p.Platoon.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            found.Add(new(g.Key, "duplicate"));
        foreach ((string platoon, IReadOnlyList<string> squads) in list)
            foreach (var g in squads.GroupBy(q => q.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                found.Add(new($"{platoon}/{g.Key}", "duplicate"));
        return found;
    }
}
