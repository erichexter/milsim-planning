using FluentAssertions;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// The rules behind G06's list (#1064), as plain functions with no database. The first test is the
/// board's own fixture: seven changes a leader can send, and one greyed row that is shown and not counted.
/// </summary>
public class SendDiffTests
{
    private static readonly Guid Viper = Guid.NewGuid(), Dagger = Guid.NewGuid(), Arrow = Guid.NewGuid(), Cache = Guid.NewGuid();
    private static readonly Guid Water = Guid.NewGuid(), Schedule = Guid.NewGuid();
    // A box about 1 km across near Austin, so 80 m is a clear number.
    private const string Ao = """{"type":"Polygon","coordinates":[[[-97.75,30.24],[-97.74,30.24],[-97.74,30.25],[-97.75,30.25],[-97.75,30.24]]]}""";

    private static SentPlayer P(string call, string? unit, Guid? unitId, string role = "Soldier") => new($"{call.ToLowerInvariant()}@example.com", call, unit, unitId, role);

    /// <summary>The side as the last send left it.</summary>
    private static SentState Then() => new(
        "baron@example.com", new DateOnly(2026, 12, 12), new TimeOnly(9, 0), "America/Chicago",
        [new SentUnit(Viper, "Squad", "1-1 Viper"), new SentUnit(Dagger, "Squad", "1-2 Dagger"), new SentUnit(Arrow, "Squad", "2-2 Arrow")],
        [P("WREN", "1st/1-1 Viper", Viper), P("LYNX", "2nd/2-2 Arrow", Arrow), P("BISHOP", "1st/1-2 Dagger", Dagger), P("DUKE", "1st/1-2 Dagger", Dagger)],
        ["baron@example.com"], Ao, "Military|100|0|0", null,
        [new SentPoint(Cache, "Cache", "Rally", 302_450_000, -977_450_000, 0, "everyone on Raven", null, false)], [],
        [new SentSection(Schedule, "Schedule", "aaaa", "Everyone")]);

    /// <summary>The same side after the board's seven changes (and a rename).</summary>
    private static SentState Now()
    {
        SentState t = Then();
        return t with
        {
            StartsOn = new DateOnly(2026, 12, 19),
            Units = [new SentUnit(Viper, "Squad", "1-1 Viper"), new SentUnit(Dagger, "Squad", "1-2 Dagger"), new SentUnit(Arrow, "Squad", "2-2 Lance II")],
            Players = [P("WREN", "1st/1-2 Dagger", Dagger), P("LYNX", "2nd/2-2 Lance II", Arrow, "SquadLeader"), P("DUKE", "1st/1-2 Dagger", Dagger)],
            // The north edge moved 80 m north: 80 m is about 0.000724 degrees of latitude.
            Ao = """{"type":"Polygon","coordinates":[[[-97.75,30.24],[-97.74,30.24],[-97.74,30.250724],[-97.75,30.250724],[-97.75,30.24]]]}""",
            Points = [.. t.Points, new SentPoint(Water, "Water point", "Rally", 302_460_000, -977_460_000, 0, "everyone on Raven", null, false)],
            Sections = [new SentSection(Schedule, "Schedule", "bbbb", "Everyone")],
        };
    }

    [Fact]
    public void No_row_promises_a_message_to_players_or_an_announcement_draft()
    {
        // #1293: no code emails a moved player or offers a draft, so the copy must not say it does.
        // The board's moves and the moved start are the two rows that used to promise it.
        List<SendChange> changes = SendDiff.Compute(Then(), Now(), "Raven");
        changes.Should().Contain(c => c.Kind == "move").And.Contain(c => c.Kind == "start", "the control: both rows exist");
        string all = string.Join(" | ", changes.Select(c => c.Detail));
        all.Should().NotContainEquivalentOf("get a message");
        all.Should().NotContainEquivalentOf("announcement draft");
    }

