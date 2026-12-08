using FluentAssertions;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>The co-leader rules of G06 and "Send changes" (#1292), as plain functions with no database and no Tracking.</summary>
public class SendCoLeaderPlanTests
{
    private static readonly SentCoLeader Atlas = new("atlas@example.com", "ATLAS", "Atlas Smith");
    private static readonly IReadOnlyDictionary<string, string> NoChoices = new Dictionary<string, string>();

    private static SentState State(SentPlayer[]? players = null, SentCoLeader[]? coLeaders = null) => new(
        "baron@example.com", null, null, null, [], [.. players ?? []], ["baron@example.com", .. (coLeaders ?? []).Select(c => c.Email)], null, "", null, [], [], [],
        coLeaders is null ? null : [.. coLeaders]);

    private static TrackingMember M(uint wire, string email, string role, string? unit = null, bool revoked = false) =>
        new(wire, email, false, email.Split('@')[0].ToUpperInvariant(), unit, "Player", null, role, null, false, revoked, false, false, false, null, null);

    [Fact]
    public void An_added_and_a_removed_co_leader_each_make_one_row_and_no_change_makes_none()
    {
        SendDiff.Compute(State(coLeaders: []), State(coLeaders: [Atlas]), "Raven").Should().ContainSingle().Which.Key.Should().Be("coleaderAdd:atlas@example.com");
        SendDiff.Compute(State(coLeaders: [Atlas]), State(coLeaders: []), "Raven").Should().ContainSingle().Which.Key.Should().Be("coleaderRemove:atlas@example.com");
        SendDiff.Compute(State(coLeaders: [Atlas]), State(coLeaders: [Atlas]), "Raven").Should().BeEmpty("control: the same list is no change");
    }

    [Fact]
    public void A_baseline_from_before_the_list_existed_shows_no_co_leader_change()
    {
        SendDiff.Compute(State(), State(coLeaders: [Atlas]), "Raven").Should().BeEmpty();
    }

    [Fact]
    public void A_removed_co_leader_who_is_on_the_roster_is_one_row_and_not_also_an_added_player()
    {
        var player = new SentPlayer("atlas@example.com", "ATLAS", null, null, "Soldier");
        List<SendChange> changes = SendDiff.Compute(State(coLeaders: [Atlas]), State([player], []), "Raven");
        changes.Select(c => c.Key).Should().Equal("coleaderRemove:atlas@example.com");
    }

    [Fact]
    public void Removing_a_co_leader_who_is_not_a_player_revokes_them()
    {
        UpdateActions a = SendUpdatePlan.Compute(State(coLeaders: [Atlas]), State(coLeaders: []), [M(1, "baron@example.com", "FactionLeader"), M(5, "atlas@example.com", "FactionLeader")],
            1, ["coleaderRemove:atlas@example.com"], NoChoices);
        a.Revokes.Should().ContainSingle().Which.Wire.Should().Be(5u);
        a.Done.Should().Contain("coleaderRemove:atlas@example.com");
    }

    [Fact]
    public void Removing_a_co_leader_who_is_a_player_lowers_them_and_keeps_the_unit_Tracking_has()
    {
        var player = new SentPlayer("atlas@example.com", "ATLAS", "1st/1-1 Viper", null, "SquadLeader");
        IReadOnlyList<TrackingMember> roster = [M(1, "baron@example.com", "FactionLeader"), M(5, "atlas@example.com", "FactionLeader", "2nd Platoon")];
        UpdateActions a = SendUpdatePlan.Compute(State(coLeaders: [Atlas]), State([player], []), roster, 1, ["coleaderRemove:atlas@example.com"], NoChoices);
        a.Revokes.Should().BeEmpty("they stay in the game");
        TrackingRosterRow row = a.Rows.Should().ContainSingle().Subject;
        (row.Role, row.Unit).Should().Be(("SquadLeader", "2nd Platoon"), "lowered to the player role; a field move is not undone");

        UpdateActions viaRoute = SendUpdatePlan.Compute(State(coLeaders: [Atlas]), State([player], []), roster, 1, ["coleaderRemove:atlas@example.com"], NoChoices, roleRoute: true);
        viaRoute.Rows.Should().BeEmpty();
        viaRoute.Roles.Should().ContainSingle().Which.Role.Should().Be("SquadLeader");
    }

    [Fact]
    public void A_marshal_is_never_lowered_and_a_revoked_member_is_never_raised()
    {
        UpdateActions marshal = SendUpdatePlan.Compute(State(coLeaders: [Atlas]), State([new SentPlayer("atlas@example.com", "ATLAS", null, null, "Soldier")], []),
            [M(5, "atlas@example.com", "Marshal")], 1, ["coleaderRemove:atlas@example.com"], NoChoices);
        marshal.Rows.Should().BeEmpty();
        marshal.Roles.Should().BeEmpty();

        UpdateActions revoked = SendUpdatePlan.Compute(State(coLeaders: []), State(coLeaders: [Atlas]), [M(5, "atlas@example.com", "Soldier", revoked: true)],
            1, ["coleaderAdd:atlas@example.com"], NoChoices);
        revoked.Rows.Should().BeEmpty("the import would bring them back");
        revoked.Done.Should().BeEmpty();
    }

    [Fact]
    public void Adding_a_co_leader_raises_a_member_Tracking_has_and_imports_one_it_has_not()
    {
        UpdateActions has = SendUpdatePlan.Compute(State(coLeaders: []), State(coLeaders: [Atlas]), [M(5, "atlas@example.com", "Soldier", "2nd Platoon")], 1, ["coleaderAdd:atlas@example.com"], NoChoices);
        TrackingRosterRow raised = has.Rows.Should().ContainSingle().Subject;
        (raised.Role, raised.Unit).Should().Be(("FactionLeader", "2nd Platoon"));

        UpdateActions hasNot = SendUpdatePlan.Compute(State(coLeaders: []), State(coLeaders: [Atlas]), [], 1, ["coleaderAdd:atlas@example.com"], NoChoices);
        hasNot.Rows.Should().ContainSingle().Which.Should().Be(new TrackingRosterRow("atlas@example.com", "ATLAS", null, "FactionLeader"));
    }

    [Fact]
    public void Settle_moves_the_co_leader_list_only_for_what_was_sent()
    {
        SentState then = State(coLeaders: [Atlas]), now = State(coLeaders: []);
        SendUpdatePlan.Settle(then, now, ["coleaderRemove:atlas@example.com"]).CoLeaders.Should().BeEmpty();
        SendUpdatePlan.Settle(then, now, []).CoLeaders.Should().ContainSingle("control: an unsent change stays on the list");
    }
}
