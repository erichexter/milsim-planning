using FluentAssertions;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// The rules of "Send changes" for players (#1065), as plain functions with no database and no Tracking.
/// The first test is the board's amber row (G06): RANGER was put in 1-2 Dagger in Planning, and Tracking has him in 1-3 Saber.
/// </summary>
public class SendUpdatePlanTests
{
    private static readonly Guid Viper = Guid.NewGuid(), Dagger = Guid.NewGuid(), Saber = Guid.NewGuid();

    private static SentPlayer P(string call, string? unit, Guid? id, string role = "Soldier") => new($"{call.ToLowerInvariant()}@example.com", call, unit, id, role);

    private static SentState State(params SentPlayer[] players) => new(
        "baron@example.com", null, null, null, [], [.. players], ["baron@example.com"], null, "", null, [], [], []);

    private static TrackingMember M(uint wire, string call, string? unit, string role = "Soldier", bool revoked = false, string? email = null) =>
        new(wire, email ?? $"{call.ToLowerInvariant()}@example.com", false, call, unit, "Player", null, role, null, false, revoked, false, false, false, null, null);

    private static readonly IReadOnlyDictionary<string, string> NoChoices = new Dictionary<string, string>();

    [Fact]
    public void A_unit_rename_runs_before_the_roster_part_so_a_move_into_the_renamed_unit_finds_it()
    {
        // #1288 B2 (R7): roster first made a second unit with the new name, and the rename then stopped on it.
        string[] order = SendUpdatePlan.PartOrder;
        Array.IndexOf(order, "rename").Should().BeLessThan(Array.IndexOf(order, "roster"));
        SendUpdatePlan.PartOf(new SendChange("unitRename:x", "unitRename", "", "")).Should().Be("rename");
    }

    [Fact]
    public void The_unit_now_comes_from_the_unit_id_when_the_text_is_stale()
    {
        TrackingUnit[] units = [new(1, "1st Platoon", "Platoon", null), new(2, "1-1 Viper", "Squad", 1), new(3, "2nd Platoon", "Platoon", null)];
        TrackingMember stale = M(2, "RANGER", "1st Platoon/1-1 Viper") with { UnitWireId = 3 };   // moved to 2nd Platoon by id only
        TrackingMember squad = M(3, "LYNX", "old text") with { UnitWireId = 2 };
        TrackingMember none = M(4, "SAM", "kept") with { UnitWireId = null };                      // no id: the text stays
        TrackingMember lost = M(5, "KAI", "kept too") with { UnitWireId = 99 };                    // an id not in the list: the text stays

        IReadOnlyList<TrackingMember> r = TrackingUnitLabels.Resolve([stale, squad, none, lost], units);

        r.Select(m => m.Unit).Should().Equal("2nd Platoon", "1st Platoon/1-1 Viper", "kept", "kept too");
    }

    [Fact]
    public void A_field_move_by_id_is_a_conflict_once_the_unit_is_resolved_and_invisible_before()
    {
        SentState then = State(P("RANGER", "1st Platoon/1-1 Viper", Viper)), now = State(P("RANGER", "1st Platoon/1-2 Dagger", Dagger));
        TrackingUnit[] units = [new(1, "1st Platoon", "Platoon", null), new(2, "1-1 Viper", "Squad", 1), new(3, "1-3 Saber", "Squad", 1)];
        TrackingMember raw = M(2, "RANGER", "1st Platoon/1-1 Viper") with { UnitWireId = 3 };   // text stale, id moved

        SendUpdatePlan.FindConflicts(then, now, [raw], 1).Should().BeEmpty("the stale text looks like 'never moved': the bug");
        SendUpdatePlan.FindConflicts(then, now, TrackingUnitLabels.Resolve([raw], units), 1).Should().ContainSingle()
            .Which.TrackingUnit.Should().Be("1st Platoon/1-3 Saber");
    }

