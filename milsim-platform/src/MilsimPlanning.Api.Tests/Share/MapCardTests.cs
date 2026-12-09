using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Maps;
using MilsimPlanning.Api.Share;
using MilsimPlanning.Api.Tests.Fixtures;
using SkiaSharp;

namespace MilsimPlanning.Api.Tests.Share;

/// <summary>
/// The C04 board's link preview picture (#1149): the area on Satellite with the side and the event in
/// words on it, and the flat card (#1004) as its fallback. Fetched the way a scraper fetches it.
/// </summary>
public class MapCardTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    // The README's sample AO near Austin, as MapPackTests draws it.
    private const string Ao = """{"type":"Polygon","coordinates":[[[-97.800,30.250],[-97.784,30.250],[-97.784,30.264],[-97.800,30.264],[-97.800,30.250]]]}""";

    /* A tile in one colour no part of the card's own paint uses, so a pixel says where it came from. */
    private static readonly SKColor Ground = new(0x1F, 0x8A, 0x3C);

    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private string _slug = "";

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        _f.Tiles.Body = SolidTile(Ground);
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true);
        await _owner.Client.PostAsync($"api/plans/{_planId}/recruiting/link", null);
        _slug = await _f.DbAsync(async db =>
            (await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == _planId)).JoinSlug ?? "");
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private static byte[] SolidTile(SKColor c)
    {
        using var bmp = new SKBitmap(256, 256);
        bmp.Erase(c);
        using SKData d = SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Png, 100);
        return d.ToArray();
    }

    private async Task DrawAoAsync()
    {
        HttpResponseMessage res = await _owner.Client.PutAsJsonAsync($"api/plans/{_planId}/map/boundary", JsonDocument.Parse(Ao).RootElement);
        res.IsSuccessStatusCode.Should().BeTrue(await res.Content.ReadAsStringAsync());
        _f.Tiles.Requests.Clear();
    }

    private async Task SetAsync(Action<FactionPlan> change) => await _f.DbAsync(async db =>
    {
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == _planId);
        change(plan);
        return await db.SaveChangesAsync();
    });

    /// <summary>The picture, as a scraper gets it: no token, no cookies.</summary>
    private async Task<byte[]> CardAsync()
    {
        HttpResponseMessage res = await _f.CreateClient().GetAsync($"join/{_slug}/card.png");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        res.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        return await res.Content.ReadAsByteArrayAsync();
    }

    private async Task<string> SideColorAsync() =>
        await _f.DbAsync(async db => (await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == _planId)).SideColor ?? "#2EC4B6");

    private static bool IsGround(SKColor c) => Math.Abs(c.Red - Ground.Red) < 6 && Math.Abs(c.Green - Ground.Green) < 6 && Math.Abs(c.Blue - Ground.Blue) < 6;

    [Fact]
    public async Task A_side_with_an_AO_gets_the_map_with_its_words_on_it()
    {
        await DrawAoAsync();
        await SetAsync(p => { p.StartsOn = new DateOnly(2026, 12, 12); p.EndsOn = new DateOnly(2026, 12, 13); });

        byte[] png = await CardAsync();

        using SKBitmap bmp = SKBitmap.Decode(png);
        bmp.Should().NotBeNull("the picture must decode");
        (bmp.Width, bmp.Height).Should().Be((1200, 630));

        /* The map: the top of the card is the tile, not the flat card's band. */
        IsGround(bmp.GetPixel(20, 20)).Should().BeTrue($"the top is satellite, not {bmp.GetPixel(20, 20)}");
        IsGround(bmp.GetPixel(1180, 20)).Should().BeTrue("the tiles cover the whole width");

        /* The words: white text inside the title line, over the faded ground. */
        int white = 0;
        for (int x = (int)MapCardImage.TextLeft; x < 700; x++)
        for (int y = (int)(MapCardImage.TitleBaseline - 40); y < MapCardImage.TitleBaseline; y++)
        {
            SKColor c = bmp.GetPixel(x, y);
            if (c.Red > 230 && c.Green > 230 && c.Blue > 230) white++;
        }
        white.Should().BeGreaterThan(500, "the side name is drawn in white on the title line");

        IReadOnlyList<CardTile> frame = MapCardImage.Frame(MapPackService.Bounds(Ao)!.Value);
        _f.Tiles.Requests.Should().HaveCount(frame.Count, "one fetch for each tile under the card");
        _f.Tiles.Requests.Should().OnlyContain(u => u.ToString().StartsWith($"https://tiles.hexception.com/usgs/imagery/{frame[0].Z}/"),
            "Satellite from the one map host, at the deepest zoom that holds the AO");
    }

    [Fact]
    public async Task A_side_with_no_map_still_gets_the_flat_card()
    {
        byte[] png = await CardAsync();

        png.Should().Equal(PreviewImage.Png(await SideColorAsync()), "no AO means the #1004 card, unchanged");
        _f.Tiles.Requests.Should().BeEmpty("there is nothing to fetch a map for");
    }

    [Fact]
    public async Task A_tile_server_that_is_down_gives_the_flat_card_not_a_broken_picture()
    {
        await DrawAoAsync();
        _f.Tiles.Down = true;

        byte[] png = await CardAsync();

        _f.Tiles.Requests.Should().NotBeEmpty("it must have tried");
        png.Should().Equal(PreviewImage.Png(await SideColorAsync()));
    }

    [Fact]
    public async Task A_tile_that_is_not_a_picture_gives_the_flat_card()
    {
        await DrawAoAsync();
        _f.Tiles.Body = "<html>captive portal</html>"u8.ToArray();

        byte[] png = await CardAsync();

        png.Should().Equal(PreviewImage.Png(await SideColorAsync()));
    }

    [Fact]
    public async Task The_leaders_own_event_map_is_never_fetched_by_the_public_route()
    {
        /* The event map is a URL the leader typed. The card route is anonymous, so fetching it here
         * would let anybody with the link make Planning call that host. */
        await DrawAoAsync();
        HttpResponseMessage set = await _owner.Client.PutAsJsonAsync($"api/plans/{_planId}/map/basemap",
            new { name = "Drone ortho", tileUrl = "https://drone.example.com/kestrel/{z}/{x}/{y}.png", attribution = "BARON", minZoom = 12, maxZoom = 20, attested = true });
        set.IsSuccessStatusCode.Should().BeTrue(await set.Content.ReadAsStringAsync());
        _f.Tiles.Requests.Clear();

        await CardAsync();

        _f.Tiles.Requests.Should().NotBeEmpty("the control: the card did fetch tiles");
        _f.Tiles.Requests.Should().OnlyContain(u => u.Host == "tiles.hexception.com");
    }

    [Fact]
    public async Task Nothing_the_leader_drew_is_on_the_card()
    {
        /* Points and zones carry audiences, and a leaders-only point must never reach a Facebook post.
         * The card is exactly the tiles and the two lines of words: drawing it again from only those
         * gives the same bytes, with a leaders-only point and zone on the plan. */
        await DrawAoAsync();
        await _f.DbAsync(async db =>
        {
            db.MapPois.Add(new MapPoi { FactionPlanId = _planId, WireId = 1, Name = "HIDDEN CACHE", Icon = IconType.Rally, LatE7 = 302_570_000, LonE7 = -977_920_000, LeadersOnly = true, CreatedAt = DateTimeOffset.UtcNow });
            return await db.SaveChangesAsync();
        });
        var plan = await _f.DbAsync(db => db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == _planId));

        byte[] served = await CardAsync();

        IReadOnlyList<CardTile> frame = MapCardImage.Frame(MapPackService.Bounds(Ao)!.Value);
        var tiles = frame.Select(t => (t, SKBitmap.Decode(SolidTile(Ground)))).ToList();
        byte[] expected = MapCardImage.Png(tiles, plan.SideName, MapCardImage.Line(plan.EventName, plan.StartsOn, plan.EndsOn), plan.SideColor ?? "#2EC4B6");
        served.Should().Equal(expected);
    }

    [Fact]
    public async Task A_name_the_font_cannot_draw_gives_the_flat_card()
    {
        /* Inter has no Chinese. Empty boxes look broken; Facebook prints the name beside the card. */
        await DrawAoAsync();
        await SetAsync(p => p.SideName = "突击队");

        (await CardAsync()).Should().Equal(PreviewImage.Png(await SideColorAsync()));
    }

    [Fact]
    public async Task A_name_in_Cyrillic_still_gets_the_map()
    {
        // The control for the test above: a script Inter does cover is drawn.
        await DrawAoAsync();
        await SetAsync(p => p.SideName = "Отряд Ворон");

        (await CardAsync()).Should().NotEqual(PreviewImage.Png(await SideColorAsync()));
    }

    [Fact]
    public async Task A_long_side_name_gives_way_and_BLUFOR_stays()
    {
        using SKFont font = MapCardImage.TitleFont();

        // The control: a name that fits is not touched.
        MapCardImage.FitTitle("Task Force Raven", font).Should().Be("Task Force Raven · BLUFOR");

        string name = "Task Force Raven Second Combined Arms Expeditionary Reconnaissance Battalion";
        string fitted = MapCardImage.FitTitle(name, font);

        font.MeasureText(fitted).Should().BeLessThanOrEqualTo(MapCardImage.TextMaxWidth, "the title must not run off the card");
        fitted.Should().EndWith("… · BLUFOR");
        fitted.Should().StartWith("Task Force Raven ");
    }

    [Fact]
    public void A_long_event_line_ends_in_an_ellipsis()
    {
        using SKFont font = MapCardImage.LineFont();
        string line = MapCardImage.Line("OP: KESTREL RIDGE AND THE LONG NIGHT AT THE OLD QUARRY NORTH OF TOWN", new DateOnly(2026, 12, 12), new DateOnly(2026, 12, 13));

        string fitted = MapCardImage.FitLine(line, font);

        font.MeasureText(fitted).Should().BeLessThanOrEqualTo(MapCardImage.TextMaxWidth);
        fitted.Should().EndWith("…");
        MapCardImage.FitLine("OP: KESTREL RIDGE · Dec 12–13", font).Should().Be("OP: KESTREL RIDGE · Dec 12–13");
    }

    [Fact]
    public void A_cut_never_splits_a_character()
    {
        /* "e" plus a combining accent is one letter in two chars. A cut between them leaves a lone
         * accent on the ellipsis. */
        using SKFont font = MapCardImage.TitleFont();
        string name = string.Concat(Enumerable.Repeat("Légion ", 30));

        string fitted = MapCardImage.FitTitle(name, font);

        fitted.Should().NotContain("e…").And.NotContain("́…");
        fitted.Normalize().Should().NotContain("́", "every accent is still on its letter");
    }

    [Fact]
    public async Task A_long_side_name_still_gives_a_whole_picture()
    {
        await DrawAoAsync();
        await SetAsync(p => p.SideName = new string('W', 120));

        using SKBitmap bmp = SKBitmap.Decode(await CardAsync());
        (bmp.Width, bmp.Height).Should().Be((1200, 630));
        /* Nothing white in the right margin: the name stops before it. */
        for (int x = 1200 - (int)MapCardImage.Margin + 2; x < 1200; x++)
        for (int y = (int)(MapCardImage.TitleBaseline - 50); y < MapCardImage.TitleBaseline + 5; y++)
        {
            SKColor c = bmp.GetPixel(x, y);
            (c.Red > 200 && c.Green > 200 && c.Blue > 200).Should().BeFalse($"text ran into the margin at {x},{y}");
        }
    }

    [Theory]
    [InlineData("2026-12-12", "2026-12-13", "OP: KESTREL RIDGE · Dec 12–13")]
    [InlineData("2026-12-31", "2027-01-01", "OP: KESTREL RIDGE · Dec 31 – Jan 1")]
    [InlineData("2026-12-12", null, "OP: KESTREL RIDGE · Dec 12")]
    [InlineData("2026-12-12", "2026-12-12", "OP: KESTREL RIDGE · Dec 12")]
    [InlineData(null, null, "OP: KESTREL RIDGE")]
    public void The_event_line_is_written_as_the_board_writes_it(string? starts, string? ends, string expected)
    {
        MapCardImage.Line("OP: KESTREL RIDGE",
            starts is null ? null : DateOnly.Parse(starts),
            ends is null ? null : DateOnly.Parse(ends)).Should().Be(expected);
    }

    [Fact]
    public async Task The_og_image_is_a_jpeg_small_enough_for_WhatsApp()
    {
        /* WhatsApp draws no picture for an og:image over about 300 KB. The PNG of satellite ground is
         * over a megabyte, so og:image names the JPEG. Real imagery is busier than a solid tile, so the
         * size check uses noise, the worst case for a JPEG. */
        await DrawAoAsync();
        _f.Tiles.Body = NoiseTile();

        HttpResponseMessage res = await _f.CreateClient().GetAsync($"join/{_slug}/card.jpg");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        res.Content.Headers.ContentType!.MediaType.Should().Be("image/jpeg");
        byte[] jpg = await res.Content.ReadAsByteArrayAsync();

        using SKBitmap bmp = SKBitmap.Decode(jpg);
        (bmp.Width, bmp.Height).Should().Be((1200, 630));
        jpg.Length.Should().BeLessThan(300 * 1024);

        string html = await _f.CreateClient().GetStringAsync($"join/{_slug}");
        html.Should().Contain($"/join/{_slug}/card.jpg\"", "og:image names the JPEG");
    }

    private static byte[] NoiseTile()
    {
        var rnd = new Random(1149);
        using var bmp = new SKBitmap(256, 256);
        for (int x = 0; x < 256; x++)
        for (int y = 0; y < 256; y++)
            bmp.SetPixel(x, y, new SKColor((byte)rnd.Next(40, 120), (byte)rnd.Next(60, 140), (byte)rnd.Next(30, 90)));
        using SKData d = SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Png, 100);
        return d.ToArray();
    }

    [Fact]
    public async Task An_unknown_link_has_no_picture()
    {
        (await _f.CreateClient().GetAsync("join/not-a-real-side/card.png")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _f.CreateClient().GetAsync("join/not-a-real-side/card.jpg")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
