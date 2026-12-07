using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MilsimPlanning.Api.Maps;
using MilsimPlanning.Api.Tests.Fixtures;
using SkiaSharp;

namespace MilsimPlanning.Api.Tests.Maps;

/// <summary>
/// The PDF trace layer through the API (#1029): PDF and pictures converted off the request thread,
/// the three-pin fit drawn into real tiles, hostile files refused, staff only, and never in a shape
/// that Send to Tracking copies.
///
/// <para>THE FIXTURE MAP IS RED ON THE LEFT AND BLUE ON THE RIGHT, pinned by its corners over a box
/// near the Kestrel AO. So "a usable fit" is checked on the real tiles: a spot a quarter of the way
/// across must be red, three quarters across must be blue, and a spot off the map must be empty.</para>
/// </summary>
public class TraceLayerTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    // The fixture's box: image (0,0) is the north-west corner.
    private const double North = 30.26, South = 30.24, West = -97.76, East = -97.74;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private string P(string path = "") => $"api/plans/{_planId}/map/trace{path}";

    internal static byte[] RedBluePng(int w = 1000, int h = 1000)
    {
        using var bmp = new SKBitmap(w, h);
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Blue);
            using var red = new SKPaint { Color = SKColors.Red };
            c.DrawRect(0, 0, w / 2f, h, red);
        }
        using SKData png = SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    /// <summary>A one-page PDF, 600 x 400 pt, red on the left half and blue on the right.</summary>
    internal static byte[] RedBluePdf()
    {
        string content = "1 0 0 rg 0 0 300 400 re f 0 0 1 rg 300 0 300 400 re f";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 400] /Contents 4 0 R >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
        ];
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(sb.Length);
            sb.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        int xref = sb.Length;
        sb.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (int o in offsets) sb.Append($"{o:D10} 00000 n \n");
        sb.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    internal static async Task<HttpResponseMessage> UploadAsync(HttpClient c, Guid planId, byte[] bytes, string name, string type = "application/octet-stream")
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(type);
        form.Add(file, "file", name);
        return await c.PostAsync($"api/plans/{planId}/map/trace", form);
    }

    internal static async Task<JsonElement> WaitForAsync(HttpClient c, Guid planId, params string[] statuses)
    {
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            JsonElement t = await c.GetFromJsonAsync<JsonElement>($"api/plans/{planId}/map/trace");
            if (statuses.Contains(t.GetProperty("status").GetString())) return t;
            if (DateTime.UtcNow > until) throw new TimeoutException($"trace layer stayed {t.GetProperty("status").GetString()}: {t}");
            await Task.Delay(100);
        }
    }

    private static object CornerPins(int w, int h) => new
    {
        pins = new[]
        {
            new { x = 0.0, y = 0.0, latE7 = (int)(North * 1e7), lonE7 = (int)(West * 1e7) },
            new { x = (double)w, y = 0.0, latE7 = (int)(North * 1e7), lonE7 = (int)(East * 1e7) },
            new { x = 0.0, y = (double)h, latE7 = (int)(South * 1e7), lonE7 = (int)(West * 1e7) },
        },
    };

    /// <summary>The color the layer's tile draws at a spot, at zoom <paramref name="z"/>; null when the server sent no tile.</summary>
    private async Task<SKColor?> ColorAtAsync(int version, int z, double lat, double lon)
    {
        (double u, double v) = TraceFit.World(lat, lon);
        double s = Math.Pow(2, z);
        long tx = (long)Math.Floor(u * s / 256), ty = (long)Math.Floor(v * s / 256);
        HttpResponseMessage res = await _owner.Client.GetAsync(P($"/tiles/{z}/{tx}/{ty}.png?v={version}"));
        if (res.StatusCode == HttpStatusCode.NoContent) return null;
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        res.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        using SKBitmap tile = SKBitmap.Decode(await res.Content.ReadAsByteArrayAsync());
        return tile.GetPixel((int)(u * s - tx * 256), (int)(v * s - ty * 256));
    }

    private static void ShouldBeRed(SKColor? c) => c.Should().Match<SKColor?>(x => x != null && x.Value.Red > 200 && x.Value.Blue < 60 && x.Value.Alpha > 200, $"red, not {c}");
    private static void ShouldBeBlue(SKColor? c) => c.Should().Match<SKColor?>(x => x != null && x.Value.Blue > 200 && x.Value.Red < 60 && x.Value.Alpha > 200, $"blue, not {c}");

    [Fact]
    public async Task A_picture_is_converted_off_the_request_thread_then_three_pins_give_a_usable_fit()
    {
        HttpResponseMessage up = await UploadAsync(_owner.Client, _planId, RedBluePng(), "field map.png");
        up.StatusCode.Should().Be(HttpStatusCode.Accepted, await up.Content.ReadAsStringAsync());
        JsonElement first = await up.JsonAsync();
        // The request answered before the work was done: the worker does it.
        first.GetProperty("status").GetString().Should().Be("converting");
        first.GetProperty("fileName").GetString().Should().Be("field_map.png");
        first.GetProperty("planningOnly").GetBoolean().Should().BeTrue();
        first.GetProperty("sendsToTracking").GetBoolean().Should().BeFalse();

        JsonElement ready = await WaitForAsync(_owner.Client, _planId, "needsPins", "failed");
        ready.GetProperty("status").GetString().Should().Be("needsPins", ready.ToString());
        (ready.GetProperty("imageWidth").GetInt32(), ready.GetProperty("imageHeight").GetInt32()).Should().Be((1000, 1000));
        HttpResponseMessage image = await _owner.Client.GetAsync(P("/image"));
        image.Content.Headers.ContentType!.MediaType.Should().Be("image/jpeg");

        HttpResponseMessage pinned = await _owner.Client.PutAsJsonAsync(P("/pins"), CornerPins(1000, 1000));
        pinned.StatusCode.Should().Be(HttpStatusCode.OK, await pinned.Content.ReadAsStringAsync());
        JsonElement done = await WaitForAsync(_owner.Client, _planId, "ready", "failed");
        done.GetProperty("status").GetString().Should().Be("ready", done.ToString());
        int version = done.GetProperty("version").GetInt32();
        int max = done.GetProperty("maxZoom").GetInt32();
        max.Should().BeInRange(15, 18, "about 2 m a pixel is about zoom 16");

        // The fit, on the real tiles: red a quarter across, blue three quarters across, nothing off the map.
        double midLat = (North + South) / 2;
        ShouldBeRed(await ColorAtAsync(version, max, midLat, West + (East - West) * 0.25));
        ShouldBeBlue(await ColorAtAsync(version, max, midLat, West + (East - West) * 0.75));
        ShouldBeRed(await ColorAtAsync(version, max, North - 0.001, West + 0.001));
        ShouldBeBlue(await ColorAtAsync(version, max, South + 0.001, East - 0.001));
        (await ColorAtAsync(version, max, midLat, East + 0.02)).Should().BeNull("a tile off the map is not cut");

        // The outline's corners are the box the pins describe.
        double[][] corners = done.GetProperty("corners").Deserialize<double[][]>()!;
        corners[0][0].Should().BeApproximately(West, 1e-6);
        corners[0][1].Should().BeApproximately(North, 1e-6);
        corners[2][0].Should().BeApproximately(East, 1e-6);
        corners[2][1].Should().BeApproximately(South, 1e-6);
    }

    [Fact]
    public async Task A_PDF_is_rendered_from_page_one_onto_white()
    {
        (await UploadAsync(_owner.Client, _planId, RedBluePdf(), "kestrel-field-map.pdf")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        JsonElement t = await WaitForAsync(_owner.Client, _planId, "needsPins", "failed");
        t.GetProperty("status").GetString().Should().Be("needsPins", t.ToString());
        t.GetProperty("contentType").GetString().Should().Be("application/pdf");
        // 600 x 400 pt, rendered to 4096 px on its long side.
        t.GetProperty("imageWidth").GetInt32().Should().Be(TraceRenderer.MaxSide);
        t.GetProperty("imageHeight").GetInt32().Should().BeInRange(2725, 2735);

        using SKBitmap page = SKBitmap.Decode(await (await _owner.Client.GetAsync(P("/image"))).Content.ReadAsByteArrayAsync());
        SKColor left = page.GetPixel(page.Width / 4, page.Height / 2), right = page.GetPixel(page.Width * 3 / 4, page.Height / 2);
        left.Red.Should().BeGreaterThan(200); left.Blue.Should().BeLessThan(60);
        right.Blue.Should().BeGreaterThan(200); right.Red.Should().BeLessThan(60);
    }

    [Fact]
    public async Task A_file_that_is_not_a_PDF_or_picture_is_refused_whatever_it_is_called()
    {
        HttpResponseMessage res = await UploadAsync(_owner.Client, _planId, Encoding.UTF8.GetBytes("<svg onload=alert(1)>"), "map.pdf", "application/pdf");
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReasonAsync()).Should().Be("badTraceFile");
        (await _f.DbAsync(db => db.MapTraceLayers.CountAsync(t => t.FactionPlanId == _planId))).Should().Be(0);
    }

    [Fact]
    public async Task A_file_over_ten_megabytes_is_refused()
    {
        byte[] big = new byte[10 * 1024 * 1024 + 1];
        "%PDF-"u8.CopyTo(big);
        HttpResponseMessage res = await UploadAsync(_owner.Client, _planId, big, "big.pdf");
        ((int)res.StatusCode).Should().BeOneOf(413, 400);
        (await _f.DbAsync(db => db.MapTraceLayers.CountAsync(t => t.FactionPlanId == _planId))).Should().Be(0);
    }

    /// <summary>A PNG whose header says 8000 x 8000 pixels (64 MP), in under 100 bytes: the classic bomb.</summary>
    private static byte[] BombPng()
    {
        static uint Crc(byte[] data)
        {
            uint c = 0xFFFFFFFF;
            foreach (byte b in data) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
            return ~c;
        }
        static byte[] Be(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
        byte[] ihdr = [.. "IHDR"u8.ToArray(), .. Be(8000), .. Be(8000), 8, 6, 0, 0, 0];
        byte[] idat = [.. "IDAT"u8.ToArray(), 0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01];
        byte[] iend = "IEND"u8.ToArray();
        return [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Be(13), .. ihdr, .. Be(Crc(ihdr)),
            .. Be(8), .. idat, .. Be(Crc(idat)), .. Be(0), .. iend, .. Be(Crc(iend))];
    }

    [Fact]
    public async Task A_picture_too_large_to_decode_fails_from_its_header()
    {
        (await UploadAsync(_owner.Client, _planId, BombPng(), "bomb.png")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        JsonElement t = await WaitForAsync(_owner.Client, _planId, "needsPins", "failed");
        t.GetProperty("status").GetString().Should().Be("failed");
        t.GetProperty("error").GetString().Should().StartWith("The picture is too large.");
    }

    [Fact]
    public async Task Bad_pins_are_refused_with_the_reason()
    {
        (await UploadAsync(_owner.Client, _planId, RedBluePng(), "map.png")).EnsureSuccessStatusCode();
        await WaitForAsync(_owner.Client, _planId, "needsPins");
        HttpResponseMessage res = await _owner.Client.PutAsJsonAsync(P("/pins"), new
        {
            pins = new[]
            {
                new { x = 0.0, y = 0.0, latE7 = 302_600_000, lonE7 = -977_600_000 },
                new { x = 500.0, y = 500.0, latE7 = 302_500_000, lonE7 = -977_500_000 },
                new { x = 1000.0, y = 1000.0, latE7 = 302_400_000, lonE7 = -977_400_000 },
            },
        });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReasonAsync()).Should().Be("pinsInLine");
    }

    [Fact]
    public async Task The_trace_layer_is_staff_only_and_in_nothing_that_Send_copies()
    {
        (await UploadAsync(_owner.Client, _planId, RedBluePng(), "kestrel-field-map.png")).EnsureSuccessStatusCode();
        await WaitForAsync(_owner.Client, _planId, "needsPins");
        (await _owner.Client.PutAsJsonAsync(P("/pins"), CornerPins(1000, 1000))).EnsureSuccessStatusCode();
        JsonElement t = await WaitForAsync(_owner.Client, _planId, "ready");

        /* SEND TO TRACKING IS NOT BUILT YET (G01). It will copy the Tracking-shaped map: the AO config
         * and the five feature lists, which MapFeatureTests pins to Tracking's columns. So the claim
         * "the trace is not sent" is checked where it can be today: none of those carries it, and a
         * trace adds no row to any of their tables. */
        string[] tracking = ["ao-config", "routes", "zones", "structures", "streets", "pois", "summary", "player"];
        foreach (string path in tracking)
        {
            string body = await _owner.Client.GetStringAsync($"api/plans/{_planId}/map/{path}");
            body.Should().NotContainEquivalentOf("trace", path).And.NotContain("kestrel-field-map", path).And.NotContain(t.GetProperty("id").GetString()!, path);
        }
        (await _f.DbAsync(async db =>
            await db.MapPois.CountAsync(x => x.FactionPlanId == _planId) + await db.MapZones.CountAsync(x => x.FactionPlanId == _planId)
            + await db.MapRoutes.CountAsync(x => x.FactionPlanId == _planId) + await db.MapStructures.CountAsync(x => x.FactionPlanId == _planId)
            + await db.MapStreetLabels.CountAsync(x => x.FactionPlanId == _planId)
            + (await db.FactionPlans.Where(p => p.Id == _planId).Select(p => p.AoBoundaryGeoJson).SingleAsync() is null ? 0 : 1)))
            .Should().Be(0);

        // The send check lists it as not sent (#1031's map rows, which G01 reads).
        JsonElement check = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/map/check");
        check.GetProperty("notSent").EnumerateArray().Select(n => n.GetString()).Should().Contain("The trace layer: kestrel-field-map.png");

        // Planning only: a player is refused the layer, its image and its tiles. The owner is the control.
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        foreach (string path in new[] { "", "/image", $"/tiles/{t.GetProperty("maxZoom").GetInt32()}/0/0.png" })
        {
            (await player.Client.GetAsync(P(path))).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
            (await _owner.Client.GetAsync(P(path))).IsSuccessStatusCode.Should().BeTrue(path);
        }
    }

    [Fact]
    public async Task Removing_the_layer_deletes_its_files()
    {
        (await UploadAsync(_owner.Client, _planId, RedBluePng(), "map.png")).EnsureSuccessStatusCode();
        JsonElement t = await WaitForAsync(_owner.Client, _planId, "needsPins");
        string dir = Path.Combine(_f.FilesRoot, "plans", _planId.ToString(), t.GetProperty("id").GetString()!);
        Directory.Exists(dir).Should().BeTrue("the control: the files are there first");

        (await _owner.Client.DeleteAsync(P())).StatusCode.Should().Be(HttpStatusCode.NoContent);
        Directory.Exists(dir).Should().BeFalse();
        (await _owner.Client.GetAsync(P())).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }
}