    [Fact]
    public void The_boards_amber_row_names_both_units_and_is_a_conflict_only_when_Tracking_moved_the_player()
    {
        SentState then = State(P("RANGER", "1st/1-1 Viper", Viper)), now = State(P("RANGER", "1st/1-2 Dagger", Dagger));
        List<RosterConflict> c = SendUpdatePlan.FindConflicts(then, now, [M(2, "RANGER", "1st/1-3 Saber")], 1);
        c.Should().ContainSingle().Which.Title.Should().Be("RANGER: you put them in 1-2 Dagger; in Tracking they are in 1-3 Saber");

        // The controls: still where the send put them, or already where Planning wants them, is no conflict.
        SendUpdatePlan.FindConflicts(then, now, [M(2, "RANGER", "1st/1-1 Viper")], 1).Should().BeEmpty();
        SendUpdatePlan.FindConflicts(then, now, [M(2, "RANGER", "1st/1-2 Dagger")], 1).Should().BeEmpty();
    }

    [Fact]
    public void A_role_change_is_sent_with_the_unit_and_callsign_Tracking_has_now()
    {
        SentState then = State(P("LYNX", "2nd/2-2 Arrow", Viper)), now = State(P("LYNX", "2nd/2-2 Arrow", Viper, "SquadLeader"));
        UpdateActions a = SendUpdatePlan.Compute(then, now, [M(3, "LYNX-FIELD", "3rd/3-1 Fox", email: "lynx@example.com")], 1, ["role:lynx@example.com"], NoChoices);
        TrackingRosterRow row = a.Rows.Should().ContainSingle().Subject;
        (row.Callsign, row.Unit, row.Role).Should().Be(("LYNX-FIELD", "3rd/3-1 Fox", "SquadLeader"));
        a.Done.Should().Contain("role:lynx@example.com");
    }

    [Fact]
    public void With_the_role_route_a_role_only_change_is_a_role_call_and_no_row()
    {
        SentState then = State(P("LYNX", "2nd/2-2 Arrow", Viper)), now = State(P("LYNX", "2nd/2-2 Arrow", Viper, "SquadLeader"));
        IReadOnlyList<TrackingMember> roster = [M(3, "LYNX-FIELD", "3rd/3-1 Fox", email: "lynx@example.com")];
        UpdateActions a = SendUpdatePlan.Compute(then, now, roster, 1, ["role:lynx@example.com"], NoChoices, roleRoute: true);
        a.Rows.Should().BeEmpty("the route carries no unit or callsign, so nothing of the field move can be overwritten");
        a.Roles.Should().ContainSingle().Which.Should().Be(new RoleChange(3, "lynx@example.com", "LYNX-FIELD", "SquadLeader"));
        a.Done.Should().Contain("role:lynx@example.com");

        // Control: without the route the same change is a row, as before.
        SendUpdatePlan.Compute(then, now, roster, 1, ["role:lynx@example.com"], NoChoices).Rows.Should().ContainSingle();
    }

    [Fact]
    public void With_the_role_route_a_role_change_that_also_moves_the_player_still_goes_as_one_row()
    {
        SentState then = State(P("LYNX", "2nd/2-2 Arrow", Viper)), now = State(P("LYNX", "1st/1-1 Viper", Viper, "SquadLeader"));
        UpdateActions a = SendUpdatePlan.Compute(then, now, [M(3, "LYNX", "2nd/2-2 Arrow", email: "lynx@example.com")], 1,
            ["role:lynx@example.com", "move:lynx@example.com"], NoChoices, roleRoute: true);
        a.Roles.Should().BeEmpty("a move needs the import, and the row carries the role too");
        a.Rows.Should().ContainSingle().Which.Role.Should().Be("SquadLeader");
    }

