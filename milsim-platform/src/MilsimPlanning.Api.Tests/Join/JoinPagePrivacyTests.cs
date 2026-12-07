using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Join;

/// <summary>
/// P01 (#1005) sits behind a link in a Facebook group. Anybody who has the link sees it, signed
/// in or not, so what it returns is the product's most public surface after the preview card.
/// </summary>
public class JoinPagePrivacyTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    /// <summary>Nobody. No token, no cookie: the person who tapped a link in a Facebook post.</summary>
    private HttpClient Stranger() => _f.CreateClient();

    [Fact]
    public async Task A_stranger_sees_the_page_without_signing_in()
    {
        JsonElement v = await Stranger().GetFromJsonAsync<JsonElement>($"api/join/{_slug}");
        v.GetProperty("sideName").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task The_page_shows_no_roster_and_no_addresses()
    {
        /* Seed the things that must never leak, then look at the whole response as text. */
        await _f.AddRosterRowAsync(_planId, "dana@example.com", "Dana Ruiz", callsign: "VIPER");
        await _f.DbAsync(async db =>
        {
            var plan = await db.FactionPlans.FirstAsync(p => p.Id == _planId);
            plan.OpforLeaderEmail = "opfor.leader@example.com";
            plan.OpforName = "Red Talon";
            plan.OpforSize = 180;
            return await db.SaveChangesAsync();
        });

        string body = await Stranger().GetStringAsync($"api/join/{_slug}");

        // A completeness guard: every check below passes against an empty body.
        body.Length.Should().BeGreaterThan(50, "an empty response passes every 'does not contain'");
        body.Should().Contain("sideName", "the page must really be here to be checked");

        body.Should().NotContain("dana@example.com");
        body.Should().NotContain("Dana Ruiz");
        body.Should().NotContain("VIPER");
        body.Should().NotContain("opfor.leader@example.com");
        body.Should().NotContain("Red Talon", "who the opposing side is may not be announced");
        body.Should().NotContain("180", "the opposing side's size is theirs, not ours to publish");
        body.Should().NotContain(_planId.ToString());
    }

    [Fact]
    public async Task The_counts_are_public_here_because_the_page_is_live()
    {
        /* The shared preview card leaves counts out, because a scraper caches it and a stale
         * number sends somebody to a field for a place that is gone. This page is fetched every
         * time it is opened, so the number on it is right. */
        await _f.DbAsync(async db =>
        {
            var plan = await db.FactionPlans.FirstAsync(p => p.Id == _planId);
            plan.Cap = 200;
            return await db.SaveChangesAsync();
        });

        JsonElement v = await Stranger().GetFromJsonAsync<JsonElement>($"api/join/{_slug}");
        v.GetProperty("cap").GetInt32().Should().Be(200);
        v.GetProperty("placesLeft").GetInt32().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task The_invitation_names_a_callsign_and_not_a_person()
    {
        /* P01's hero reads "BARON invites you to join BLUFOR". A callsign is what a player in a
         * Facebook group recognises, and it is not the leader's name or address. */
        string body = await Stranger().GetStringAsync($"api/join/{_slug}");
        body.Should().NotContain(_owner.Email, "the leader's address is not on a public page");
    }

    [Fact]
    public async Task An_unknown_link_says_so_and_shows_nothing()
    {
        HttpResponseMessage res = await Stranger().GetAsync("api/join/not-a-real-link");
        res.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);
        (await res.Content.ReadAsStringAsync()).Should().NotContain("sideName");
    }
}
