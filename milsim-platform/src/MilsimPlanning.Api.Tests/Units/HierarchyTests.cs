using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Units;

/// <summary>
/// The unit builder (HIER-01..06) and "my assignment". Staff build units; anyone on the side sees them;
/// no route moves or edits anything of another plan, whatever ids it is given.
/// </summary>
public class HierarchyTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private string P(string path, Guid? planId = null) => $"api/plans/{planId ?? _planId}/{path}";

    // ── Building units ───────────────────────────────────────────────────────

    [Fact]
    public async Task Staff_create_platoons_and_squads()
    {
        Person atlas = await _f.NewCoLeaderAsync(_planId);
        HttpResponseMessage res = await atlas.Client.PostAsJsonAsync(P("platoons"), new { name = "1st Platoon", isCommandElement = false });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        Guid platoonId = (await res.JsonAsync()).GetProperty("id").GetGuid();

        res = await _owner.Client.PostAsJsonAsync(P($"platoons/{platoonId}/squads"), new { name = "1-1 Viper" });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        (await res.JsonAsync()).GetProperty("name").GetString().Should().Be("1-1 Viper");

        var log = await _f.DbAsync(db => db.PlanActivities.Where(a => a.FactionPlanId == _planId).Select(a => a.Action).ToListAsync());
        log.Should().Contain("platoon.created").And.Contain("squad.created");
        (await _owner.Client.PostAsJsonAsync(P("platoons"), new { name = " " })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Players_and_unit_leaders_cannot_change_units()
    {
        (Guid platoonId, Guid squadId) = await _f.AddUnitsAsync(_planId);
        (Person knox, Guid knoxRow) = await _f.NewPlayerAsync(_planId, "Marcus Lee", "KNOX", Api.Data.Entities.UnitRole.PlatoonLeader);
        (Person player, Guid playerRow) = await _f.NewPlayerAsync(_planId, "Kai Lund");

        foreach (HttpClient c in new[] { knox.Client, player.Client })
        {
            (await c.PostAsJsonAsync(P("platoons"), new { name = "x" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await c.PostAsJsonAsync(P($"platoons/{platoonId}/squads"), new { name = "x" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await c.PutAsJsonAsync(P($"players/{playerRow}/squad"), new { squadId })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await c.PutAsJsonAsync(P($"players/{playerRow}/platoon"), new { platoonId })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await c.PatchAsJsonAsync(P($"players/{knoxRow}/role"), new { role = "XO" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await c.PostAsJsonAsync(P("players/bulk-assign"), new { playerIds = new[] { playerRow }, destination = $"squad:{squadId}" }))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        (await _f.RowAsync(playerRow)).SquadId.Should().BeNull();
    }

    /// <summary>
    /// H03 (#1021): a unit leader sees the units but cannot edit them. The older test above covers the
    /// create and move routes; this one covers rename and delete, and a SQUAD leader as well as a platoon
    /// leader. Every refusal must be a real 403 (the ids exist and the bodies are valid), and the owner
    /// and the leaders' own reads are the controls: without them "403 for everybody" would pass.
    /// </summary>
    [Fact]
    public async Task Unit_leaders_can_read_the_units_but_cannot_rename_or_delete_them()
    {
        (Guid platoonId, Guid squadId) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        (Person knox, _) = await _f.NewPlayerAsync(_planId, "Marcus Lee", "KNOX", Api.Data.Entities.UnitRole.PlatoonLeader);
        (Person viper, _) = await _f.NewPlayerAsync(_planId, "Dana Ruiz", "VIPER", Api.Data.Entities.UnitRole.SquadLeader);

        foreach (Person leader in new[] { knox, viper })
        {
            (await leader.Client.GetAsync(P("units"))).StatusCode.Should().Be(HttpStatusCode.OK, "a unit leader may look");

            (await leader.Client.PutAsJsonAsync(P($"platoons/{platoonId}"), new { name = "Renamed" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await leader.Client.PutAsJsonAsync(P($"squads/{squadId}"), new { name = "Renamed" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await leader.Client.DeleteAsync(P($"squads/{squadId}"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await leader.Client.DeleteAsync(P($"platoons/{platoonId}"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // Nothing changed, so each 403 was a refusal and not a lucky miss.
        (await _f.DbAsync(db => db.Platoons.Where(p => p.Id == platoonId).Select(p => p.Name).SingleAsync())).Should().Be("1st Platoon");
        (await _f.DbAsync(db => db.Squads.Where(s => s.Id == squadId).Select(s => s.Name).SingleAsync())).Should().Be("1-1 Viper");

        // Control: the owner can do the same calls.
        (await _owner.Client.PutAsJsonAsync(P($"squads/{squadId}"), new { name = "Renamed" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Assigning_moving_and_unassigning_a_player()
    {
        (Guid platoonId, Guid squadA) = await _f.AddUnitsAsync(_planId);
        Guid squadB = (await (await _owner.Client.PostAsJsonAsync(P($"platoons/{platoonId}/squads"), new { name = "1-2 Dagger" })).JsonAsync()).GetProperty("id").GetGuid();
        Guid row = await _f.AddRosterRowAsync(_planId, "kai@test.com", "Kai Lund");

        (await _owner.Client.PutAsJsonAsync(P($"players/{row}/squad"), new { squadId = squadA })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _f.RowAsync(row)).Should().Match<Api.Data.Entities.EventPlayer>(p => p.SquadId == squadA && p.PlatoonId == platoonId);

        await _owner.Client.PutAsJsonAsync(P($"players/{row}/squad"), new { squadId = squadB });
        (await _f.RowAsync(row)).SquadId.Should().Be(squadB);

        (await _owner.Client.PutAsJsonAsync(P($"players/{row}/platoon"), new { platoonId })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _f.RowAsync(row)).Should().Match<Api.Data.Entities.EventPlayer>(p => p.SquadId == null && p.PlatoonId == platoonId);

        await _owner.Client.PutAsJsonAsync(P($"players/{row}/squad"), new { squadId = (Guid?)null });
        (await _f.RowAsync(row)).Should().Match<Api.Data.Entities.EventPlayer>(p => p.SquadId == null && p.PlatoonId == null);
    }

    [Fact]
    public async Task Setting_and_clearing_a_position_label()
    {
        Guid row = await _f.AddRosterRowAsync(_planId, "kai@test.com", "Kai Lund");
        (await _owner.Client.PatchAsJsonAsync(P($"players/{row}/role"), new { role = "  Medic " })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _f.RowAsync(row)).Role.Should().Be("Medic");
        await _owner.Client.PatchAsJsonAsync(P($"players/{row}/role"), new { role = (string?)null });
        (await _f.RowAsync(row)).Role.Should().BeNull();
    }

    [Fact]
    public async Task Bulk_assign_to_a_squad_or_a_platoon()
    {
        (Guid platoonId, Guid squadId) = await _f.AddUnitsAsync(_planId);
        Guid a = await _f.AddRosterRowAsync(_planId, "a@test.com", "A");
        Guid b = await _f.AddRosterRowAsync(_planId, "b@test.com", "B");

        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(P("players/bulk-assign"), new { playerIds = new[] { a, b }, destination = $"squad:{squadId}" });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        (await res.JsonAsync()).GetProperty("moved").GetInt32().Should().Be(2);
        (await _f.RowAsync(a)).SquadId.Should().Be(squadId);
        (await _f.RowAsync(b)).PlatoonId.Should().Be(platoonId);

        await _owner.Client.PostAsJsonAsync(P("players/bulk-assign"), new { playerIds = new[] { a, b }, destination = $"platoon:{platoonId}" });
        (await _f.RowAsync(a)).Should().Match<Api.Data.Entities.EventPlayer>(p => p.SquadId == null && p.PlatoonId == platoonId);

        res = await _owner.Client.PostAsJsonAsync(P("players/bulk-assign"), new { playerIds = new[] { a }, destination = "invalid-format" });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReasonAsync()).Should().Be("badDestination");
    }

    // ── Renaming and deleting units (H01) ────────────────────────────────────

    [Fact]
    public async Task Staff_rename_a_platoon_and_a_squad()
    {
        (Guid platoonId, Guid squadId) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");

        (await _owner.Client.PutAsJsonAsync(P($"platoons/{platoonId}"), new { name = "2nd Platoon" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _owner.Client.PutAsJsonAsync(P($"squads/{squadId}"), new { name = "2-1 Lance" })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        JsonElement tree = await _owner.Client.GetFromJsonAsync<JsonElement>(P("units"));
        JsonElement platoon = tree.GetProperty("platoons")[0];
        platoon.GetProperty("name").GetString().Should().Be("2nd Platoon");
        platoon.GetProperty("squads")[0].GetProperty("name").GetString().Should().Be("2-1 Lance");
    }

    [Fact]
    public async Task A_unit_name_over_the_Tracking_label_cap_is_refused_at_entry()
    {
        (Guid platoonId, Guid squadId) = await _f.AddUnitsAsync(_planId);
        string tooLong = new('x', Api.Units.UnitLimits.MaxName + 1);

        async Task Rejects(Task<HttpResponseMessage> call)
        {
            HttpResponseMessage res = await call;
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await res.ReasonAsync()).Should().Be("nameTooLong");
        }

        await Rejects(_owner.Client.PostAsJsonAsync(P("platoons"), new { name = tooLong }));
        await Rejects(_owner.Client.PostAsJsonAsync(P($"platoons/{platoonId}/squads"), new { name = tooLong }));
        await Rejects(_owner.Client.PutAsJsonAsync(P($"platoons/{platoonId}"), new { name = tooLong }));
        await Rejects(_owner.Client.PutAsJsonAsync(P($"squads/{squadId}"), new { name = tooLong }));

        // A name exactly at the cap is accepted, so the test cannot pass by refusing everything.
        (await _owner.Client.PutAsJsonAsync(P($"platoons/{platoonId}"), new { name = new string('y', Api.Units.UnitLimits.MaxName) }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Deleting_a_platoon_removes_its_squads_and_frees_its_players()
    {
        (Guid platoonId, Guid squadId) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        Guid inSquad = await _f.AddRosterRowAsync(_planId, "a@test.com", "In Squad");
        Guid inHq = await _f.AddRosterRowAsync(_planId, "b@test.com", "In HQ");
        await _owner.Client.PutAsJsonAsync(P($"players/{inSquad}/squad"), new { squadId });
        await _owner.Client.PutAsJsonAsync(P($"players/{inHq}/platoon"), new { platoonId });

        (await _owner.Client.DeleteAsync(P($"platoons/{platoonId}"))).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await _f.DbAsync(db => db.Platoons.AnyAsync(p => p.Id == platoonId))).Should().BeFalse();
        (await _f.DbAsync(db => db.Squads.AnyAsync(s => s.Id == squadId))).Should().BeFalse("a platoon's squads go with it");
        // The players are not deleted: they return to "Not assigned".
        (await _f.RowAsync(inSquad)).Should().Match<Api.Data.Entities.EventPlayer>(p => p.SquadId == null && p.PlatoonId == null);
        (await _f.RowAsync(inHq)).Should().Match<Api.Data.Entities.EventPlayer>(p => p.SquadId == null && p.PlatoonId == null);
    }

    [Fact]
    public async Task Deleting_a_squad_frees_its_players_and_leaves_the_platoon()
    {
        (Guid platoonId, Guid squadId) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        Guid row = await _f.AddRosterRowAsync(_planId, "a@test.com", "Kai Lund");
        await _owner.Client.PutAsJsonAsync(P($"players/{row}/squad"), new { squadId });

        (await _owner.Client.DeleteAsync(P($"squads/{squadId}"))).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await _f.DbAsync(db => db.Squads.AnyAsync(s => s.Id == squadId))).Should().BeFalse();
        (await _f.DbAsync(db => db.Platoons.AnyAsync(p => p.Id == platoonId))).Should().BeTrue("deleting a squad does not touch its platoon");
        (await _f.RowAsync(row)).SquadId.Should().BeNull("the player stays on the side without a squad");
    }

    [Fact]
    public async Task Renaming_or_deleting_a_unit_of_another_plan_is_not_found()
    {
        HttpResponseMessage created = await _owner.Client.PostAsJsonAsync("api/plans", new { eventName = "OP: COLD STEEL", sideName = "Raven" });
        Guid planB = (await created.JsonAsync()).GetProperty("id").GetGuid();
        (Guid platoonB, Guid squadB) = await _f.AddUnitsAsync(planB, "B Platoon", "B Squad");

        // The ids are real, but not in THIS plan, so the route answers 404 like they do not exist.
        (await _owner.Client.PutAsJsonAsync(P($"platoons/{platoonB}"), new { name = "x" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _owner.Client.PutAsJsonAsync(P($"squads/{squadB}"), new { name = "x" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _owner.Client.DeleteAsync(P($"platoons/{platoonB}"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _owner.Client.DeleteAsync(P($"squads/{squadB}"))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await _f.DbAsync(db => db.Platoons.AnyAsync(p => p.Id == platoonB))).Should().BeTrue("nothing of plan B changed");
        (await _f.DbAsync(db => db.Squads.AnyAsync(s => s.Id == squadB))).Should().BeTrue();
    }

    // ── Reading units ────────────────────────────────────────────────────────

    [Fact]
    public async Task Anyone_on_the_side_sees_the_tree_and_a_stranger_gets_404()
    {
        (Guid platoonId, Guid squadId) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        (Person viper, Guid viperRow) = await _f.NewPlayerAsync(_planId, "Dana Ruiz", "VIPER");
        Guid hq = await _f.AddRosterRowAsync(_planId, "knox@test.com", "Marcus Lee", "KNOX");
        await _f.AddRosterRowAsync(_planId, "kai@test.com", "Kai Lund");
        await _owner.Client.PutAsJsonAsync(P($"players/{viperRow}/squad"), new { squadId });
        await _owner.Client.PutAsJsonAsync(P($"players/{hq}/platoon"), new { platoonId });

        HttpResponseMessage res = await viper.Client.GetAsync(P("units"));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement tree = await res.JsonAsync();
        JsonElement platoon = tree.GetProperty("platoons")[0];
        platoon.GetProperty("hqPlayers")[0].GetProperty("callsign").GetString().Should().Be("KNOX");
        platoon.GetProperty("squads")[0].GetProperty("players")[0].GetProperty("name").GetString().Should().Be("Dana Ruiz");
        tree.GetProperty("unassignedPlayers").EnumerateArray().Select(p => p.GetProperty("name").GetString()).Should().Equal("Kai Lund");
        tree.ToString().Should().NotContain("@test.com", "players do not get each other's emails");

        Person stranger = await _f.PersonAsync();
        (await stranger.Client.GetAsync(P("units"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// M3 (#1248): the units list names only people who hold a place. A declined, waiting, wait-listed or
    /// offered row is not on the side, and everyone else could read their names here. One row for each
    /// status, so adding a status later has to decide; the OnTheSide row is the control, so "nobody is
    /// listed" cannot pass. Staff get the same list: the roster page is where they handle the others.
    /// </summary>
    [Fact]
    public async Task The_units_list_names_only_people_who_hold_a_place()
    {
        (_, Guid squadId) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        (Person viper, Guid viperRow) = await _f.NewPlayerAsync(_planId, "Dana Ruiz", "VIPER");
        await _owner.Client.PutAsJsonAsync(P($"players/{viperRow}/squad"), new { squadId });
        await _f.AddRosterRowAsync(_planId, "kai@test.com", "Kai Lund");
        var byStatus = new Dictionary<Api.Data.Entities.RosterStatus, string>
        {
            [Api.Data.Entities.RosterStatus.WaitingForApproval] = "Waiting Wes",
            [Api.Data.Entities.RosterStatus.Waitlisted] = "Waitlisted Wil",
            [Api.Data.Entities.RosterStatus.Offered] = "Offered Olive",
            [Api.Data.Entities.RosterStatus.Lapsed] = "Declined Dee",
            [Api.Data.Entities.RosterStatus.Declined] = "Refused Rae",
        };
        // Every status the enum has must be in the table above, or the list below proves less than it says.
        byStatus.Keys.Append(Api.Data.Entities.RosterStatus.OnTheSide).Should()
            .BeEquivalentTo(Enum.GetValues<Api.Data.Entities.RosterStatus>());
        foreach ((Api.Data.Entities.RosterStatus status, string name) in byStatus)
        {
            Guid id = await _f.AddRosterRowAsync(_planId, $"{status}@test.com".ToLowerInvariant(), name);
            // Placed in a squad as well: a row that kept its squad after it lapsed must not show there either.
            await _f.DbAsync(async db =>
            {
                var row = await db.EventPlayers.FirstAsync(r => r.Id == id);
                row.Status = status;
                if (status is Api.Data.Entities.RosterStatus.Lapsed or Api.Data.Entities.RosterStatus.Declined) row.SquadId = squadId;
                return await db.SaveChangesAsync();
            });
        }

        foreach (HttpClient c in new[] { viper.Client, _owner.Client })
        {
            JsonElement tree = await (await c.GetAsync(P("units"))).JsonAsync();
            tree.GetProperty("unassignedPlayers").EnumerateArray().Select(p => p.GetProperty("name").GetString())
                .Should().Equal("Kai Lund");
            tree.GetProperty("platoons")[0].GetProperty("squads")[0].GetProperty("players").EnumerateArray()
                .Select(p => p.GetProperty("name").GetString()).Should().Equal("Dana Ruiz");
            foreach (string name in byStatus.Values) tree.ToString().Should().NotContain(name);
        }
    }

    // ── My assignment ────────────────────────────────────────────────────────

    [Fact]
    public async Task My_assignment_shows_my_own_row_only()
    {
        (Guid platoonId, Guid squadId) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        (Person viper, Guid viperRow) = await _f.NewPlayerAsync(_planId, "Dana Ruiz", "VIPER");
        (Person kai, _) = await _f.NewPlayerAsync(_planId, "Kai Lund");
        await _owner.Client.PutAsJsonAsync(P($"players/{viperRow}/squad"), new { squadId });

        JsonElement mine = await viper.Client.GetFromJsonAsync<JsonElement>(P("my-assignment"));
        mine.GetProperty("name").GetString().Should().Be("Dana Ruiz");
        mine.GetProperty("callsign").GetString().Should().Be("VIPER");
        mine.GetProperty("platoon").GetProperty("id").GetGuid().Should().Be(platoonId);
        mine.GetProperty("squad").GetProperty("name").GetString().Should().Be("1-1 Viper");
        mine.GetProperty("isAssigned").GetBoolean().Should().BeTrue();

        JsonElement kais = await kai.Client.GetFromJsonAsync<JsonElement>(P("my-assignment"));
        kais.GetProperty("name").GetString().Should().Be("Kai Lund");
        kais.GetProperty("isAssigned").GetBoolean().Should().BeFalse();
        kais.GetProperty("squad").ValueKind.Should().Be(JsonValueKind.Null);

        // The owner has no roster row: not found, not someone else's row.
        HttpResponseMessage res = await _owner.Client.GetAsync(P("my-assignment"));
        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await res.ReasonAsync()).Should().Be("notOnRoster");
    }

    // ── Squad change email ───────────────────────────────────────────────────

    [Fact]
    public async Task A_bound_player_gets_a_squad_change_email_and_an_unbound_one_does_not()
    {
        (Guid platoonId, Guid oldSquad) = await _f.AddUnitsAsync(_planId, "Old <b>Platoon</b>", "Old Squad");
        Guid newSquad = (await (await _owner.Client.PostAsJsonAsync(P($"platoons/{platoonId}/squads"), new { name = "New Squad" })).JsonAsync()).GetProperty("id").GetGuid();
        (Person bound, Guid boundRow) = await _f.NewPlayerAsync(_planId, "Account Player");
        Guid unboundRow = await _f.AddRosterRowAsync(_planId, "unbound@test.com", "No Account");
        await _f.DbAsync(db => db.EventPlayers.Where(p => p.Id == boundRow || p.Id == unboundRow)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.SquadId, oldSquad).SetProperty(p => p.PlatoonId, platoonId)));

        await _owner.Client.PutAsJsonAsync(P($"players/{unboundRow}/squad"), new { squadId = newSquad });
        await _owner.Client.PutAsJsonAsync(P($"players/{boundRow}/squad"), new { squadId = newSquad });

        var mail = await _f.Email.WaitForAsync(m => m.To == bound.Email && m.Subject.Contains("squad"));
        mail.Text.Should().Contain("From: Old Squad, Old <b>Platoon</b>").And.Contain("To: New Squad");
        mail.Html.Should().Contain("Old &lt;b&gt;Platoon&lt;/b&gt;").And.NotContain("<b>Platoon");
        _f.Email.Sent.Should().NotContain(m => m.To == "unbound@test.com");
    }

    // ── Cross-plan ids (IDOR) ────────────────────────────────────────────────

    [Fact]
    public async Task No_route_touches_a_unit_or_player_of_another_plan()
    {
        // BARON leads both plans: the check must be the plan in the route, not "is this person staff somewhere".
        HttpResponseMessage created = await _owner.Client.PostAsJsonAsync("api/plans", new { eventName = "OP: COLD STEEL", sideName = "Raven" });
        Guid planB = (await created.JsonAsync()).GetProperty("id").GetGuid();
        (Guid platoonB, Guid squadB) = await _f.AddUnitsAsync(planB, "B Platoon", "B Squad");
        Guid playerB = await _f.AddRosterRowAsync(planB, "b@test.com", "B Player");
        (Guid platoonA, Guid squadA) = await _f.AddUnitsAsync(_planId);
        Guid playerA = await _f.AddRosterRowAsync(_planId, "a@test.com", "A Player");

        async Task NotFound(Task<HttpResponseMessage> call) => (await call).StatusCode.Should().Be(HttpStatusCode.NotFound);

        await NotFound(_owner.Client.PostAsJsonAsync(P($"platoons/{platoonB}/squads"), new { name = "x" }));
        await NotFound(_owner.Client.PutAsJsonAsync(P($"players/{playerA}/squad"), new { squadId = squadB }));
        await NotFound(_owner.Client.PutAsJsonAsync(P($"players/{playerA}/platoon"), new { platoonId = platoonB }));
        await NotFound(_owner.Client.PutAsJsonAsync(P($"players/{playerB}/squad"), new { squadId = squadA }));
        await NotFound(_owner.Client.PutAsJsonAsync(P($"players/{playerB}/platoon"), new { platoonId = platoonA }));
        await NotFound(_owner.Client.PatchAsJsonAsync(P($"players/{playerB}/role"), new { role = "XO" }));
        await NotFound(_owner.Client.PostAsJsonAsync(P("players/bulk-assign"), new { playerIds = new[] { playerA }, destination = $"squad:{squadB}" }));
        await NotFound(_owner.Client.PostAsJsonAsync(P("players/bulk-assign"), new { playerIds = new[] { playerA, playerB }, destination = $"squad:{squadA}" }));

        (await _f.DbAsync(db => db.Squads.CountAsync(s => s.PlatoonId == platoonB))).Should().Be(1);
        (await _f.RowAsync(playerA)).Should().Match<Api.Data.Entities.EventPlayer>(p => p.SquadId == null && p.PlatoonId == null);
        (await _f.RowAsync(playerB)).Should().Match<Api.Data.Entities.EventPlayer>(p => p.SquadId == null && p.PlatoonId == null && p.Role == null);
    }
}
