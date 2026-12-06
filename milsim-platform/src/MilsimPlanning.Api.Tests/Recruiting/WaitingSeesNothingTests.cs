using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Recruiting;

/// <summary>
/// #1003: "People on the imported list get in at once; others wait and SEE NOTHING OF THE PLAN
/// until approved."
///
/// <para>A roster row is what grants access. A link join makes one straight away, so without this
/// the person waiting for approval can already read the briefing, the roster and the units. The
/// approval would decide nothing.</para>
/// </summary>
public class WaitingSeesNothingTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true);
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private async Task<Person> JoinedWithStatusAsync(RosterStatus status)
    {
        Person p = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(p.Client, p.Email, _planId);
        await _f.AddRosterRowAsync(_planId, p.Email, "Joiner", accountId: p.Id);
        await _f.DbAsync(async db =>
        {
            EventPlayer row = await db.EventPlayers
                .FirstAsync(r => r.FactionPlanId == _planId && r.Email == p.Email);
            row.Status = status;
            return await db.SaveChangesAsync();
        });
        return p;
    }

    /// <summary>The routes a player may normally read. None may answer for somebody still waiting.</summary>
    private static readonly string[] PlanRoutes =
    [
        "", "/announcements", "/info-sections", "/units", "/my-assignment", "/map-resources",
    ];

    [Fact]
    public async Task Somebody_waiting_for_approval_sees_nothing_of_the_plan()
    {
        Person waiting = await JoinedWithStatusAsync(RosterStatus.WaitingForApproval);

        var reached = new List<string>();
        foreach (string route in PlanRoutes)
        {
            HttpResponseMessage res = await waiting.Client.GetAsync($"api/plans/{_planId}{route}");
            if (res.IsSuccessStatusCode) reached.Add($"{route} -> {(int)res.StatusCode}");
        }

        reached.Should().BeEmpty("approval decides nothing if they can already read the plan");
    }

    [Fact]
    public async Task Somebody_on_the_waitlist_sees_nothing_either()
    {
        Person waitlisted = await JoinedWithStatusAsync(RosterStatus.Waitlisted);

        var reached = new List<string>();
        foreach (string route in PlanRoutes)
        {
            HttpResponseMessage res = await waitlisted.Client.GetAsync($"api/plans/{_planId}{route}");
            if (res.IsSuccessStatusCode) reached.Add($"{route} -> {(int)res.StatusCode}");
        }

        reached.Should().BeEmpty("they have no place on the side yet");
    }

    [Fact]
    public async Task Somebody_who_lapsed_sees_nothing()
    {
        Person lapsed = await JoinedWithStatusAsync(RosterStatus.Lapsed);
        HttpResponseMessage res = await lapsed.Client.GetAsync($"api/plans/{_planId}");
        res.IsSuccessStatusCode.Should().BeFalse("they turned the place down, or it ran out");
    }

    [Fact]
    public async Task Somebody_on_the_side_sees_the_plan()
    {
        /* THE CONTROL. Without it, refusing everybody passes every test above and the product is
         * simply broken: no player could read the plan they are on. */
        Person member = await JoinedWithStatusAsync(RosterStatus.OnTheSide);

        var refused = new List<string>();
        foreach (string route in PlanRoutes)
        {
            HttpResponseMessage res = await member.Client.GetAsync($"api/plans/{_planId}{route}");
            if (!res.IsSuccessStatusCode) refused.Add($"{route} -> {(int)res.StatusCode}");
        }

        refused.Should().BeEmpty("a player on the side reads the plan they are on");
    }

    [Fact]
    public async Task Approving_them_is_what_opens_the_plan()
    {
        // The whole point of the criterion: approval is the moment it changes.
        Person waiting = await JoinedWithStatusAsync(RosterStatus.WaitingForApproval);
        (await waiting.Client.GetAsync($"api/plans/{_planId}")).IsSuccessStatusCode.Should().BeFalse();

        EventPlayer row = await _f.DbAsync(async db => await db.EventPlayers.AsNoTracking()
            .FirstAsync(r => r.FactionPlanId == _planId && r.Email == waiting.Email));
        (await _owner.Client.PostAsync($"api/plans/{_planId}/recruiting/approvals/{row.Id}", null))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await waiting.Client.GetAsync($"api/plans/{_planId}")).IsSuccessStatusCode
            .Should().BeTrue("approval is what lets them in");
    }
}
