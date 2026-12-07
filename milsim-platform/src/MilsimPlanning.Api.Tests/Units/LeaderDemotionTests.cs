using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Plans;

namespace MilsimPlanning.Api.Tests.Units;

/// <summary>
/// #1257: leader access comes from UnitRole, so deleting a unit used to leave its leader with
/// leader access and no unit. The leaders-only read used here is the plan overview (a plain
/// player gets 403, a unit leader 200), the same read A_plain_player_cannot_see_the_overview pins.
/// Every test has a CONTROL: a leader of a unit that is NOT deleted keeps the role and the read.
/// </summary>
public class LeaderDemotionTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private HttpClient _bot = null!;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
        _bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "write"));
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private string P(string path) => $"api/plans/{_planId}/{path}";

    private async Task<HttpStatusCode> OverviewAsync(Person p) => (await p.Client.GetAsync(P("overview"))).StatusCode;

    /// <summary>A bound leader placed in a squad (and its platoon).</summary>
    private async Task<(Person Who, Guid Row)> LeaderInAsync(Guid platoonId, Guid? squadId, UnitRole role, string name)
    {
        (Person who, Guid row) = await _f.NewPlayerAsync(_planId, name: name, unit: role);
        await _f.DbAsync(async db =>
        {
            EventPlayer r = await db.EventPlayers.SingleAsync(p => p.Id == row);
            r.PlatoonId = platoonId;
            r.SquadId = squadId;
            return await db.SaveChangesAsync();
        });
        return (who, row);
    }

    [Fact]
    public async Task Deleting_a_squad_on_the_web_sets_its_leader_back_to_player()
    {
        (Guid platoon, Guid doomed) = await _f.AddUnitsAsync(_planId, "1st Platoon", "Doomed Squad");
        (Guid _, Guid kept) = await _f.DbAsync(async db =>
        {
            var s = new Squad { PlatoonId = platoon, Name = "Kept Squad", Order = 2 };
            db.Squads.Add(s);
            await db.SaveChangesAsync();
            return (platoon, s.Id);
        });
        (Person gone, Guid goneRow) = await LeaderInAsync(platoon, doomed, UnitRole.SquadLeader, "Gone Leader");
        (Person stays, Guid staysRow) = await LeaderInAsync(platoon, kept, UnitRole.SquadLeader, "Staying Leader");
        (await OverviewAsync(gone)).Should().Be(HttpStatusCode.OK, "before the delete a squad leader reads it");

        (await _owner.Client.DeleteAsync(P($"squads/{doomed}"))).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await _f.RowAsync(goneRow)).UnitRole.Should().Be(UnitRole.Player);
        (await OverviewAsync(gone)).Should().Be(HttpStatusCode.Forbidden, "no unit, no leader access");
        // The control: the leader of the squad that was NOT deleted keeps the role and the read.
        (await _f.RowAsync(staysRow)).UnitRole.Should().Be(UnitRole.SquadLeader);
        (await OverviewAsync(stays)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Deleting_a_platoon_on_the_web_demotes_its_platoon_and_squad_leaders_only()
    {
        (Guid doomedP, Guid doomedS) = await _f.AddUnitsAsync(_planId, "Doomed Platoon", "Doomed Squad");
        (Guid keptP, Guid keptS) = await _f.AddUnitsAsync(_planId, "Kept Platoon", "Kept Squad");
        (Person pl, Guid plRow) = await LeaderInAsync(doomedP, null, UnitRole.PlatoonLeader, "Doomed PL");
        (Person sl, Guid slRow) = await LeaderInAsync(doomedP, doomedS, UnitRole.SquadLeader, "Doomed SL");
        (Person keepPl, Guid keepPlRow) = await LeaderInAsync(keptP, null, UnitRole.PlatoonLeader, "Kept PL");

        (await _owner.Client.DeleteAsync(P($"platoons/{doomedP}"))).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await _f.RowAsync(plRow)).UnitRole.Should().Be(UnitRole.Player);
        (await _f.RowAsync(slRow)).UnitRole.Should().Be(UnitRole.Player);
        (await OverviewAsync(pl)).Should().Be(HttpStatusCode.Forbidden);
        (await OverviewAsync(sl)).Should().Be(HttpStatusCode.Forbidden);
        (await _f.RowAsync(keepPlRow)).UnitRole.Should().Be(UnitRole.PlatoonLeader);
        (await OverviewAsync(keepPl)).Should().Be(HttpStatusCode.OK, "control: another platoon's leader");
        _ = keptS;
    }

    [Fact]
    public async Task A_platoon_leader_in_a_deleted_squad_keeps_the_role_because_the_platoon_stays()
    {
        (Guid platoon, Guid squad) = await _f.AddUnitsAsync(_planId);
        (Person pl, Guid row) = await LeaderInAsync(platoon, squad, UnitRole.PlatoonLeader, "PL in a squad");

        await _owner.Client.DeleteAsync(P($"squads/{squad}"));

        (await _f.RowAsync(row)).UnitRole.Should().Be(UnitRole.PlatoonLeader);
        (await OverviewAsync(pl)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Set_units_names_the_leader_who_loses_access_and_changes_nothing_until_confirmed()
    {
        (Guid keepP, Guid keepS) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        (Guid dropP, Guid dropS) = await _f.AddUnitsAsync(_planId, "Doomed Platoon", "Doomed Squad");
        (Person gone, Guid goneRow) = await LeaderInAsync(dropP, dropS, UnitRole.SquadLeader, "Dana Ruiz");
        (Person stays, Guid staysRow) = await LeaderInAsync(keepP, keepS, UnitRole.SquadLeader, "Lee Moss");
        var args = new
        {
            planId = _planId,
            platoons = new object[] { new { id = keepP, name = "1st Platoon", squads = new object[] { new { id = keepS, name = "1-1 Viper" } } } },
        };

        (JsonElement preview, bool err) = await McpCreatePlanTests.CallAsync(_bot, "set_units", args);
        err.Should().BeFalse(preview.ToString());
        preview.GetProperty("status").GetString().Should().Be("needsConfirm");
        preview.GetProperty("changed").GetBoolean().Should().BeFalse();
        string named = preview.GetProperty("leadersLosingAccess").GetRawText();
        named.Should().Contain("Dana Ruiz").And.Contain("Doomed Squad").And.NotContain("Lee Moss", "the kept leader is not named");
        named.Should().NotContain("@", "no email in the preview");
        (await _f.DbAsync(db => db.Platoons.AnyAsync(p => p.Id == dropP))).Should().BeTrue("the preview deleted nothing");
        (await _f.RowAsync(goneRow)).UnitRole.Should().Be(UnitRole.SquadLeader);
        (await OverviewAsync(gone)).Should().Be(HttpStatusCode.OK, "still a leader until confirmed");

        string token = preview.GetProperty("confirmToken").GetString()!;
        (JsonElement done, bool doneErr) = await McpCreatePlanTests.CallAsync(_bot, "set_units",
            new { args.planId, args.platoons, confirmToken = token });
        doneErr.Should().BeFalse(done.ToString());

        (await _f.DbAsync(db => db.Platoons.AnyAsync(p => p.Id == dropP))).Should().BeFalse();
        (await _f.RowAsync(goneRow)).UnitRole.Should().Be(UnitRole.Player);
        (await OverviewAsync(gone)).Should().Be(HttpStatusCode.Forbidden);
        (await _f.RowAsync(staysRow)).UnitRole.Should().Be(UnitRole.SquadLeader);
        (await OverviewAsync(stays)).Should().Be(HttpStatusCode.OK, "control: the other leader keeps access");
    }

    [Fact]
    public async Task A_confirm_token_for_one_list_does_not_confirm_another()
    {
        (Guid keepP, _) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        (Guid dropP, Guid dropS) = await _f.AddUnitsAsync(_planId, "Doomed Platoon", "Doomed Squad");
        await LeaderInAsync(dropP, dropS, UnitRole.SquadLeader, "Dana Ruiz");
        (JsonElement preview, _) = await McpCreatePlanTests.CallAsync(_bot, "set_units",
            new { planId = _planId, platoons = new object[] { new { id = keepP, name = "1st Platoon" } } });
        string token = preview.GetProperty("confirmToken").GetString()!;

        // A different list (renames the platoon): the token must be refused and nothing deleted.
        (JsonElement refused, bool err) = await McpCreatePlanTests.CallAsync(_bot, "set_units",
            new { planId = _planId, platoons = new object[] { new { id = keepP, name = "Other name" } }, confirmToken = token });
        err.Should().BeTrue();
        refused.GetProperty("reason").GetString().Should().Be("confirmMismatch");
        (await _f.DbAsync(db => db.Platoons.AnyAsync(p => p.Id == dropP))).Should().BeTrue();
    }
}
