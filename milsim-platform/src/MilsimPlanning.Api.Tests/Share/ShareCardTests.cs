using System.Net;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Share;

/// <summary>
/// The link preview a leader shares to a Facebook group (#1004), fetched the way a scraper
/// fetches it: one plain GET, no token, no JavaScript.
/// </summary>
public class ShareCardTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    /// <summary>A scraper: no Authorization header, no cookies, no script.</summary>
    private HttpClient Scraper() => _f.CreateClient();

    [Fact]
    public async Task A_scraper_gets_the_tags_without_signing_in()
    {
        HttpResponseMessage res = await Scraper().GetAsync($"join/{_slug}");
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        string html = await res.Content.ReadAsStringAsync();
        html.Should().Contain("og:title");
        html.Should().Contain("og:image");
        html.Should().Contain("og:description");
        html.Should().Contain("twitter:card");
    }

    [Fact]
    public async Task The_title_names_the_side()
    {
        string html = await Scraper().GetStringAsync($"join/{_slug}");
        html.Should().Contain("Join ", "the card tells a player what they are joining");
    }

    [Fact]
    public async Task The_preview_carries_no_private_plan_data()
    {
        /* THE CRITERION FROM THE ISSUE. Everything in the head goes to Facebook and to anybody
         * who has the link. Seed the plan with the things that must never leak, then look. */
        await _f.AddRosterRowAsync(_planId, "dana@example.com", "Dana Ruiz", callsign: "VIPER");
        await _f.DbAsync(async db =>
        {
            var plan = await db.FactionPlans.FirstAsync(p => p.Id == _planId);
            plan.OpforLeaderEmail = "opfor.leader@example.com";
            plan.OpforName = "Red Talon";
            return await db.SaveChangesAsync();
        });

        string html = await Scraper().GetStringAsync($"join/{_slug}");

        /* A completeness guard first. If the fetch returned an empty body, every check below
         * passes and proves nothing. */
        html.Length.Should().BeGreaterThan(200, "an empty page passes every 'does not contain'");
        html.Should().Contain("og:title", "the tags must actually be here to be checked");

        html.Should().NotContain("dana@example.com", "a roster address is not public");
        html.Should().NotContain("Dana Ruiz", "a roster name is not public");
        html.Should().NotContain("VIPER", "a callsign is not public");
        html.Should().NotContain("opfor.leader@example.com", "the opposing leader's address is not public");
        html.Should().NotContain("Red Talon", "who the opposing side is may not be announced yet");
        html.Should().NotContain(_planId.ToString(), "the plan id is not for a Facebook post");
    }

    [Fact]
    public async Task The_card_image_is_a_png_anyone_can_fetch()
    {
        HttpResponseMessage res = await Scraper().GetAsync($"join/{_slug}/card.png");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        res.Content.Headers.ContentType!.MediaType.Should().Be("image/png");

        byte[] body = await res.Content.ReadAsByteArrayAsync();
        body.Take(8).Should().Equal([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
    }

    [Fact]
    public async Task An_unknown_link_still_serves_the_app()
    {
        /* The page says the link is closed or wrong, in the product's own words. A 404 here
         * would show the browser's own error page to somebody who followed a Facebook post. */
        HttpResponseMessage res = await Scraper().GetAsync("join/not-a-real-side");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        (await res.Content.ReadAsStringAsync()).Should().NotContain("og:title",
            "there is nothing to preview, so there must be no card");
    }

    [Fact]
    public async Task A_side_name_cannot_break_out_of_the_tag()
    {
        /* A side name is whatever the leader typed, and it lands inside an HTML attribute. */
        await _f.DbAsync(async db =>
        {
            var plan = await db.FactionPlans.FirstAsync(p => p.Id == _planId);
            plan.SideName = "Raven\" /><script>alert(1)</script><meta x=\"";
            return await db.SaveChangesAsync();
        });

        string html = await Scraper().GetStringAsync($"join/{_slug}");
        html.Should().NotContain("<script>alert(1)</script>", "the name is encoded, not injected");
        html.Should().Contain("&lt;script&gt;", "it is still shown, as text");
    }
}
