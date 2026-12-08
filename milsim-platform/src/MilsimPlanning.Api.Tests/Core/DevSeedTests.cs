using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>The Development seed runs on every start, so it must add the README fixture once and only once.</summary>
public class DevSeedTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    [Fact]
    public async Task Seeding_twice_gives_one_Raven_with_units_and_roster()
    {
        for (int i = 0; i < 2; i++)
        {
            using IServiceScope scope = _f.Services.CreateScope();
            await DevSeed.SeedAsync(scope.ServiceProvider);
        }

        (await _f.DbAsync(db => db.FactionPlans.CountAsync(p => p.Id == DevSeed.RavenPlan))).Should().Be(1);
        (await _f.DbAsync(db => db.Platoons.CountAsync(p => p.FactionPlanId == DevSeed.RavenPlan))).Should().Be(2);
        (await _f.DbAsync(db => db.Squads.CountAsync(s => s.Platoon.FactionPlanId == DevSeed.RavenPlan))).Should().Be(3);
        var roster = await _f.DbAsync(db => db.EventPlayers.Where(p => p.FactionPlanId == DevSeed.RavenPlan).ToListAsync());
        roster.Should().HaveCount(12);
        roster.Single(p => p.Callsign == "KNOX").UnitRole.Should().Be(UnitRole.PlatoonLeader);
        roster.Single(p => p.Callsign == "VIPER").Should().Match<EventPlayer>(p => p.UnitRole == UnitRole.SquadLeader && p.SquadId != null);
        roster.Single(p => p.Callsign == "BARON").AccountId.Should().Be(DevSeed.Baron);
        // SHADE is the plain player the player boards are shot as (#1047): a place, no unit role, no staff role.
        roster.Single(p => p.Callsign == "SHADE").Should().Match<EventPlayer>(p =>
            p.AccountId == DevSeed.Shade && p.UnitRole == UnitRole.Player && p.Status == RosterStatus.OnTheSide);
        (await _f.DbAsync(db => db.FactionStaff.CountAsync(s => s.AccountId == DevSeed.Shade))).Should().Be(0);
    }
}
