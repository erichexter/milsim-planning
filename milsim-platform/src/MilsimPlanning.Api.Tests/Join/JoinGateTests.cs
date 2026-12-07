using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Join;

/// <summary>
/// #1005: "Joining by link calls ConfirmedEmailGate.RequireAsync, proved with BOTH ClaimPathGuard
/// assertions." The gate itself was built in #990; this holds that the join path goes through it.
/// </summary>
public class JoinGateTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private string _slug = "";

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true);
        await _owner.Client.PostAsync($"api/plans/{_planId}/recruiting/link", null);
        _slug = await _f.DbAsync(async db =>
            (await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == _planId)).JoinSlug ?? "");
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private Task<HttpResponseMessage> Join(HttpClient who) =>
        who.PostAsJsonAsync($"api/join/{_slug}", new { Name = "Dana Ruiz", Callsign = "VIPER" });

    [Fact]
    public async Task An_unconfirmed_account_cannot_join_by_link()
    {
        /* Tracking does not require a confirmed email, so without this gate the first person to
         * register a rostered address takes that player's place on the side. */
        await ClaimPathGuard.RefusesAnUnconfirmedAccountAsync("a link join", Join, _f);
    }

    [Fact]
    public async Task A_confirmed_account_can_join_by_link()
    {
        /* The other half, and it is not optional. A gate that refuses EVERYBODY passes the test
         * above and still breaks the product: nobody can ever join through a link. */
        await ClaimPathGuard.AllowsAConfirmedAccountAsync("a link join", Join, _f, _planId);
    }

    [Fact]
    public async Task A_callsign_somebody_else_already_has_is_kept_and_marked()
    {
        /* #1000's rule, written there as "same rule as link join" and never checked ON the join
         * until now: "Imported. X is Y's; Z is asked to pick another."
         *
         * BOTH rows land and BOTH keep their callsign. Dropping one, or refusing the join, is
         * the failure. A player at a phone in a Facebook browser who is told "that callsign is
         * taken" and bounced back has no idea what to type instead, and leaves. */
        await _f.AddRosterRowAsync(_planId, "first@example.com", "First Player", callsign: "VIPER");

        (_, string email, HttpClient client, _) = await _f.NewUserAsync();
        await _f.ConfirmEmailAsync(client, email, _planId);

        HttpResponseMessage res = await client.PostAsJsonAsync(
            $"api/join/{_slug}", new { Name = "Second Player", Callsign = "VIPER" });

        res.StatusCode.Should().Be(System.Net.HttpStatusCode.OK,
            "a taken callsign must not stop somebody joining");

        var rows = await _f.DbAsync(async db => await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == _planId && p.Callsign == "VIPER")
            .Select(p => p.Email)
            .ToListAsync());

        rows.Should().HaveCount(2, "both keep the callsign; the leader sorts it out");
        rows.Should().Contain("first@example.com").And.Contain(email);
    }

    [Fact]
    public async Task A_player_waiting_for_approval_sees_nothing_of_the_plan()
    {
        /* P02b promises this in writing: "Until then you see only the side's name and the event
         * date, not the OPORD, map or nets." */
        (Guid playerId, string email, HttpClient client, _) = await _f.NewUserAsync();
        await _f.ConfirmEmailAsync(client, email, _planId);
        await Join(client);

        await _f.DbAsync(async db =>
        {
            EventPlayer row = await db.EventPlayers
                .FirstAsync(p => p.FactionPlanId == _planId && p.Email == email);
            row.Status = RosterStatus.WaitingForApproval;
            return await db.SaveChangesAsync();
        });

        HttpResponseMessage res = await client.GetAsync($"api/plans/{_planId}/roster");
        /* Either answer is right. What must NOT happen is a 200 with the roster in it. */
        res.StatusCode.Should().BeOneOf(
            [System.Net.HttpStatusCode.Forbidden, System.Net.HttpStatusCode.NotFound],
            "somebody waiting for approval is not on the side yet");

        playerId.Should().NotBeEmpty();
    }
}