/// <summary>
/// The time limit (#1029). A rasterizer that takes 10 s stands in for a hostile PDF; the limit is
/// 1 s. The layer must fail with the time-limit message, and the API must answer meanwhile.
/// </summary>
public class TraceTimeLimitTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    private sealed class SlowRasterizer : ITraceRasterizer
    {
        public TracePage Render(byte[] source)
        {
            Thread.Sleep(TimeSpan.FromSeconds(10));
            return new TracePage([0xFF, 0xD8, 0xFF], 1, 1);
        }
    }

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Trace:RenderSeconds"] = "1" },
            services => { services.RemoveAll<ITraceRasterizer>(); services.AddSingleton<ITraceRasterizer, SlowRasterizer>(); });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    [Fact]
    public async Task A_render_that_runs_too_long_fails_and_the_server_keeps_answering()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        (await TraceLayerTests.UploadAsync(owner.Client, planId, TraceLayerTests.RedBluePdf(), "slow.pdf")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{planId}/map/trace")).GetProperty("status").GetString().Should().Be("converting");

        JsonElement t = await TraceLayerTests.WaitForAsync(owner.Client, planId, "failed", "needsPins");
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(8), "the limit is 1 s and the render takes 10 s");
        t.GetProperty("status").GetString().Should().Be("failed");
        t.GetProperty("error").GetString().Should().Be("The file took too long to open (over 1 s). Export the map again, or upload it as a PNG or JPEG.");
    }
}

