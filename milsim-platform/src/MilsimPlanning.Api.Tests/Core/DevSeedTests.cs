using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Recruiting;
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
        /* Not the factory's default day: the seed must read THIS clock, the app's TimeProvider (#1388).
         * A seed that read the wall clock would give other dates, and the check below would fail. */
        _f.Clock.SetUtcNow(new DateTimeOffset(2031, 7, 4, 15, 0, 0, TimeSpan.Zero));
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

        FactionPlan raven = await _f.DbAsync(db => db.FactionPlans.SingleAsync(p => p.Id == DevSeed.RavenPlan));
        FactionPlan coldSteel = await _f.DbAsync(db => db.FactionPlans.SingleAsync(p => p.Id == DevSeed.ColdSteelPlan));
        raven.StartsOn.Should().Be(new DateOnly(2031, 7, 13), "nine days after Jul 4 on the app's clock");
        raven.EndsOn.Should().Be(new DateOnly(2031, 7, 14));
        coldSteel.StartsOn.Should().Be(new DateOnly(2031, 9, 21), "70 days after KESTREL RIDGE");
        coldSteel.EndsOn.Should().Be(new DateOnly(2031, 9, 22));
        JoinLinkIsOpenFor(raven, _f.Clock.GetUtcNow(), TimeSpan.FromDays(6)).Should().BeTrue();
    }

    /// <summary>
    /// THE GUARD (#1388). The seed once said Dec 12-13, 2026. The join link closed on Dec 10, and on Dec 13
    /// the e2e join-page tests failed as a layout failure ("join-form-fields" not found). Here the same
    /// fault fails by name: at each of these clocks, the seeded event's join link is open now and is still
    /// open six days later. Two of the clocks sit either side of midnight in Chicago, and one is the
    /// evening of Dec 12 in Chicago but already Dec 13 in UTC, so a "today" taken in UTC shows here.
    /// </summary>
    [Theory]
    [InlineData("2026-12-13T05:30:00Z")] // Dec 12, 23:30 in Chicago; already Dec 13 in UTC
    [InlineData("2026-12-13T06:30:00Z")] // Dec 13, 00:30 in Chicago
    [InlineData("2026-12-13T18:00:00Z")] // the day the fixed dates failed
    [InlineData("2027-03-14T08:30:00Z")] // the spring clock change in Chicago
    [InlineData("2031-11-02T07:30:00Z")] // the autumn clock change in Chicago
    public void Seeded_join_link_is_open_now_and_for_six_more_days(string at)
    {
        DateTimeOffset now = DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture);
        var dates = DevSeed.SeedDates(now);
        var raven = new FactionPlan
        {
            EventName = "OP: KESTREL RIDGE", SideName = "Task Force Raven", StartsOn = dates.RavenStart, EndsOn = dates.RavenEnd,
            TimeZone = DevSeed.SeedTimeZone, Status = PlanStatus.Recruiting,
        };

        TimeZoneInfo chicago = TimeZoneInfo.FindSystemTimeZoneById(DevSeed.SeedTimeZone);
        DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, chicago).DateTime);
        dates.RavenStart.Should().BeAfter(today, "the seeded event is in the future");
        dates.RavenStart.Should().Be(today.AddDays(DevSeed.RavenStartsInDays), "today is the day in Chicago, not in UTC");
        dates.ColdSteelStart.Should().BeAfter(dates.RavenEnd, "COLD STEEL comes after KESTREL RIDGE");
        JoinLinkIsOpenFor(raven, now, TimeSpan.FromDays(6)).Should().BeTrue(
            $"at {at} the seeded join link must be open now and six days later (start {dates.RavenStart})");
    }

    /// <summary>Opens the link the way POST recruiting/link does, then asks the real rule at now and at now + span.</summary>
    private static bool JoinLinkIsOpenFor(FactionPlan plan, DateTimeOffset now, TimeSpan span)
    {
        plan.JoinSlug = "guard";
        plan.JoinLinkClosesAt = RecruitingService.DefaultCloseFor(plan);
        return RecruitingService.IsLinkOpen(plan, now) && RecruitingService.IsLinkOpen(plan, now + span);
    }
}
