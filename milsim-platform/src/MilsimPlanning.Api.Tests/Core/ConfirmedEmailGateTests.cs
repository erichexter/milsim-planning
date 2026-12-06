using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>
/// #990: the one check that an account may claim a place.
///
/// The attack it exists to stop: Tracking's REQUIRE_CONFIRMED_EMAIL is off in production, so
/// anybody can register any address. Without this, the first person to register a rostered
/// player's email takes that player's place.
///
/// These go through the HTTP surface rather than calling the gate directly, because what matters
/// is that a real request is refused — a unit test of the gate would pass just as happily if
/// nothing called it.
/// </summary>
public class ConfirmedEmailGateTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    /// <summary>
    /// The invitation routes are the only claim path that exists today; #1002, #1005 and #1010 add
    /// the rest and must call the same gate through ClaimPathGuard.
    /// </summary>
    private static Task<HttpResponseMessage> DeclineAllFrom(HttpClient c, Guid sender) =>
        c.PostAsync($"/plan/api/account/invitations/decline-all-from/{sender}", null);

    [Fact]
    public async Task An_unconfirmed_account_is_refused_with_the_reason_the_web_app_needs()
    {
        await ClaimPathGuard.RefusesAnUnconfirmedAccountAsync(
            "a co-leader invitation",
            c => DeclineAllFrom(c, Guid.NewGuid()),
            _f);
    }

    [Fact]
    public async Task A_confirmed_account_gets_past_the_gate()
    {
        // Not 403. It may well be a 404 -- there is no such invitation -- and that is the point:
        // it reached the handler instead of being stopped at the door.
        await ClaimPathGuard.AllowsAConfirmedAccountAsync(
            "a co-leader invitation",
            c => DeclineAllFrom(c, Guid.NewGuid()),
            _f);
    }

    [Fact]
    public async Task Changing_the_email_in_Tracking_withdraws_the_confirmation()
    {
        /* THE ATTACK, READ BACKWARDS, and the reason the gate compares EmailConfirmedFor with the
         * current address rather than just checking a timestamp.
         *
         * Confirm a@example.com honestly. Then change the Tracking address to the rostered email
         * you want to take. If "confirmed" meant "has a confirmation date", the account would now
         * be a confirmed holder of somebody else's address. */
        (Guid id, string email, HttpClient c, _) = await _f.NewUserAsync();
        await _f.ConfirmEmailAsync(c, email);

        bool confirmedBefore = await _f.DbAsync(async db =>
            (await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == id)).IsEmailConfirmed);
        confirmedBefore.Should().BeTrue("the account just confirmed its own address");

        await _f.DbAsync(async db => await db.Accounts.Where(a => a.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Email, "someone.elses.rostered@example.com")));

        bool confirmedAfter = await _f.DbAsync(async db =>
            (await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == id)).IsEmailConfirmed);
        confirmedAfter.Should().BeFalse(
            "a confirmation proves ONE address; carrying it to a new one is exactly how somebody " +
            "takes a rostered player's place");
    }

    [Fact]
    public async Task An_API_token_cannot_claim_even_for_a_confirmed_account()
    {
        /* Claiming a place is a person's decision about their own identity. A script or an
         * assistant holding a token must not make it for them, however well confirmed the account
         * is -- so this is checked BEFORE the confirmation state, and a confirmed account is used
         * here so that a pass cannot be the confirmation check firing instead. */
        (Guid id, string email, HttpClient c, _) = await _f.NewUserAsync();
        await _f.ConfirmEmailAsync(c, email);

        HttpClient asToken = _f.ClientWith(_f.Tracking.ApiToken(id, email));
        using HttpResponseMessage res = await DeclineAllFrom(asToken, Guid.NewGuid());

        ((int)res.StatusCode).Should().Be(403);
        // "interactiveOnly" is the reason the API actually returns -- I had asserted a name I
        // invented, and the test told me so. The string is part of the contract the web app keys on.
        (await res.Content.ReadAsStringAsync()).Should().Contain("interactiveOnly");
    }
}