/// <summary>
/// The cap on running renders (#1173 review). A render past its time limit is abandoned, but a
/// native PDFium call cannot be stopped, so its thread keeps the CPU. This rasterizer never returns
/// until the test lets it go: the first upload hangs one render, and a second upload must NOT start
/// another one. It is refused as busy instead.
/// </summary>
public class TraceRenderCapTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private readonly HungRasterizer _hung = new();

    private sealed class HungRasterizer : ITraceRasterizer
    {
        public readonly ManualResetEventSlim Release = new(false);
        private int _started;
        public int Started => Volatile.Read(ref _started);

        public TracePage Render(byte[] source)
        {
            Interlocked.Increment(ref _started);
            Release.Wait();   // stands in for a native call that does not return
            return new TracePage([0xFF, 0xD8, 0xFF], 1, 1);
        }
    }

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Trace:RenderSeconds"] = "1" },
            services => { services.RemoveAll<ITraceRasterizer>(); services.AddSingleton<ITraceRasterizer>(_hung); });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _hung.Release.Set();   // let the parked thread end, so it does not outlive the test
        await _f.DisposeAsync();
    }

    [Fact]
    public async Task A_hung_render_holds_its_slot_so_a_second_upload_does_not_start_another()
    {
        (Person owner, Guid planA) = await _f.NewPlanAsync();
        (Person other, Guid planB) = await _f.NewPlanAsync();

        (await TraceLayerTests.UploadAsync(owner.Client, planA, TraceLayerTests.RedBluePdf(), "hangs.pdf")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        JsonElement a = await TraceLayerTests.WaitForAsync(owner.Client, planA, "failed", "needsPins");
        a.GetProperty("error").GetString().Should().StartWith("The file took too long to open");
        _hung.Started.Should().Be(1, "the control: the first render did start, and it is still running");

        (await TraceLayerTests.UploadAsync(other.Client, planB, TraceLayerTests.RedBluePdf(), "next.pdf")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        JsonElement b = await TraceLayerTests.WaitForAsync(other.Client, planB, "failed", "needsPins");
        b.GetProperty("error").GetString().Should().Be(MilsimPlanning.Api.Maps.TraceRenderGate.BusyMessage);
        _hung.Started.Should().Be(1, "a second hung render must not be started while the first still runs");

        // Once the stuck render really ends, its slot comes back and the next upload renders.
        _hung.Release.Set();
        DateTime until = DateTime.UtcNow.AddSeconds(10);
        while (_f.Services.GetRequiredService<MilsimPlanning.Api.Maps.TraceRenderGate>().InFlight > 0 && DateTime.UtcNow < until) await Task.Delay(50);
        (await TraceLayerTests.UploadAsync(other.Client, planB, TraceLayerTests.RedBluePdf(), "again.pdf")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await TraceLayerTests.WaitForAsync(other.Client, planB, "failed", "needsPins")).GetProperty("status").GetString().Should().Be("needsPins");
        _hung.Started.Should().Be(2);
    }
}
