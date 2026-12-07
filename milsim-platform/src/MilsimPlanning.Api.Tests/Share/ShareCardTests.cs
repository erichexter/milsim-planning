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
    public async Task The_title_is_the_format_the_C04_board_shows()
    {
        /* The board is exact about this: "Join Task Force Raven (BLUFOR)". Parentheses, not a
         * middle dot. Without this test the format drifts and nothing notices. */
        string side = await _f.DbAsync(async db =>
            (await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == _planId)).SideName);

        string html = await Scraper().GetStringAsync($"join/{_slug}");
        html.Should().Contain($"Join {side} (BLUFOR)");
    }

    [Fact]
    public async Task The_preview_carries_no_count_of_places()
    {
        /* The C04 board shows "36 places left" and this leaves it out, on purpose.
         *
         * A scraper caches the card, so the number is wrong by the time most people read the
         * post. Somebody drives to a field believing there is a place for them. Wolf agreed on
         * 2026-12-06 and the board carries a note. */
        await _f.DbAsync(async db =>
        {
            var plan = await db.FactionPlans.FirstAsync(p => p.Id == _planId);
            plan.Cap = 40;
            return await db.SaveChangesAsync();
        });

        string html = await Scraper().GetStringAsync($"join/{_slug}");

        html.Should().Contain("og:description", "the description must be here to be checked");
        html.Should().NotContain("places left");
        html.Should().NotContain("40 places");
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
    public async Task The_image_url_is_absolute_and_not_a_loopback_address()
    {
        /* FACEBOOK FETCHES og:image FROM ITS OWN SERVERS. A relative path, a loopback address or
         * a missing port all mean the card never loads, and the post shows a bare link.
         *
         * Building this from the request Host gave "http://127.0.0.1/..." behind the edge proxy,
         * because the proxy drops the port. The configured public URL is the only reliable
         * source, and the rest of the app already reads it. */
        string html = await Scraper().GetStringAsync($"join/{_slug}");

        var m = System.Text.RegularExpressions.Regex.Match(
            html, "<meta property=\"og:image\" content=\"([^\"]+)\"");
        m.Success.Should().BeTrue("there must be an og:image to check");

        string image = m.Groups[1].Value;
        image.Should().StartWith("http", "a scraper cannot follow a relative path");
        image.Should().EndWith("/card.png");
        Uri.TryCreate(image, UriKind.Absolute, out Uri? parsed).Should().BeTrue();
        parsed!.IsLoopback.Should().BeFalse("Facebook cannot reach your loopback address");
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
