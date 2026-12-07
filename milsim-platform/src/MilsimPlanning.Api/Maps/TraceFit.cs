using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Maps;

/// <summary>One pin: a spot on the field map (image pixels) and the same spot on Satellite.</summary>
public sealed record TracePin(double X, double Y, int LatE7, int LonE7);

/// <summary>
/// The three-pin fit (#1029). Three pins fix an affine map from the image to Web Mercator exactly:
/// it moves, turns, scales and shears the image, which is what a scanned or exported field map needs.
/// Over an airsoft field (a few km) Mercator is flat enough that an affine fit in it is as good as
/// the pins are.
///
/// <para>Coordinates are "world pixels" at zoom 0 (the world is 256 wide), so the tile at zoom z is
/// the same numbers times 2^z. Everything is double: at zoom 18 a world pixel is about 67 million,
/// past what a float holds exactly.</para>
///
/// <para><b>WHAT IS REFUSED, AND WHY.</b> Pins nearly in a line fix nothing across the line. A fit
/// that flips the image means two pins were swapped. A fit that stretches one way more than 3 to 1 is
/// not a map on paper, it is a wrong pin. Each refusal says which, so the leader can fix the pin.</para>
/// </summary>
public sealed class TraceFit
{
    /// <summary>World pixel (zoom 0) = [A B C; D E F] · (image x, image y, 1).</summary>
    public double A { get; }
    public double B { get; }
    public double C { get; }
    public double D { get; }
    public double E { get; }
    public double F { get; }

    private TraceFit(double a, double b, double c, double d, double e, double f) => (A, B, C, D, E, F) = (a, b, c, d, e, f);

    public const double MaxStretch = 3.0;

    public static TraceFit Solve(IReadOnlyList<TracePin> pins, int imageWidth, int imageHeight)
    {
        if (pins.Count != 3) throw Problems.Invalid("needThreePins", "Place exactly three pins.");
        foreach (TracePin p in pins)
        {
            if (p.X < 0 || p.Y < 0 || p.X > imageWidth || p.Y > imageHeight)
                throw Problems.Invalid("pinOffImage", "A pin is outside the field map.");
            if (p.LatE7 is < -850_000_000 or > 850_000_000 || p.LonE7 is < -1_800_000_000 or > 1_800_000_000)
                throw Problems.Invalid("badPosition", "A pin is not on the map.");
        }

        (double x1, double y1, double x2, double y2, double x3, double y3) = (pins[0].X, pins[0].Y, pins[1].X, pins[1].Y, pins[2].X, pins[2].Y);
        double det = (x2 - x1) * (y3 - y1) - (x3 - x1) * (y2 - y1);
        // Twice the triangle's area. Under 2% of the image means the pins are close to a line.
        if (Math.Abs(det) < 0.04 * imageWidth * imageHeight)
            throw Problems.Invalid("pinsInLine", "The three pins are almost in a line. Spread them out, for example near three corners.");

        (double u1, double v1) = World(pins[0]);
        (double u2, double v2) = World(pins[1]);
        (double u3, double v3) = World(pins[2]);

        // Solve u = A x + B y + C (and v the same) through the three pins (Cramer's rule).
        static (double, double, double) Row(double det, double x1, double y1, double x2, double y2, double x3, double y3, double w1, double w2, double w3)
        {
            double a = ((w2 - w1) * (y3 - y1) - (w3 - w1) * (y2 - y1)) / det;
            double b = ((x2 - x1) * (w3 - w1) - (x3 - x1) * (w2 - w1)) / det;
            return (a, b, w1 - a * x1 - b * y1);
        }
        (double A, double B, double C) = Row(det, x1, y1, x2, y2, x3, y3, u1, u2, u3);
        (double D, double E, double F) = Row(det, x1, y1, x2, y2, x3, y3, v1, v2, v3);

        // Image y grows down and world y grows down, so a map the right way round has a positive determinant.
        double linear = A * E - B * D;
        if (linear <= 0)
            throw Problems.Invalid("pinsMirrored", "The pins would flip the map over. Check that each pin on Satellite matches the same pin on the field map.");
        (double big, double small) = SingularValues(A, B, D, E);
        if (small <= 0 || big / small > MaxStretch)
            throw Problems.Invalid("pinsDoNotFit", "The pins stretch the field map more than 3 to 1. Check each pair of pins.");

        return new TraceFit(A, B, C, D, E, F);
    }

    /// <summary>World pixels at zoom 0 of a pin's position.</summary>
    public static (double U, double V) World(TracePin p) => World(p.LatE7 / 1e7, p.LonE7 / 1e7);

    public static (double U, double V) World(double lat, double lon)
    {
        double u = (lon + 180.0) / 360.0 * 256.0;
        double r = Math.Clamp(lat, -MapPackService.MercatorLatLimit, MapPackService.MercatorLatLimit) * Math.PI / 180.0;
        double v = (1.0 - Math.Log(Math.Tan(r) + 1.0 / Math.Cos(r)) / Math.PI) / 2.0 * 256.0;
        return (u, v);
    }

    public static (double Lat, double Lon) LatLon(double u, double v)
    {
        double lon = u / 256.0 * 360.0 - 180.0;
        double n = Math.PI - 2.0 * Math.PI * v / 256.0;
        double lat = 180.0 / Math.PI * Math.Atan(Math.Sinh(n));
        return (lat, lon);
    }

    /// <summary>Where an image pixel lands, in world pixels at zoom 0.</summary>
    public (double U, double V) Apply(double x, double y) => (A * x + B * y + C, D * x + E * y + F);

    /// <summary>World pixels at zoom 0 per image pixel (the geometric mean of the two directions).</summary>
    public double Scale => Math.Sqrt(Math.Abs(A * E - B * D));

    private static (double Big, double Small) SingularValues(double a, double b, double c, double d)
    {
        double s1 = a * a + b * b + c * c + d * d;
        double s2 = Math.Sqrt(Math.Pow(a * a + b * b - c * c - d * d, 2) + 4 * Math.Pow(a * c + b * d, 2));
        return (Math.Sqrt((s1 + s2) / 2), Math.Sqrt(Math.Max(0, (s1 - s2) / 2)));
    }
}
