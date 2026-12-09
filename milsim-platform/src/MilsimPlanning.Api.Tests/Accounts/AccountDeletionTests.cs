using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Accounts;

/// <summary>
/// Deleting a BLUFOR account (#1012, board S01). The board's rule: a side with a co-leader is handed to
/// the senior co-leader; a side with none is deleted.
///
/// Every test goes through HTTP, the way the Settings page does. Each outcome is read back from the
/// database, so a delete that matched nothing cannot pass for the wrong reason.
/// </summary>
public class AccountDeletionTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private Task<int> OwnerCountAsync(Guid planId, Guid accountId) =>
        _f.DbAsync(db => db.FactionStaff.CountAsync(s => s.FactionPlanId == planId && s.AccountId == accountId && s.Role == StaffRole.Owner));

    [Fact]
    public async Task A_side_with_a_co_leader_is_handed_to_the_co_leader()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        Person coLeader = await _f.NewCoLeaderAsync(planId);

        // A control: the co-leader is not the owner before the account is deleted.
        (await OwnerCountAsync(planId, coLeader.Id)).Should().Be(0);

        (await owner.Client.DeleteAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // The side still exists, and its one owner is now the former co-leader.
        (await _f.DbAsync(db => db.FactionPlans.AnyAsync(p => p.Id == planId))).Should().BeTrue();
        (await OwnerCountAsync(planId, coLeader.Id)).Should().Be(1);
        (await _f.DbAsync(db => db.FactionStaff.AnyAsync(s => s.FactionPlanId == planId && s.AccountId == owner.Id)))
            .Should().BeFalse("the departed owner holds no row on the side any more");
        (await _f.DbAsync(db => db.FactionStaff.CountAsync(s => s.FactionPlanId == planId && s.Role == StaffRole.Owner)))
            .Should().Be(1, "a side has exactly one owner");
    }

    [Fact]
    public async Task A_side_with_no_co_leader_is_deleted_with_the_account()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        // A roster row, a unit and a briefing section, so the cascade is exercised, not an empty plan.
        await _f.AddRosterRowAsync(planId, "player@example.com", "Rostered");
        await _f.AddUnitsAsync(planId);

        (await owner.Client.DeleteAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await _f.DbAsync(db => db.FactionPlans.AnyAsync(p => p.Id == planId)))
            .Should().BeFalse("no co-leader can take the side, so it goes with the account");
        (await _f.DbAsync(db => db.EventPlayers.AnyAsync(p => p.FactionPlanId == planId)))
            .Should().BeFalse("the roster is deleted with the side");
        (await _f.DbAsync(db => db.FactionStaff.AnyAsync(s => s.FactionPlanId == planId)))
            .Should().BeFalse("the staff rows are deleted with the side");
    }

    [Fact]
    public async Task Deleting_the_account_removes_the_account_row_and_steps_down_as_a_co_leader()
    {
        // This account LEADS nothing it owns; it only co-leads somebody else's side.
        (Person other, Guid otherPlan) = await _f.NewPlanAsync();
        Person me = await _f.NewCoLeaderAsync(otherPlan);

        (await me.Client.DeleteAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await _f.DbAsync(db => db.Accounts.AnyAsync(a => a.Id == me.Id))).Should().BeFalse();
        (await _f.DbAsync(db => db.FactionPlans.AnyAsync(p => p.Id == otherPlan)))
            .Should().BeTrue("deleting a co-leader does not touch the side itself");
        (await _f.DbAsync(db => db.FactionStaff.AnyAsync(s => s.FactionPlanId == otherPlan && s.AccountId == me.Id)))
            .Should().BeFalse("the co-leader row is gone");
        // The owner is untouched.
        (await OwnerCountAsync(otherPlan, other.Id)).Should().Be(1);
    }

    [Fact]
    public async Task A_claimed_place_becomes_unclaimed_so_no_row_points_at_a_deleted_account()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        (Person player, Guid rowId) = await _f.NewPlayerAsync(planId, name: "Dana Ruiz");

        (await player.Client.DeleteAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        EventPlayer row = await _f.RowAsync(rowId);
        row.AccountId.Should().BeNull("the account is gone, so the place is open again");
        (await _f.DbAsync(db => db.Accounts.AnyAsync(a => a.Id == player.Id))).Should().BeFalse();
    }

    [Fact]
    public async Task A_roster_row_on_another_leaders_plan_keeps_the_typed_name_and_loses_the_email_and_link()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        (Person player, Guid rowId) = await _f.NewPlayerAsync(planId, name: "Dana Ruiz");
        (Person stays, Guid stayRowId) = await _f.NewPlayerAsync(planId, name: "Sam Okoye");

        // Controls: the row holds the email and the link before the delete, and a second person's row exists.
        EventPlayer before = await _f.RowAsync(rowId);
        before.Email.Should().NotBeNull();
        before.AccountId.Should().Be(player.Id);

        (await player.Client.DeleteAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        EventPlayer row = await _f.RowAsync(rowId);
        row.Name.Should().Be("Dana Ruiz", "the leader typed this name and keeps it");
        row.Email.Should().BeNull("the email identifies the person");
        row.AccountId.Should().BeNull();
        (await _f.DbAsync(db => db.EventPlayers.AnyAsync(p => p.Id == rowId))).Should().BeTrue("the row stays on the plan");

        // Another person's row is not touched.
        EventPlayer other = await _f.RowAsync(stayRowId);
        other.Email.Should().NotBeNull();
        other.AccountId.Should().Be(stays.Id);
    }

    [Fact]
    public async Task Deletion_removes_the_MCP_call_records_for_the_account_on_any_plan()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        (Person player, _) = await _f.NewPlayerAsync(planId, name: "Dana Ruiz");
        await _f.DbAsync(async db =>
        {
            foreach ((Guid acct, Guid? plan) in new (Guid, Guid?)[] { (player.Id, planId), (player.Id, null), (owner.Id, planId) })
                db.McpToolCalls.Add(new McpToolCall { Id = Guid.NewGuid(), AccountId = acct, FactionPlanId = plan, Tool = "whoami", Via = "AI assistant (test)", Ok = true, At = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            return 0;
        });

        (await player.Client.DeleteAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await _f.DbAsync(db => db.McpToolCalls.CountAsync(c => c.AccountId == player.Id))).Should().Be(0);
        (await _f.DbAsync(db => db.McpToolCalls.CountAsync(c => c.AccountId == owner.Id))).Should().Be(1, "another account's records stay");
    }

    [Fact]
    public async Task Deletion_revokes_every_AI_assistant_token_and_the_next_call_gets_401()
    {
        Person me = await _f.PersonAsync();
        HttpResponseMessage made = await me.Client.PostAsJsonAsync("api/account/tokens", new { name = "Claude on my laptop", scope = "read" });
        made.StatusCode.Should().Be(HttpStatusCode.Created);
        string token = (await made.JsonAsync()).GetProperty("token").GetString()!;
        HttpClient bot = _f.ClientWith(token);

        // A control: the token works before the account is deleted.
        (await McpTests.RpcAsync(bot, "tools/list")).Status.Should().Be(HttpStatusCode.OK);

        (await me.Client.DeleteAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await McpTests.RpcAsync(bot, "tools/list")).Status.Should().Be(HttpStatusCode.Unauthorized);
        (await _f.DbAsync(db => db.PersonalAccessTokens.CountAsync(t => t.AccountId == me.Id))).Should().Be(0);
    }

    [Fact]
    public async Task The_preview_shows_each_owned_side_and_who_it_goes_to()
    {
        (Person owner, Guid withCoLeader) = await _f.NewPlanAsync(sideName: "Task Force Raven");
        Person jo = await _f.NewCoLeaderAsync(withCoLeader);
        await _f.DbAsync(async db =>
        {
            Account a = await db.Accounts.FirstAsync(x => x.Id == jo.Id);
            a.DisplayName = "Jo Park";
            return await db.SaveChangesAsync();
        });
        // The co-leader's callsign ON THIS SIDE, so the card reads "ATLAS (Jo Park)".
        await _f.AddRosterRowAsync(withCoLeader, jo.Email, "Jo Park", callsign: "ATLAS", accountId: jo.Id);

        // A second owned side, with nobody to hand it to.
        HttpResponseMessage second = await owner.Client.PostAsJsonAsync("api/plans",
            new { eventName = "OP: COLD STEEL", sideName = "Task Force Raven" });
        Guid solo = (await second.JsonAsync()).GetProperty("id").GetGuid();

        JsonElement preview = await owner.Client.GetFromJsonAsync<JsonElement>("api/account/deletion");
        JsonElement plans = preview.GetProperty("ownedPlans");
        plans.GetArrayLength().Should().Be(2);

        JsonElement handed = plans.EnumerateArray().Single(p => p.GetProperty("planId").GetGuid() == withCoLeader);
        handed.GetProperty("eventName").GetString().Should().Be("OP: KESTREL RIDGE");
        handed.GetProperty("side").GetString().Should().Be("Task Force Raven");
        handed.GetProperty("goesTo").GetString().Should().Be("ATLAS (Jo Park)");

        JsonElement deleted = plans.EnumerateArray().Single(p => p.GetProperty("planId").GetGuid() == solo);
        deleted.GetProperty("goesTo").ValueKind.Should().Be(JsonValueKind.Null, "no co-leader: the side is deleted");
    }
}