    [Fact]
    public void A_clashing_move_is_held_with_no_choice_and_keep_Tracking_writes_no_row()
    {
        SentState then = State(P("RANGER", "1st/1-1 Viper", Viper)), now = State(P("RANGER", "1st/1-2 Dagger", Dagger));
        IReadOnlyList<TrackingMember> roster = [M(2, "RANGER", "1st/1-3 Saber")];
        string key = "move:ranger@example.com";

        UpdateActions none = SendUpdatePlan.Compute(then, now, roster, 1, [key], NoChoices);
        none.Rows.Should().BeEmpty();
        none.Held.Should().ContainSingle();
        none.Done.Should().NotContain(key, "a held move stays on the list");

        UpdateActions keep = SendUpdatePlan.Compute(then, now, roster, 1, [key], new Dictionary<string, string> { [key] = "tracking" });
        keep.Rows.Should().BeEmpty();
        keep.Done.Should().Contain(key);

        UpdateActions use = SendUpdatePlan.Compute(then, now, roster, 1, [key], new Dictionary<string, string> { [key] = "planning" });
        use.Rows.Should().ContainSingle().Which.Unit.Should().Be("1st/1-2 Dagger");
        use.Done.Should().Contain(key);
    }

    [Fact]
    public void A_revoked_member_is_never_in_a_row_and_a_removal_is_a_revoke()
    {
        SentState then = State(P("SAM", "1st", Viper), P("KAI", "1st", Viper)), now = State(P("SAM", "1st", Viper, "SquadLeader"), P("KAI", "1st", Viper, "SquadLeader"));
        UpdateActions a = SendUpdatePlan.Compute(then, now, [M(2, "SAM", "1st", revoked: true), M(3, "KAI", "1st")], 1,
            ["role:sam@example.com", "role:kai@example.com"], NoChoices);
        a.Rows.Should().ContainSingle().Which.Email.Should().Be("kai@example.com", "the control: the member who is in the game does get a row");
        a.Notes.Should().ContainSingle(n => n.Contains("SAM"));

        UpdateActions gone = SendUpdatePlan.Compute(then, State(), [M(2, "SAM", "1st"), M(3, "KAI", "1st", revoked: true)], 1,
            ["remove:sam@example.com", "remove:kai@example.com"], NoChoices);
        gone.Revokes.Should().Equal([(2u, "SAM")]);
        gone.Done.Should().Contain(["remove:sam@example.com", "gone:kai@example.com"], "Tracking already agrees about KAI, but the removal was not Planning's, so it settles as gone");
        gone.Rows.Should().BeEmpty();
    }

    [Fact]
    public void The_owner_is_never_written_or_revoked()
    {
        SentState then = State(P("BARON", "1st", Viper)), now = State();
        UpdateActions a = SendUpdatePlan.Compute(then, now, [M(1, "BARON", "1st", "FactionLeader")], 1, ["remove:baron@example.com"], NoChoices);
        a.Revokes.Should().BeEmpty();
        a.Rows.Should().BeEmpty();
    }

    [Fact]
    public void The_baseline_moves_only_for_the_keys_that_were_settled()
    {
        SentState then = State(P("WREN", "1st/1-1 Viper", Viper), P("LYNX", "2nd/2-2 Arrow", Saber), P("BISHOP", "1st/1-1 Viper", Viper));
        SentState now = State(P("WREN", "1st/1-2 Dagger", Dagger), P("LYNX", "2nd/2-2 Arrow", Saber, "SquadLeader"), P("NEW", "1st/1-1 Viper", Viper));
        SentState settled = SendUpdatePlan.Settle(then, now, ["move:wren@example.com", "add:new@example.com", "remove:bishop@example.com"]);
        settled.Players.Select(p => p.Callsign).Should().BeEquivalentTo("WREN", "LYNX", "NEW");
        settled.Players.Single(p => p.Callsign == "WREN").UnitId.Should().Be(Dagger);
        settled.Players.Single(p => p.Callsign == "LYNX").Role.Should().Be("Soldier", "the role change was not settled, so it stays on the list");
    }

    [Fact]
    public void The_first_send_into_a_game_never_sends_a_member_who_is_revoked_in_Tracking()
    {
        TrackingRosterRow row(string call) => new($"{call}@example.com", call.ToUpperInvariant(), "1st", "Soldier");
        var merge = TrackingSendPlan.MergeRoster([row("sam"), row("kai"), row("new")], [M(2, "SAM", "elsewhere", revoked: true), M(3, "KAI", "elsewhere")], 1);
        merge.ToSend.Select(r => r.Email).Should().BeEquivalentTo("kai@example.com", "new@example.com");
        merge.RevokedSkipped.Should().Be(1);
    }

