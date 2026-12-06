using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Plans;

/// <summary>
/// #994, board C02: your side, the co-leaders, and OPFOR as a name.
/// </summary>
public class PlanSideFactsTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        _owner = await _f.PersonAsync();
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private Task<HttpResponseMessage> CreateAsync(object body) =>
        _owner.Client.PostAsJsonAsync("api/plans", body);

    private static object Side(object? extra = null) => new
    {
        eventName = "OP: KESTREL RIDGE",
        sideName = "Task Force Raven",
        shortName = "Raven",
        sideColor = "#2EC4B6",
        cap = 200,
    };

    [Fact]
    public async Task The_side_is_stored_with_its_name_short_name_color_and_cap()
    {
        HttpResponseMessage res = await CreateAsync(Side());
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        Guid planId = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        FactionPlan plan = await _f.DbAsync(async db =>
            await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId));

        plan.SideName.Should().Be("Task Force Raven");
        plan.ShortName.Should().Be("Raven");
        plan.SideColor.Should().Be("#2EC4B6");
        plan.Cap.Should().Be(200);
    }

    [Fact]
    public async Task The_opposing_side_is_called_OPFOR_unless_it_is_renamed()
    {
        HttpResponseMessage res = await CreateAsync(Side());
        Guid planId = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        FactionPlan plan = await _f.DbAsync(async db =>
            await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId));
        plan.OpforName.Should().Be("OPFOR", "C02 names the opposing side OPFOR everywhere");
    }

    [Fact]
    public async Task The_OPFOR_facts_are_stored()
    {
        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven",
            opforName = "Red Cell", opforColor = "#E0A040", opforSize = 200,
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        Guid planId = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        FactionPlan plan = await _f.DbAsync(async db =>
            await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId));

        plan.OpforName.Should().Be("Red Cell");
        plan.OpforColor.Should().Be("#E0A040");
        plan.OpforSize.Should().Be(200, "C02 calls this 'For your briefing only'");
    }

    [Fact]
    public async Task Every_OPFOR_fact_is_optional()
    {
        // C02 marks the whole OPFOR card OPTIONAL. A leader who does not know yet still gets a plan.
        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven",
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        Guid planId = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        FactionPlan plan = await _f.DbAsync(async db =>
            await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId));

        plan.OpforColor.Should().BeNull();
        plan.OpforSize.Should().BeNull();
        plan.OpforLeaderEmail.Should().BeNull();
    }

    [Fact]
    public async Task The_OPFOR_leader_address_is_kept_and_never_blocks()
    {
        /* The board: "Invite the OPFOR leader to plan with BLUFOR too (plans stay private)". It is
         * a referral, not access. Nothing is sent yet, and the plan is made either way. */
        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven",
            opforLeaderEmail = "Their.Leader@Example.COM",
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        Guid planId = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        FactionPlan plan = await _f.DbAsync(async db =>
            await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId));

        plan.OpforLeaderEmail.Should().Be("their.leader@example.com", "addresses are stored lowercase");

        // And they are NOT on the side. A referral is not a co-leader.
        int staff = await _f.DbAsync(async db => await db.FactionStaff.CountAsync(s => s.FactionPlanId == planId));
        staff.Should().Be(1, "only the owner");
    }

    [Fact]
    public async Task A_bad_OPFOR_color_is_refused_and_names_itself()
    {
        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven", opforColor = "orange",
        });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("badOpforColor");
    }

    [Fact]
    public async Task Co_leader_addresses_become_invitations()
    {
        // C02 collects them while the leader is thinking about it. #1010 sends them.
        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven",
            coLeaderEmails = new[] { "jo.park@example.com", "sam.reed@example.com" },
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        res.Headers.GetValues("X-CoLeaders-Invited").First().Should().Be("2");

        Guid planId = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var invited = await _f.DbAsync(async db => await db.StaffInvites
            .Where(i => i.FactionPlanId == planId).Select(i => i.Email).ToListAsync());

        invited.Should().BeEquivalentTo(["jo.park@example.com", "sam.reed@example.com"]);
    }

    [Fact]
    public async Task A_bad_co_leader_address_does_not_lose_the_plan()
    {
        /* The plan is already made and already theirs. A typed address that is refused must not
         * take it away, so each invitation is tried on its own. */
        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven",
            coLeaderEmails = new[] { "not-an-address", "jo.park@example.com" },
        });

        res.StatusCode.Should().Be(HttpStatusCode.Created);
        res.Headers.GetValues("X-CoLeaders-Invited").First().Should().Be("1", "one of the two was usable");

        Guid planId = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var invited = await _f.DbAsync(async db => await db.StaffInvites
            .Where(i => i.FactionPlanId == planId).Select(i => i.Email).ToListAsync());
        invited.Should().BeEquivalentTo(["jo.park@example.com"]);
    }

    [Fact]
    public async Task A_pasted_list_cannot_turn_one_submit_into_a_hundred_emails()
    {
        string[] many = Enumerable.Range(1, 25).Select(i => $"person{i}@example.com").ToArray();

        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven", coLeaderEmails = many,
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        Guid planId = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        int invites = await _f.DbAsync(async db =>
            await db.StaffInvites.CountAsync(i => i.FactionPlanId == planId));

        invites.Should().Be(10, "the ceiling on one create");
    }

    [Fact]
    public async Task A_short_name_over_its_limit_names_itself()
    {
        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven",
            shortName = new string('x', 33),
        });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("shortNameTooLong");
    }
}
