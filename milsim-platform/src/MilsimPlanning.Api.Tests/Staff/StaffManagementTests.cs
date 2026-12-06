using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Staff;

/// <summary>
/// #1010, board S03: the staff table, removal, and handing the side over.
/// </summary>
public class StaffManagementTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private async Task<Person> CoLeaderAsync()
    {
        Person p = await _f.NewCoLeaderAsync(_planId);
        await _f.ConfirmEmailAsync(p.Client, p.Email);
        return p;
    }

    [Fact]
    public async Task The_table_shows_the_owner_first_then_co_leaders()
    {
        Person jo = await CoLeaderAsync();

        JsonElement view = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/staff");
        JsonElement rows = view.GetProperty("staff");

        rows.GetArrayLength().Should().Be(2);
        rows[0].GetProperty("role").GetString().Should().Be("owner", "S03 draws the owner at the top");
        rows[1].GetProperty("role").GetString().Should().Be("coLeader");
        rows[1].GetProperty("email").GetString().Should().Be(jo.Email);
    }

    [Fact]
    public async Task The_table_says_whether_each_address_is_confirmed()
    {
        /* S03 has a STATUS column reading "EMAIL CONFIRMED", and a line under the table: "A role
         * reaches Tracking only for a confirmed email." A leader needs to see who is not ready. */
        Person unconfirmed = await _f.NewCoLeaderAsync(_planId);   // deliberately not confirmed

        JsonElement view = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/staff");
        JsonElement row = view.GetProperty("staff").EnumerateArray()
            .First(r => r.GetProperty("email").GetString() == unconfirmed.Email);

        row.GetProperty("emailConfirmed").GetBoolean().Should().BeFalse();

        JsonElement ownerRow = view.GetProperty("staff").EnumerateArray()
            .First(r => r.GetProperty("role").GetString() == "owner");
        ownerRow.GetProperty("emailConfirmed").GetBoolean().Should().BeTrue("the control");
    }

    [Fact]
    public async Task A_co_leader_can_remove_a_co_leader()
    {
        Person jo = await CoLeaderAsync();
        Person other = await CoLeaderAsync();

        (await jo.Client.DeleteAsync($"api/plans/{_planId}/staff/{other.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        bool still = await _f.DbAsync(async db =>
            await db.FactionStaff.AnyAsync(s => s.FactionPlanId == _planId && s.AccountId == other.Id));
        still.Should().BeFalse();
    }

    [Fact]
    public async Task Nobody_can_remove_the_owner()
    {
        /* The one way a co-leader could strand a plan: a side with no owner has nobody who can
         * delete it or hand it on. S03 keeps both of those for the owner alone. */
        Person jo = await CoLeaderAsync();

        HttpResponseMessage byCoLeader = await jo.Client.DeleteAsync($"api/plans/{_planId}/staff/{_owner.Id}");
        byCoLeader.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await byCoLeader.Content.ReadAsStringAsync()).Should().Contain("cannotRemoveOwner");

        HttpResponseMessage byOwner = await _owner.Client.DeleteAsync($"api/plans/{_planId}/staff/{_owner.Id}");
        byOwner.StatusCode.Should().Be(HttpStatusCode.Conflict, "not even the owner, without transferring first");

        bool still = await _f.DbAsync(async db =>
            await db.FactionStaff.AnyAsync(s => s.FactionPlanId == _planId && s.Role == StaffRole.Owner));
        still.Should().BeTrue();
    }

    [Fact]
    public async Task Only_the_owner_can_hand_the_side_over()
    {
        Person jo = await CoLeaderAsync();

        // A co-leader cannot, which is the S03 row "Delete the plan, transfer ownership".
        (await jo.Client.PostAsync($"api/plans/{_planId}/staff/{jo.Id}/ownership", null))
            .StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);

        // The owner can: the positive control, so "refuses everybody" cannot pass.
        (await _owner.Client.PostAsync($"api/plans/{_planId}/staff/{jo.Id}/ownership", null))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Handing_the_side_over_swaps_both_roles_at_once()
    {
        /* There is a unique index allowing one owner per plan. Doing this in two saves would hit it
         * halfway and leave the side with two owners, or none. */
        Person jo = await CoLeaderAsync();

        (await _owner.Client.PostAsync($"api/plans/{_planId}/staff/{jo.Id}/ownership", null))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var roles = await _f.DbAsync(async db => await db.FactionStaff
            .Where(s => s.FactionPlanId == _planId)
            .Select(s => new { s.AccountId, s.Role })
            .ToListAsync());

        roles.Single(r => r.AccountId == jo.Id).Role.Should().Be(StaffRole.Owner);
        roles.Single(r => r.AccountId == _owner.Id).Role.Should().Be(StaffRole.CoLeader,
            "the old owner stays on the side as a co-leader, rather than being dropped");
        roles.Count(r => r.Role == StaffRole.Owner).Should().Be(1);
    }

    [Fact]
    public async Task You_cannot_hand_the_side_to_somebody_who_does_not_lead_it()
    {
        Person stranger = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(stranger.Client, stranger.Email);

        HttpResponseMessage res = await _owner.Client.PostAsync(
            $"api/plans/{_planId}/staff/{stranger.Id}/ownership", null);

        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await res.Content.ReadAsStringAsync()).Should().Contain("noSuchStaff");
    }

    [Fact]
    public async Task A_player_cannot_read_the_staff_table()
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId, name: "Player");

        (await player.Client.GetAsync($"api/plans/{_planId}/staff"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "S03 is a staff screen");
    }
}