    [Fact]
    public void The_board_fixture_gives_its_seven_changes_and_one_greyed_row()
    {
        List<SendChange> changes = SendDiff.Compute(Then(), Now(), "Raven");

        changes.Where(c => c.Sendable).Select(c => c.Title).Should().BeEquivalentTo(
        [
            "WREN: 1-1 Viper → 1-2 Dagger (Raven)",
            "AO edge moved 80 m north",
            "Event briefing › Schedule edited",
            "New point: Water point (everyone on Raven)",
            "LYNX: Player → Squad leader",
            "Start moved: Sat Dec 12 → Sat Dec 19, 09:00",
            "BISHOP removed",
        ]);
        SendDiff.Count(changes).Should().Be(7, "the button says \"Send 7 changes\"");

        SendChange rename = changes.Single(c => !c.Sendable);
        rename.Title.Should().Be("Unit renamed: 2-2 Arrow → 2-2 Lance II");
        rename.Detail.Should().Be("Tracking cannot rename a unit yet. Stays in Planning.");
        changes.Single(c => c.Kind == "briefing").Tag.Should().Be("NEW TRACKING WORK");
        changes.Select(c => c.Key).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void A_side_that_did_not_change_has_no_changes()
    {
        SendDiff.Compute(Then(), Then(), "Raven").Should().BeEmpty();
    }

    [Fact]
    public void A_renamed_unit_is_one_row_and_not_a_move_for_each_member()
    {
        SentState now = Then() with
        {
            Units = [new SentUnit(Viper, "Squad", "1-1 Mamba"), new SentUnit(Dagger, "Squad", "1-2 Dagger"), new SentUnit(Arrow, "Squad", "2-2 Arrow")],
            Players = [P("WREN", "1st/1-1 Mamba", Viper), P("LYNX", "2nd/2-2 Arrow", Arrow), P("BISHOP", "1st/1-2 Dagger", Dagger), P("DUKE", "1st/1-2 Dagger", Dagger)],
        };
        List<SendChange> changes = SendDiff.Compute(Then(), now, "Raven");
        changes.Should().ContainSingle().Which.Kind.Should().Be("unitRename");
    }

    [Fact]
    public void Someone_who_became_a_co_leader_is_not_a_removal()
    {
        SentState now = Then() with { Players = Then().Players.Where(p => p.Callsign != "DUKE").ToList(), Leaders = ["baron@example.com", "duke@example.com"] };
        SendDiff.Compute(Then(), now, "Raven").Should().BeEmpty();
        // The control: the same list without that leader IS a removal.
        SendDiff.Compute(Then(), now with { Leaders = ["baron@example.com"] }, "Raven").Should().ContainSingle().Which.Key.Should().Be("remove:duke@example.com");
    }

    [Fact]
    public void A_new_player_a_callsign_change_and_both_a_move_and_a_role_change_each_get_a_row()
    {
        SentState now = Then() with
        {
            Players =
            [
                P("WREN", "1st/1-2 Dagger", Dagger, "SquadLeader"), new SentPlayer("lynx@example.com", "LYNXX", "2nd/2-2 Arrow", Arrow, "Soldier"),
                P("BISHOP", "1st/1-2 Dagger", Dagger), P("DUKE", "1st/1-2 Dagger", Dagger), P("RAVEN", null, null),
            ],
        };
        SendDiff.Compute(Then(), now, "Raven").Select(c => c.Key).Should().BeEquivalentTo(
            ["move:wren@example.com", "role:wren@example.com", "callsign:lynx@example.com", "add:raven@example.com"]);
    }

    [Theory]
    [InlineData(30.24, 30.25, -97.75, -97.74, 30.24, 30.251, -97.75, -97.74, "AO edge moved 111 m north")]       // north edge, 0.001 deg
    [InlineData(30.24, 30.25, -97.75, -97.74, 30.24, 30.25, -97.75, -97.739, "AO edge moved 96 m east")]           // east edge, 0.001 deg of longitude
    [InlineData(30.24, 30.25, -97.75, -97.74, 30.239, 30.25, -97.75, -97.74, "AO edge moved 111 m south")]         // south edge moved out
    [InlineData(30.24, 30.25, -97.75, -97.74, 30.239, 30.251, -97.75, -97.74, "AO redrawn")]                      // two edges
    public void The_AO_row_names_the_edge_when_one_edge_moved_and_says_redrawn_when_not(
        double s0, double n0, double w0, double e0, double s1, double n1, double w1, double e1, string expected)
    {
        static string Box(double s, double n, double w, double e) => FormattableString.Invariant($$"""{"type":"Polygon","coordinates":[[[{{w}},{{s}}],[{{e}},{{s}}],[{{e}},{{n}}],[{{w}},{{n}}],[{{w}},{{s}}]]]}""");
        SentState then = Then() with { Ao = Box(s0, n0, w0, e0) }, now = Then() with { Ao = Box(s1, n1, w1, e1) };
        SendDiff.Compute(then, now, "Raven").Should().ContainSingle().Which.Title.Should().Be(expected);
    }

    [Fact]
    public void The_same_polygon_written_again_is_not_a_change()
    {
        SendDiff.Compute(Then(), Then() with { Ao = Ao.Replace("-97.75", "-97.750000") }, "Raven").Should().BeEmpty();
    }

    [Fact]
    public void Points_zones_and_sections_that_are_gone_or_changed_are_rows()
    {
        var zone = new SentZone(Guid.NewGuid(), "Spawn", "Staging", Ao, "everyone on Raven");
        SentState then = Then() with { Zones = [zone] };
        SentState now = then with
        {
            Points = [then.Points[0] with { Name = "Big cache" }],
            Zones = [],
            Sections = [],
        };
        SendDiff.Compute(then, now, "Raven").Select(c => c.Title).Should().BeEquivalentTo(
            ["Point changed: Big cache (everyone on Raven)", "Zone removed: Spawn", "Event briefing › Schedule removed"]);
        // Grid and base layer.
        SendDiff.Compute(Then(), Then() with { Grid = "Military|200|0|0", Basemap = "{}" }, "Raven").Select(c => c.Kind).Should().BeEquivalentTo(["grid", "basemap"]);
    }

    [Fact]
    public void A_moved_start_inside_the_same_instant_is_not_a_change_but_a_new_time_is()
    {
        SendDiff.Compute(Then(), Then() with { StartsAt = new TimeOnly(9, 0) }, "Raven").Should().BeEmpty();
        SendDiff.Compute(Then(), Then() with { StartsAt = new TimeOnly(9, 30) }, "Raven").Should().ContainSingle().Which.Kind.Should().Be("start");
    }
}
