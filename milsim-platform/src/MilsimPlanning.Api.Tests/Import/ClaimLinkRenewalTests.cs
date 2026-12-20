using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Import;

/// <summary>
/// #1228 (review M3): the leader gets a new claim link for one place.
///
/// <para>The import returns each token once and stores only its hash, so a leader who closed the
/// page has no way to read it again. A new link per place is the way back.</para>
/// </summary>
public class ClaimLinkRenewalTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    /// <summary>One place to claim. Returns the place id and the token the import gave.</summary>
    private async Task<(Guid PlaceId, string Token)> OnePlaceAsync()
    {
        HttpResponseMessage pre = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/import/preview-text", new { text = "Dana Ruiz\n" });
        JsonElement body = await pre.Content.ReadFromJsonAsync<JsonElement>();
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/import/commit", body);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement result = await res.Content.ReadFromJsonAsync<JsonElement>();
        string token = result.GetProperty("links")[0].GetProperty("token").GetString()!;
        Guid id = await _f.DbAsync(async db =>
            (await db.EventPlayers.AsNoTracking().FirstAsync(p => p.FactionPlanId == _planId)).Id);
        return (id, token);
    }

    private Task<HttpResponseMessage> NewLinkAsync(HttpClient c, Guid placeId) =>
        c.PostAsync($"api/plans/{_planId}/recruiting/places/{placeId}/link", null);

    private async Task<HttpStatusCode> ClaimAsync(string token)
    {
        Person p = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(p.Client, p.Email);
        return (await p.Client.PostAsync($"api/claims/{token}", null)).StatusCode;
    }

    [Fact]
    public async Task A_new_link_opens_the_place_and_the_old_link_stops_working()
    {
        (Guid placeId, string oldToken) = await OnePlaceAsync();

        HttpResponseMessage res = await NewLinkAsync(_owner.Client, placeId);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement link = await res.Content.ReadFromJsonAsync<JsonElement>();
        string newToken = link.GetProperty("token").GetString()!;
        link.GetProperty("name").GetString().Should().Be("Dana Ruiz");
        newToken.Should().NotBe(oldToken);

        // Both halves: the old token is dead and the new one works. Without the first check,
        // two live links for one place would pass.
        (await ClaimAsync(oldToken)).Should().Be(HttpStatusCode.NotFound);
        (await ClaimAsync(newToken)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Only_the_hash_is_stored()
    {
        (Guid placeId, _) = await OnePlaceAsync();
        JsonElement link = await (await NewLinkAsync(_owner.Client, placeId)).Content.ReadFromJsonAsync<JsonElement>();
        string token = link.GetProperty("token").GetString()!;

        EventPlayer row = await _f.DbAsync(async db => await db.EventPlayers.AsNoTracking().FirstAsync(p => p.Id == placeId));
        row.ClaimTokenHash.Should().Be(EventPlayerClaim.Hash(token));
        row.ClaimTokenHash.Should().NotBe(token);
    }

    [Fact]
    public async Task A_closed_place_opens_again_with_a_new_link()
    {
        (Guid placeId, string oldToken) = await OnePlaceAsync();
        await _f.DbAsync(async db =>
        {
            EventPlayer p = await db.EventPlayers.FirstAsync(x => x.Id == placeId);
            p.ClaimRevokedAt = DateTimeOffset.UtcNow.AddDays(-1);
            await db.SaveChangesAsync();
            return 0;
        });
        (await ClaimAsync(oldToken)).Should().Be(HttpStatusCode.NotFound, "control: it is closed before the renewal");

        JsonElement link = await (await NewLinkAsync(_owner.Client, placeId)).Content.ReadFromJsonAsync<JsonElement>();

        (await ClaimAsync(link.GetProperty("token").GetString()!)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_place_that_somebody_took_gets_no_new_link()
    {
        (Guid placeId, string token) = await OnePlaceAsync();
        (await ClaimAsync(token)).Should().Be(HttpStatusCode.OK);

        HttpResponseMessage res = await NewLinkAsync(_owner.Client, placeId);

        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        EventPlayer row = await _f.DbAsync(async db => await db.EventPlayers.AsNoTracking().FirstAsync(p => p.Id == placeId));
        row.ClaimTokenHash.Should().Be(EventPlayerClaim.Hash(token), "the taken place keeps its old hash");
    }

    [Fact]
    public async Task A_plain_player_and_a_stranger_are_refused_and_the_leader_is_not()
    {
        (Guid placeId, _) = await OnePlaceAsync();
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        Person stranger = await _f.PersonAsync();

        (await NewLinkAsync(player.Client, placeId)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await NewLinkAsync(stranger.Client, placeId)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await NewLinkAsync(_owner.Client, placeId)).StatusCode.Should().Be(HttpStatusCode.OK, "control: the leader gets 200 on the same route");
    }
}
