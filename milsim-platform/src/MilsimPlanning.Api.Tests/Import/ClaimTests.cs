using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Import;

/// <summary>
/// #1000: taking a place on a roster with a claim link.
/// </summary>
public class ClaimTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    /// <summary>One place to claim on the plan, and the token for it.</summary>
    private async Task<string> OnePlaceAsync(string name = "Dana Ruiz")
    {
        HttpResponseMessage pre = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/import/preview-text", new { text = $"Name,Email\n{name},\n" });
        JsonElement body = await pre.Content.ReadFromJsonAsync<JsonElement>();
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/import/commit", body);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement result = await res.Content.ReadFromJsonAsync<JsonElement>();
        return result.GetProperty("links")[0].GetProperty("token").GetString()!;
    }

    [Fact]
    public async Task A_confirmed_account_takes_the_place_and_the_row_gets_their_address()
    {
        // The positive control for every refusal below: this is the path that must work.
        string token = await OnePlaceAsync();
        Person dana = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(dana.Client, dana.Email);

        HttpResponseMessage res = await dana.Client.PostAsync($"api/claims/{token}", null);
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        EventPlayer row = await _f.DbAsync(async db =>
            await db.EventPlayers.AsNoTracking().FirstAsync(p => p.FactionPlanId == _planId));

        row.Email.Should().Be(dana.Email, "the address comes from the account, never from the import file");
        row.AccountId.Should().Be(dana.Id);
        row.ClaimedAt.Should().NotBeNull();
        row.Name.Should().Be("Dana Ruiz", "the leader's name for them is kept");
    }

    [Fact]
    public async Task A_signed_out_caller_is_refused()
    {
        /* The claim route sits outside api/plans/{planId}, so RouteRoleMatrixTests does not cover
         * it: that matrix walks plan routes. This is the case it would have caught. */
        string token = await OnePlaceAsync();

        HttpResponseMessage res = await _f.ClientWith(null).PostAsync($"api/claims/{token}", null);
        res.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);

        EventPlayer row = await _f.DbAsync(async db =>
            await db.EventPlayers.AsNoTracking().FirstAsync(p => p.FactionPlanId == _planId));
        row.ClaimedAt.Should().BeNull("a link alone is not an identity");
    }

    [Fact]
    public async Task An_unconfirmed_account_is_refused_by_the_990_gate()
    {
        /* Wolf's note 3: the claim path calls the #990 gate. Claiming puts a real address on a
         * roster a leader reads and sends mail to, so an unconfirmed account must not reach it. */
        string token = await OnePlaceAsync();
        Person stranger = await _f.PersonAsync();   // deliberately NOT confirmed

        HttpResponseMessage res = await stranger.Client.PostAsync($"api/claims/{token}", null);

        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await res.Content.ReadAsStringAsync()).Should().Contain("emailNotConfirmed",
            "the gate's own code, so this cannot pass on an unrelated 403");

        EventPlayer row = await _f.DbAsync(async db =>
            await db.EventPlayers.AsNoTracking().FirstAsync(p => p.FactionPlanId == _planId));
        row.Email.Should().BeNull("the place is untouched");
        row.ClaimedAt.Should().BeNull();
    }

    [Fact]
    public async Task The_gate_runs_before_the_token_is_looked_up()
    {
        /* An unconfirmed caller with a WRONG token must get the same 403, not a 404. Otherwise the
         * difference between the two answers tells them whether a token is real, which is a probe
         * they can run without ever confirming an address. */
        await OnePlaceAsync();
        Person stranger = await _f.PersonAsync();

        HttpResponseMessage res = await stranger.Client.PostAsync("api/claims/not-a-real-token", null);
        res.StatusCode.Should().Be(HttpStatusCode.Forbidden, "the gate answers first");
    }

    [Fact]
    public async Task A_token_works_once()
    {
        string token = await OnePlaceAsync();
        Person dana = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(dana.Client, dana.Email);
        (await dana.Client.PostAsync($"api/claims/{token}", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Somebody else gets the same link forwarded in a group chat.
        Person other = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(other.Client, other.Email);
        HttpResponseMessage second = await other.Client.PostAsync($"api/claims/{token}", null);

        second.StatusCode.Should().Be(HttpStatusCode.NotFound, "single use");

        EventPlayer row = await _f.DbAsync(async db =>
            await db.EventPlayers.AsNoTracking().FirstAsync(p => p.FactionPlanId == _planId));
        row.Email.Should().Be(dana.Email, "the first claimer keeps the place");
    }

    [Fact]
    public async Task An_expired_link_does_not_work()
    {
        string token = await OnePlaceAsync();
        await _f.DbAsync(async db =>
        {
            EventPlayer place = await db.EventPlayers.FirstAsync(p => p.FactionPlanId == _planId);
            place.ClaimTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(-1);
            return await db.SaveChangesAsync();
        });

        Person dana = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(dana.Client, dana.Email);

        HttpResponseMessage res = await dana.Client.PostAsync($"api/claims/{token}", null);
        res.StatusCode.Should().Be(HttpStatusCode.NotFound,
            "a roster link pasted into a group chat must stop working eventually");
    }

    [Fact]
    public async Task A_revoked_link_does_not_work()
    {
        string token = await OnePlaceAsync();
        await _f.DbAsync(async db =>
        {
            EventPlayer place = await db.EventPlayers.FirstAsync(p => p.FactionPlanId == _planId);
            place.ClaimRevokedAt = DateTimeOffset.UtcNow;
            return await db.SaveChangesAsync();
        });

        Person dana = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(dana.Client, dana.Email);

        (await dana.Client.PostAsync($"api/claims/{token}", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound, "the leader withdrew the place");
    }

    [Fact]
    public async Task Every_unusable_link_gives_the_same_answer()
    {
        /* Unknown, taken, revoked and expired all answer 404 with one message. A caller holding a
         * wrong token must not learn WHICH of those it is: that difference maps out live links. */
        string expired = await OnePlaceAsync("Expired Place");
        await _f.DbAsync(async db =>
        {
            EventPlayer place = await db.EventPlayers.FirstAsync(p => p.FactionPlanId == _planId && p.Name == "Expired Place");
            place.ClaimTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(-1);
            return await db.SaveChangesAsync();
        });

        Person dana = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(dana.Client, dana.Email);

        string[] bodies = [];
        foreach (string t in new[] { expired, "a-token-that-never-existed" })
        {
            HttpResponseMessage res = await dana.Client.PostAsync($"api/claims/{t}", null);
            res.StatusCode.Should().Be(HttpStatusCode.NotFound);
            bodies = [.. bodies, await res.Content.ReadAsStringAsync()];
        }

        bodies.Should().HaveCount(2);
        bodies[0].Should().Be(bodies[1], "the two answers must be identical, byte for byte");
    }

    [Fact]
    public async Task Claiming_a_place_when_you_are_already_on_the_plan_closes_the_link()
    {
        /* The leader made a place for Dana from a pasted list, and Dana had already signed up with
         * her own address. The place is redundant. Leaving a live link lying around is worse than
         * closing it, so the token is consumed and nothing is duplicated. */
        string token = await OnePlaceAsync();
        (Person dana, _) = await _f.NewPlayerAsync(_planId, name: "Dana Ruiz");

        HttpResponseMessage res = await dana.Client.PostAsync($"api/claims/{token}", null);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("alreadyOnPlan")
            .GetBoolean().Should().BeTrue();

        int withHerAddress = await _f.DbAsync(async db =>
            await db.EventPlayers.CountAsync(p => p.FactionPlanId == _planId && p.Email == dana.Email));
        withHerAddress.Should().Be(1, "she is on the roster once, not twice");

        /* FILTERED BY PLAN. Every test in this class shares one database, so a query for "the row
         * with a token" finds another test's place and reads its state instead. Running this test
         * alone passed, which is exactly how that hides. */
        EventPlayer place = await _f.DbAsync(async db => await db.EventPlayers.AsNoTracking()
            .FirstAsync(p => p.FactionPlanId == _planId && p.ClaimTokenHash != null));
        place.ClaimRevokedAt.Should().NotBeNull("the link is closed");
    }
}
