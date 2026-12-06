using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using FluentAssertions.Execution;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>
/// M0 review M2, second half. Confirming an email used to claim every matching roster row on EVERY
/// plan, so anybody who pasted a list of scraped addresses into a roster collected each of those people
/// as a mailable recipient the moment they confirmed with Planning — for some entirely unrelated reason.
///
/// Now a confirmation claims rows only on the plan the person actually arrived through, and a row on any
/// other plan is an invitation they accept or decline themselves.
/// </summary>
public class RosterInvitationTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private async Task<Guid> PlanOfAsync(HttpClient c, string eventName, string side)
    {
        HttpResponseMessage res = await c.PostAsJsonAsync("api/plans", new { eventName, sideName = side });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await res.JsonAsync()).GetProperty("id").GetGuid();
    }

    /// <summary>The invitation list itself. The answer wraps it as { items, total, shown }.</summary>
    private async Task<JsonElement> InvitationsAsync(HttpClient c) =>
        (await c.GetFromJsonAsync<JsonElement>("api/account/invitations")).GetProperty("items");

    private async Task<int> TotalPendingAsync(HttpClient c) =>
        (await c.GetFromJsonAsync<JsonElement>("api/account/invitations")).GetProperty("total").GetInt32();

    [Fact]
    public async Task A_stranger_who_pasted_my_address_gets_nothing_until_I_accept()
    {
        // The whole point of the change, in one test.
        (_, _, HttpClient spammer, _) = await _f.NewUserAsync();
        Guid spamPlan = await PlanOfAsync(spammer, "OP: NOT MINE", "Harvested Company");

        (Guid victimId, string victimEmail, HttpClient victim, _) = await _f.NewUserAsync();
        await _f.AddRosterRowAsync(spamPlan, victimEmail, "Scraped Name");

        // The victim confirms for their OWN reasons, with no plan context at all (from Settings).
        await _f.ConfirmEmailAsync(victim, victimEmail);

        Guid? bound = await _f.DbAsync(db => db.EventPlayers
            .Where(p => p.FactionPlanId == spamPlan).Select(p => p.AccountId).SingleAsync());
        bound.Should().BeNull("confirming an address is not joining a stranger's side");

        // The stranger cannot email them either, because announcements only go to bound rows.
        HttpResponseMessage blast = await spammer.PostAsJsonAsync(
            $"api/plans/{spamPlan}/announcements", new { subject = "Buy this", body = "Spam." });
        blast.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await blast.JsonAsync()).GetProperty("recipientCount").GetInt32()
            .Should().Be(0, "nobody on that plan is reachable");

        // It shows up as an invitation, and accepting it is the victim's own decision.
        JsonElement pending = await InvitationsAsync(victim);
        pending.GetArrayLength().Should().Be(1);
        pending[0].GetProperty("planId").GetGuid().Should().Be(spamPlan);
        pending[0].GetProperty("eventName").GetString().Should().Be("OP: NOT MINE");
        pending[0].GetProperty("invitedBy").GetString().Should().NotContain("@",
            "the leader's own address is never handed to somebody who has agreed to nothing");

        Guid rowId = pending[0].GetProperty("eventPlayerId").GetGuid();
        (await victim.PostAsync($"api/account/invitations/{rowId}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        bound = await _f.DbAsync(db => db.EventPlayers
            .Where(p => p.FactionPlanId == spamPlan).Select(p => p.AccountId).SingleAsync());
        bound.Should().Be(victimId, "now they chose to be there");
    }

    [Fact]
    public async Task Arriving_through_a_plans_link_still_puts_me_in_that_plan()
    {
        // P02b must keep working: this is the flow a recruiting link produces.
        (_, _, HttpClient leader, _) = await _f.NewUserAsync();
        Guid planId = await PlanOfAsync(leader, "OP: KESTREL RIDGE", "Task Force Raven");

        (Guid playerId, string email, HttpClient player, _) = await _f.NewUserAsync();
        await _f.AddRosterRowAsync(planId, email, "Dana Ruiz");

        await _f.ConfirmEmailAsync(player, email, planId);

        Guid? bound = await _f.DbAsync(db => db.EventPlayers
            .Where(p => p.FactionPlanId == planId).Select(p => p.AccountId).SingleAsync());
        bound.Should().Be(playerId);

        (await InvitationsAsync(player)).GetArrayLength()
            .Should().Be(0, "the only row they had is now theirs");
    }

    [Fact]
    public async Task Arriving_through_one_plan_does_not_claim_another()
    {
        (_, _, HttpClient mine, _) = await _f.NewUserAsync();
        Guid joining = await PlanOfAsync(mine, "OP: KESTREL RIDGE", "Task Force Raven");
        (_, _, HttpClient other, _) = await _f.NewUserAsync();
        Guid elsewhere = await PlanOfAsync(other, "OP: COLD STEEL", "Viper Company");

        (Guid playerId, string email, HttpClient player, _) = await _f.NewUserAsync();
        await _f.AddRosterRowAsync(joining, email, "Dana Ruiz");
        await _f.AddRosterRowAsync(elsewhere, email, "Dana Ruiz");

        await _f.ConfirmEmailAsync(player, email, joining);

        using (new AssertionScope())
        {
            (await _f.DbAsync(db => db.EventPlayers
                .Where(p => p.FactionPlanId == joining).Select(p => p.AccountId).SingleAsync()))
                .Should().Be(playerId);
            (await _f.DbAsync(db => db.EventPlayers
                .Where(p => p.FactionPlanId == elsewhere).Select(p => p.AccountId).SingleAsync()))
                .Should().BeNull();
        }

        JsonElement pending = await InvitationsAsync(player);
        pending.GetArrayLength().Should().Be(1);
        pending[0].GetProperty("planId").GetGuid().Should().Be(elsewhere);
    }

    [Fact]
    public async Task A_decline_sticks()
    {
        (_, _, HttpClient stranger, _) = await _f.NewUserAsync();
        Guid plan = await PlanOfAsync(stranger, "OP: NOT MINE", "Harvested Company");

        (_, string email, HttpClient person, _) = await _f.NewUserAsync();
        await _f.AddRosterRowAsync(plan, email, "Scraped Name");
        await _f.ConfirmEmailAsync(person, email);

        Guid rowId = (await InvitationsAsync(person))[0].GetProperty("eventPlayerId").GetGuid();
        (await person.PostAsync($"api/account/invitations/{rowId}/decline", null))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await InvitationsAsync(person)).GetArrayLength().Should().Be(0);

        // Sticky through a later confirmation, which is the case that matters: without it, somebody who
        // keeps pasting the address keeps asking.
        _f.Clock.Advance(TimeSpan.FromHours(2));
        await _f.ConfirmEmailAsync(person, email, plan);

        (await InvitationsAsync(person)).GetArrayLength().Should().Be(0, "a decline is not a 'not yet'");
        (await _f.DbAsync(db => db.EventPlayers
            .Where(p => p.FactionPlanId == plan).Select(p => p.AccountId).SingleAsync()))
            .Should().BeNull("not even arriving through that plan's link claims a declined row");

        // And it cannot be accepted afterwards either.
        (await person.PostAsync($"api/account/invitations/{rowId}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task I_cannot_accept_somebody_elses_invitation()
    {
        (_, _, HttpClient leader, _) = await _f.NewUserAsync();
        Guid plan = await PlanOfAsync(leader, "OP: KESTREL RIDGE", "Task Force Raven");

        Guid someoneElsesRow = await _f.AddRosterRowAsync(plan, "dana@example.com", "Dana Ruiz");

        (_, string email, HttpClient opportunist, _) = await _f.NewUserAsync();
        await _f.ConfirmEmailAsync(opportunist, email);

        // One message whether the row is missing, somebody else's, or already taken: a caller must not be
        // able to probe for which roster rows exist.
        foreach (string action in new[] { "accept", "decline" })
        {
            (await opportunist.PostAsync($"api/account/invitations/{someoneElsesRow}/{action}", null))
                .StatusCode.Should().Be(HttpStatusCode.NotFound, $"{action} is not theirs to do");
        }

        (await _f.DbAsync(db => db.EventPlayers
            .Where(p => p.Id == someoneElsesRow).Select(p => p.AccountId).SingleAsync()))
            .Should().BeNull();
    }

    [Fact]
    public async Task An_unconfirmed_account_sees_no_invitations_and_cannot_accept()
    {
        (_, _, HttpClient leader, _) = await _f.NewUserAsync();
        Guid plan = await PlanOfAsync(leader, "OP: KESTREL RIDGE", "Task Force Raven");

        (_, string email, HttpClient person, _) = await _f.NewUserAsync();
        Guid rowId = await _f.AddRosterRowAsync(plan, email, "Dana Ruiz");

        // Registering somebody's address proves nothing until the code is entered.
        (await InvitationsAsync(person)).GetArrayLength().Should().Be(0);
        (await person.PostAsync($"api/account/invitations/{rowId}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
