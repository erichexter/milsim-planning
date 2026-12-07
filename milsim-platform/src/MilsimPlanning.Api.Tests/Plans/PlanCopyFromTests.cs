using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Plans;

/// <summary>
/// Copy from a past plan (C06, #1039): units, briefing and radio nets come over; players never do;
/// the copier owns the new plan; nobody copies a plan they do not lead.
/// </summary>
public class PlanCopyFromTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _baron = null!;
    private Guid _source;
    private Guid _sourceSquad;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_baron, _source) = await _f.NewPlanAsync();
        (Guid platoon, _sourceSquad) = await _f.AddUnitsAsync(_source, "1st Platoon", "1-1 Viper");

        // A briefing, two nets (one on a squad) and a marshal net, through the API.
        await _f.DbAsync(async db =>
        {
            db.InfoSections.Add(new InfoSection { FactionPlanId = _source, Title = "SOP", BodyMarkdown = "Eye pro on.", Order = 1 });
            db.InfoSections.Add(new InfoSection { FactionPlanId = _source, Title = "What to bring", BodyMarkdown = "Water.", Order = 2 });
            return await db.SaveChangesAsync();
        });
        (await _baron.Client.PostAsJsonAsync($"api/plans/{_source}/radio/nets", new { name = "Command", primaryChannel = "GMRS20" })).EnsureSuccessStatusCode();
        (await _baron.Client.PostAsJsonAsync($"api/plans/{_source}/radio/nets", new { name = "Viper", squadId = _sourceSquad, primaryChannel = "FRS8" })).EnsureSuccessStatusCode();
        (await _baron.Client.PutAsJsonAsync($"api/plans/{_source}/radio/settings", new { region = "US", marshalChannel = "MURS1" })).EnsureSuccessStatusCode();

        // People on the source: a player in the squad, a place to claim, and a change request.
        (Person viper, Guid row) = await _f.NewPlayerAsync(_source, "Dana Ruiz", "VIPER");
        await _f.DbAsync(db => db.EventPlayers.Where(p => p.Id == row).ExecuteUpdateAsync(x => x.SetProperty(p => p.SquadId, _sourceSquad).SetProperty(p => p.PlatoonId, platoon)));
        await _f.AddRosterRowAsync(_source, "pasted@example.com", "Pasted");
        (await viper.Client.PostAsJsonAsync($"api/plans/{_source}/change-requests", new { note = "Move me" })).EnsureSuccessStatusCode();
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private static async Task<Guid> NewPlanAsync(HttpClient c, string eventName = "OP: KESTREL RIDGE")
    {
        HttpResponseMessage res = await c.PostAsJsonAsync("api/plans", new { eventName, sideName = "Task Force Raven" });
        res.EnsureSuccessStatusCode();
        return (await res.JsonAsync()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Units_briefing_and_nets_come_over_and_no_player_does()
    {
        Guid target = await NewPlanAsync(_baron.Client);
        HttpResponseMessage res = await _baron.Client.PostAsJsonAsync($"api/plans/{target}/copy-from",
            new { sourcePlanId = _source, units = true, briefing = true, radioNets = true });
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        JsonElement result = await res.JsonAsync();
        result.GetProperty("platoons").GetInt32().Should().Be(1);
        result.GetProperty("squads").GetInt32().Should().Be(1);
        result.GetProperty("sections").GetInt32().Should().Be(2);
        result.GetProperty("nets").GetInt32().Should().Be(2);

        // The units, the briefing and the nets are the target's own rows, with the names copied.
        var squad = await _f.DbAsync(db => db.Squads.Include(s => s.Platoon).SingleAsync(s => s.Platoon.FactionPlanId == target));
        squad.Name.Should().Be("1-1 Viper");
        squad.Id.Should().NotBe(_sourceSquad);
        (await _f.DbAsync(db => db.InfoSections.Where(s => s.FactionPlanId == target).OrderBy(s => s.Order).Select(s => s.Title).ToListAsync()))
            .Should().Equal("SOP", "What to bring");
        var nets = await _f.DbAsync(db => db.RadioNets.Where(n => n.FactionPlanId == target).ToListAsync());
        nets.Single(n => n.Name == "Viper").SquadId.Should().Be(squad.Id, "the net follows its squad into the copy");
        nets.Single(n => n.Name == "Command").SquadId.Should().BeNull();
        FactionPlan copy = await _f.DbAsync(db => db.FactionPlans.AsNoTracking().SingleAsync(p => p.Id == target));
        copy.MarshalChannel.Should().BeNull("the marshal net belongs to the event, not the side");

        // No people: no roster rows, no places to claim, no change requests.
        (await _f.DbAsync(db => db.EventPlayers.CountAsync(p => p.FactionPlanId == target))).Should().Be(0);
        (await _f.DbAsync(db => db.RosterChangeRequests.CountAsync(r => r.FactionPlanId == target))).Should().Be(0);
        // The control: the source really had people, so 0 above is a real result.
        (await _f.DbAsync(db => db.EventPlayers.CountAsync(p => p.FactionPlanId == _source))).Should().Be(2);

        // The copier owns the copy, and nobody else came with it.
        var staff = await _f.DbAsync(db => db.FactionStaff.Where(s => s.FactionPlanId == target).ToListAsync());
        staff.Should().ContainSingle().Which.AccountId.Should().Be(_baron.Id);
        staff[0].Role.Should().Be(StaffRole.Owner);

        (await _f.DbAsync(db => db.PlanActivities.AnyAsync(a => a.FactionPlanId == target && a.Action == "plan.copiedFrom"))).Should().BeTrue();
    }

    [Fact]
    public async Task A_co_leader_of_the_source_copies_into_a_plan_they_own()
    {
        Person atlas = await _f.NewCoLeaderAsync(_source);
        Guid target = await NewPlanAsync(atlas.Client);
        (await atlas.Client.PostAsJsonAsync($"api/plans/{target}/copy-from", new { sourcePlanId = _source, units = true, briefing = false, radioNets = false }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var staff = await _f.DbAsync(db => db.FactionStaff.Where(s => s.FactionPlanId == target).ToListAsync());
        staff.Should().ContainSingle().Which.AccountId.Should().Be(atlas.Id, "the copier owns the copy, not the source's owner");
    }

    [Fact]
    public async Task Nobody_copies_a_plan_they_do_not_lead_or_into_one_they_do_not_lead()
    {
        Person stranger = await _f.PersonAsync();
        Guid theirs = await NewPlanAsync(stranger.Client);
        HttpResponseMessage steal = await stranger.Client.PostAsJsonAsync($"api/plans/{theirs}/copy-from",
            new { sourcePlanId = _source, units = true, briefing = true, radioNets = true });
        steal.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _f.DbAsync(db => db.Platoons.CountAsync(p => p.FactionPlanId == theirs))).Should().Be(0);

        (Person player, _) = await _f.NewPlayerAsync(_source, "Rifleman");
        Guid playersOwn = await NewPlanAsync(player.Client);
        HttpResponseMessage asPlayer = await player.Client.PostAsJsonAsync($"api/plans/{playersOwn}/copy-from",
            new { sourcePlanId = _source, units = true, briefing = false, radioNets = false });
        asPlayer.StatusCode.Should().Be(HttpStatusCode.Forbidden, "playing on a side is not leading it");

        HttpResponseMessage intoTheirs = await _baron.Client.PostAsJsonAsync($"api/plans/{theirs}/copy-from",
            new { sourcePlanId = _source, units = true, briefing = false, radioNets = false });
        intoTheirs.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // The list offers only plans the caller leads.
        JsonElement mine = await stranger.Client.GetFromJsonAsync<JsonElement>("api/plans/copy-sources");
        mine.EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).Should().Equal(theirs);
    }

    [Fact]
    public async Task The_list_shows_what_each_part_would_bring_and_a_second_copy_of_units_is_refused()
    {
        Guid target = await NewPlanAsync(_baron.Client);
        JsonElement sources = await _baron.Client.GetFromJsonAsync<JsonElement>($"api/plans/copy-sources?exclude={target}");
        JsonElement src = sources.EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == _source);
        src.GetProperty("players").GetInt32().Should().Be(2);
        src.GetProperty("platoons").GetInt32().Should().Be(1);
        src.GetProperty("squads").GetInt32().Should().Be(1);
        src.GetProperty("sections").GetInt32().Should().Be(2);
        src.GetProperty("nets").GetInt32().Should().Be(2);
        sources.EnumerateArray().Should().NotContain(p => p.GetProperty("id").GetGuid() == target);

        object units = new { sourcePlanId = _source, units = true, briefing = false, radioNets = false };
        (await _baron.Client.PostAsJsonAsync($"api/plans/{target}/copy-from", units)).StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage again = await _baron.Client.PostAsJsonAsync($"api/plans/{target}/copy-from", units);
        again.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await again.ReasonAsync()).Should().Be("unitsExist");

        HttpResponseMessage nothing = await _baron.Client.PostAsJsonAsync($"api/plans/{target}/copy-from",
            new { sourcePlanId = _source, units = false, briefing = false, radioNets = false });
        (await nothing.ReasonAsync()).Should().Be("nothingChosen");
    }
}
