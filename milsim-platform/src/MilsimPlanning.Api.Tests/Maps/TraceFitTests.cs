using FluentAssertions;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Maps;

namespace MilsimPlanning.Api.Tests.Maps;

/// <summary>
/// The three-pin fit (#1029), without a server. THE FIXTURE IS A FIELD MAP WITH A KNOWN TRUTH: a
/// 2000 x 1400 px scan at about 2 m a pixel, turned 8 degrees, over the Kestrel AO. The pins are
/// placed with a human's error (up to 2 px off), and the fit is "usable" when a fourth spot, not
/// pinned, lands within 10 m of where it really is. 10 m is a tenth of a 100 m grid square.
/// </summary>
public class TraceFitTests
{
    private const double Lat0 = 30.25, Lon0 = -97.75, MetersPerPx = 2.0, TurnDeg = 8.0;
    private const int W = 2000, H = 1400;

    /// <summary>World pixels (zoom 0) per meter at the fixture's latitude.</summary>
    private static readonly double PxPerMeter = 256.0 / (40_075_016.686 * Math.Cos(Lat0 * Math.PI / 180));

    /// <summary>Where an image pixel of the fixture really is.</summary>
    private static (double Lat, double Lon) Truth(double x, double y)
    {
        (double u0, double v0) = TraceFit.World(Lat0, Lon0);
        double t = TurnDeg * Math.PI / 180, k = MetersPerPx * PxPerMeter;
        double dx = x - W / 2.0, dy = y - H / 2.0;
        return TraceFit.LatLon(u0 + k * (Math.Cos(t) * dx - Math.Sin(t) * dy), v0 + k * (Math.Sin(t) * dx + Math.Cos(t) * dy));
    }

    private static TracePin Pin(double x, double y, double ex = 0, double ey = 0)
    {
        (double lat, double lon) = Truth(x, y);
        return new TracePin(x + ex, y + ey, (int)Math.Round(lat * 1e7), (int)Math.Round(lon * 1e7));
    }

    private static double MetersOff(TraceFit fit, double x, double y)
    {
        (double u, double v) = fit.Apply(x, y);
        (double tu, double tv) = TraceFit.World(Truth(x, y).Lat, Truth(x, y).Lon);
        return Math.Sqrt((u - tu) * (u - tu) + (v - tv) * (v - tv)) / PxPerMeter;
    }

    [Fact]
    public void Exact_pins_put_an_unpinned_spot_where_it_is()
    {
        TraceFit fit = TraceFit.Solve([Pin(150, 120), Pin(1850, 200), Pin(900, 1300)], W, H);
        MetersOff(fit, 1800, 1250).Should().BeLessThan(0.5);
        (fit.Scale / PxPerMeter).Should().BeApproximately(MetersPerPx, 0.01);
    }

    [Theory]
    [InlineData(2, -2, 1, 2, -2, -1)]
    [InlineData(-2, 2, -2, -1, 2, 2)]
    [InlineData(1.5, 1.5, -1.5, -1.5, 2, -2)]
    public void Pins_off_by_two_pixels_still_give_a_usable_fit(double e1x, double e1y, double e2x, double e2y, double e3x, double e3y)
    {
        TraceFit fit = TraceFit.Solve([Pin(150, 120, e1x, e1y), Pin(1850, 200, e2x, e2y), Pin(900, 1300, e3x, e3y)], W, H);
        foreach ((double x, double y) in new[] { (1800.0, 1250.0), (100.0, 1350.0), (1000.0, 700.0), (1990.0, 10.0) })
            MetersOff(fit, x, y).Should().BeLessThan(10, $"spot ({x}, {y})");
    }

    [Fact]
    public void Pins_in_a_line_are_refused()
    {
        Action act = () => TraceFit.Solve([Pin(100, 100), Pin(1000, 700), Pin(1900, 1300)], W, H);
        act.Should().Throw<ApiProblemException>().Which.Reason.Should().Be("pinsInLine");
    }

    [Fact]
    public void Two_swapped_pins_are_refused_as_a_mirror()
    {
        TracePin a = Pin(150, 120), b = Pin(1850, 200), c = Pin(900, 1300);
        // The image spots stay; the map spots of b and c are swapped, as a leader who clicked out of order would.
        Action act = () => TraceFit.Solve([a, b with { LatE7 = c.LatE7, LonE7 = c.LonE7 }, c with { LatE7 = b.LatE7, LonE7 = b.LonE7 }], W, H);
        act.Should().Throw<ApiProblemException>().Which.Reason.Should().Be("pinsMirrored");
    }

    [Fact]
    public void A_fit_stretched_more_than_three_to_one_is_refused()
    {
        TracePin a = Pin(150, 120), b = Pin(1850, 200), c = Pin(900, 1300);
        // Move c's map spot most of the way toward a's: the image squashes flat one way.
        var squashed = c with { LatE7 = a.LatE7 + (c.LatE7 - a.LatE7) / 6, LonE7 = a.LonE7 + (c.LonE7 - a.LonE7) / 6 };
        Action act = () => TraceFit.Solve([a, b, squashed], W, H);
        act.Should().Throw<ApiProblemException>().Which.Reason.Should().Be("pinsDoNotFit");
    }

    [Fact]
    public void A_pin_off_the_image_is_refused()
    {
        Action act = () => TraceFit.Solve([Pin(150, 120), Pin(2100, 200), Pin(900, 1300)], W, H);
        act.Should().Throw<ApiProblemException>().Which.Reason.Should().Be("pinOffImage");
    }
}