    [Fact]
    public void A_removal_revokes_only_a_member_Planning_sent_never_the_owner_or_one_who_exists_only_in_Tracking()
    {
        SentState then = State(P("SAM", "1st", Viper)), now = State();
        IReadOnlyList<TrackingMember> roster = [M(1, "BARON", "1st", "FactionLeader"), M(2, "SAM", "1st"), M(9, "WALKUP", null)];
        // The control: SAM is in the baseline, so SAM is revoked.
        SendUpdatePlan.Compute(then, now, roster, 1, ["remove:sam@example.com"], NoChoices).Revokes.Should().Equal([(2u, "SAM")]);
        // Forged keys for the owner and for a member Planning never sent: nothing is revoked.
        UpdateActions a = SendUpdatePlan.Compute(then, now, roster, 1, ["remove:baron@example.com", "remove:walkup@example.com"], NoChoices);
        a.Revokes.Should().BeEmpty();
        a.Done.Should().BeEmpty();
    }

    [Fact]
    public void A_ticked_add_for_a_removed_player_unrevokes_and_sends_the_row_but_other_changes_do_not()
    {
        SentState then = State() with { Removed = ["sam@example.com"] }, now = State(P("SAM", "1st", Viper));
        IReadOnlyList<TrackingMember> roster = [M(1, "BARON", "1st", "FactionLeader"), M(2, "SAM", "1st", revoked: true)];
        UpdateActions a = SendUpdatePlan.Compute(then, now, roster, 1, ["add:sam@example.com"], NoChoices);
        a.Restores.Should().Equal([(2u, "SAM")]);

        // The control: the same add when Planning did not send the removal (a marshal did) un-revokes nobody and sends no row.
        UpdateActions field = SendUpdatePlan.Compute(State(), now, roster, 1, ["add:sam@example.com"], NoChoices);
        field.Restores.Should().BeEmpty();
        field.Rows.Should().BeEmpty();
        field.Done.Should().BeEmpty("the row stays on the list");
        field.Notes.Should().ContainSingle().Which.Should().Contain(SendUpdatePlan.FieldRemoval);
        a.Rows.Should().ContainSingle().Which.Callsign.Should().Be("SAM");
        a.Done.Should().Contain("add:sam@example.com");

        // A callsign change for the same removed player does neither.
        SentState was = State(P("SAM", "1st", Viper)), renamed = State(P("SAM2", "1st", Viper));
        UpdateActions c = SendUpdatePlan.Compute(was, renamed, roster, 1, ["callsign:sam@example.com"], NoChoices);
        c.Restores.Should().BeEmpty();
        c.Rows.Should().BeEmpty();
    }

    [Fact]
    public void Settling_a_new_point_adds_only_that_point_and_keeps_a_greyed_one_as_it_was()
    {
        Guid rally = Guid.NewGuid(), water = Guid.NewGuid();
        SentPoint oldRally = new(rally, "Rally point", "Rally", 1, 1, 0, "Faction", null, false);
        SentPoint movedRally = oldRally with { LatE7 = 2 }, newWater = new(water, "Water point", "Rally", 3, 3, 0, "Faction", null, false);
        SentState then = State() with { Points = [oldRally] }, now = State() with { Points = [movedRally, newWater] };

        SentState settled = SendUpdatePlan.Settle(then, now, [$"point:{water}"]);

        settled.Points.Should().BeEquivalentTo([oldRally, newWater], "the moved point keeps its old record, so its greyed row stays on the list");
        // The control: the old whole-area key still takes everything, which is the bug if an update uses it.
        SendUpdatePlan.Settle(then, now, [SendUpdatePlan.AreaPoints]).Points.Should().Contain(movedRally);
    }
}
