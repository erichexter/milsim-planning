using FluentAssertions;
using MilsimPlanning.Api.Fields;

namespace MilsimPlanning.Api.Tests.Fields;

/// <summary>
/// K02's auto-balance (#1089), as a pure function: sides even, squads of eight, friends together, and
/// walk-ups to the smaller side. No database: every shape here runs in milliseconds.
/// </summary>
public class SideBalancerTests
{
    private static BalancePlayer P(string name, string? callsign = null, string? team = null, string? playWith = null, int side = 0, Guid? squad = null) =>
        new(Guid.NewGuid(), name, callsign, team, playWith, side, squad);

    private static readonly int?[] NoCaps = [null, null];

    [Fact]
    public void Ninety_six_players_in_pairs_split_48_and_48_in_six_squads_of_eight_with_every_pair_together()
    {
        var players = new List<BalancePlayer>();
        for (int i = 0; i < 48; i++)
        {
            players.Add(P($"A{i:00}", $"ALPHA{i:00}", playWith: $"BRAVO{i:00}"));
            players.Add(P($"B{i:00}", $"BRAVO{i:00}"));
        }

        BalanceResult r = SideBalancer.Balance(players, NoCaps);

        r.Places.Values.Count(p => p.Side == 0).Should().Be(48);
        r.Places.Values.Count(p => p.Side == 1).Should().Be(48);
        r.Squads.Should().Equal(6, 6);
        r.Places.Values.GroupBy(p => p).Select(g => g.Count()).Should().OnlyContain(n => n == 8);
        for (int i = 0; i < 96; i += 2) r.Places[players[i].Id].Should().Be(r.Places[players[i + 1].Id]);
        r.Groups.Should().Be(48);
        r.Moved.Should().Be(48, "nobody was in a squad before");
        r.Pairs.Should().BeTrue();
    }

    [Fact]
    public void Friends_join_up_through_play_with_names_and_teams_and_the_control_strangers_spread_out()
    {
        BalancePlayer ana = P("Ana Diaz", "ANA", playWith: "ben lopez");       // a full name, other case
        BalancePlayer ben = P("Ben Lopez", "BEN", playWith: "CY & someone not here");
        BalancePlayer cy = P("Cy Park", "CY");
        BalancePlayer dee = P("Dee", "DEE", team: "Hornets");
        BalancePlayer eli = P("Eli", "ELI", team: " hornets ");
        BalancePlayer[] loners = Enumerable.Range(0, 5).Select(i => P($"Solo {i}", $"SOLO{i}")).ToArray();

        BalanceResult r = SideBalancer.Balance([ana, ben, cy, dee, eli, .. loners], NoCaps);

        r.Places[ben.Id].Should().Be(r.Places[ana.Id]);
        r.Places[cy.Id].Should().Be(r.Places[ana.Id], "Ana names Ben, Ben names Cy: one group");
        r.Places[eli.Id].Should().Be(r.Places[dee.Id], "same team");
        r.Groups.Should().Be(2);
        r.Pairs.Should().BeFalse("one moved group has three people");
        // Control: ten players, so 5 and 5. Without the friend rule the groups would not decide the sides.
        r.Places.Values.Count(p => p.Side == 0).Should().Be(5);
    }

    [Fact]
    public void A_name_that_matches_nobody_joins_nobody()
    {
        BalancePlayer a = P("A", "A1", playWith: "GHOST");
        BalancePlayer b = P("B", "B1");
        BalanceResult r = SideBalancer.Balance([a, b], NoCaps);
        r.Places[a.Id].Side.Should().NotBe(r.Places[b.Id].Side);
        r.Groups.Should().Be(0);
    }

    [Fact]
    public void A_group_already_in_one_squad_is_not_counted_as_moved()
    {
        Guid squad = Guid.NewGuid();
        BalanceResult r = SideBalancer.Balance([P("A", "A1", playWith: "B1", squad: squad), P("B", "B1", squad: squad)], NoCaps);
        r.Groups.Should().Be(1);
        r.Moved.Should().Be(0);
    }

    [Fact]
    public void A_side_is_not_filled_past_its_places()
    {
        BalancePlayer[] ps = Enumerable.Range(0, 10).Select(i => P($"P{i}", $"C{i}")).ToArray();
        BalanceResult r = SideBalancer.Balance(ps, [3, null]);
        r.Places.Values.Count(p => p.Side == 0).Should().Be(3);
        r.Places.Values.Count(p => p.Side == 1).Should().Be(7);
    }

    [Fact]
    public void A_group_bigger_than_a_squad_fills_squads_in_turn_and_a_squad_never_splits_a_pair()
    {
        BalancePlayer[] team = Enumerable.Range(0, 10).Select(i => P($"T{i}", $"T{i}", team: "Big Team")).ToArray();
        BalancePlayer x = P("X", "X", playWith: "Y");
        BalancePlayer y = P("Y", "Y");
        BalanceResult r = SideBalancer.Balance([.. team, x, y], [null]);
        r.Squads.Should().Equal(2);
        r.Places[x.Id].Should().Be(r.Places[y.Id]);
        team.Select(t => r.Places[t.Id].Squad).Distinct().Should().HaveCount(2);
    }

    [Theory]
    [InlineData(10, 9, null, 1)]     // the smaller side
    [InlineData(9, 10, null, 0)]     // the control: the other way round
    [InlineData(10, 10, null, 0)]    // a tie goes to the first side
    [InlineData(10, 9, 0, 0)]        // with the friend they named, though that side is bigger
    public void A_walk_up_goes_to_the_smaller_side_unless_a_named_friend_is_on_the_other(int blufor, int opfor, int? friend, int expected) =>
        SideBalancer.WalkUpSide([blufor, opfor], NoCaps, friend).Should().Be(expected);

    [Fact]
    public void A_walk_up_does_not_follow_a_friend_onto_a_full_side()
    {
        SideBalancer.WalkUpSide([10, 9], [10, null], friendSide: 0).Should().Be(1);
        SideBalancer.WalkUpSide([5, 9], [10, 9], friendSide: null).Should().Be(0, "the smaller side has room");
        SideBalancer.WalkUpSide([9, 5], [10, 5], friendSide: null).Should().Be(0, "the smaller side is full, so the other");
    }

    [Fact]
    public void Play_with_is_split_on_commas_ands_and_ampersands()
    {
        SideBalancer.Named("VIPER, Sam  Cole & kite and Jo / MAX").Should().Equal("viper", "sam cole", "kite", "jo", "max");
        SideBalancer.Named("  ").Should().BeEmpty();
    }
}
