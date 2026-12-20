using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace MilsimPlanning.Api.Share;

/// <summary>
/// The card Facebook, Messenger and iMessage draw beside a shared link (#1004).
///
/// <para>WHY THIS IS HAND WRITTEN. A PNG of flat bands needs a deflate stream and four chunks,
/// which is about sixty lines. The alternative was a native imaging library in a codebase the
/// client owns, for one picture with no text in it. That is a dependency, a licence and a set of
/// native binaries in the container, and it buys nothing here.</para>
///
/// <para>THERE IS NO TEXT IN THE IMAGE, and that is deliberate. Facebook, Messenger and iMessage
/// all draw og:title and og:description beside the picture, so burning the words in would repeat
/// them, and it would need a font rasteriser, which is the dependency this avoids.</para>
///
/// <para>#1149 reopened that for a side with an AO: <see cref="MapCardImage"/> draws the C04 board's
/// map card with words on it. This flat card stays as its fallback, for a side with no map yet and for
/// any time the map cannot be drawn.</para>
/// </summary>
public static class PreviewImage
{
    /* The size every scraper expects. Facebook crops anything else, and a cropped card is the
     * most common way a link preview looks broken. */
    public const int Width = 1200;
    public const int Height = 630;

    /// <summary>A card in the side's own color, with a darker base and a bright bar.</summary>
    public static byte[] Png(string sideColorHex)
    {
        (byte r, byte g, byte b) = ParseHex(sideColorHex);

        /* THE MARK, from public/favicon.svg, in its own 32 unit box: six dots in a triangle.
         * A card with nothing on it reads as a broken image in a feed, which is worse than no
         * card at all. These are the real coordinates, not an invented mark: a logo that is
         * nearly right is worse than none. */
        (double cx, double cy)[] dots =
        [
            (16, 9),
            (12, 15.5), (20, 15.5),
            (8, 22), (16, 22), (24, 22),
        ];
        const double Scale = 14.0;             // 32 units becomes 448 px
        const double Radius = 2.2 * Scale;
        double originX = (Width / 2.0) - (16 * Scale);
        double originY = (Height * 0.62) - (16 * Scale);

        var pixels = new byte[Height * (1 + Width * 3)];
        int i = 0;
        for (int y = 0; y < Height; y++)
        {
            pixels[i++] = 0;   // the filter byte for this row: none
            /* A band of the side color across the top third, then a dark field. A leader
             * recognises their own side by its color before they read anything. */
            bool band = y < Height / 3;
            for (int x = 0; x < Width; x++)
            {
                bool onMark = false;
                if (!band)
                {
                    foreach ((double dx, double dy) in dots)
                    {
                        double px = originX + (dx * Scale);
                        double py = originY + (dy * Scale);
                        if (((x - px) * (x - px)) + ((y - py) * (y - py)) <= Radius * Radius)
                        {
                            onMark = true;
                            break;
                        }
                    }
                }

                if (band) { pixels[i++] = r; pixels[i++] = g; pixels[i++] = b; }
                else if (onMark) { pixels[i++] = 0xC6; pixels[i++] = 0xF2; pixels[i++] = 0x8A; }
                else { pixels[i++] = 0x11; pixels[i++] = 0x14; pixels[i++] = 0x18; }
            }
        }

        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), Height);
        ihdr[8] = 8;    // 8 bits per channel
        ihdr[9] = 2;    // truecolour, no alpha
        WriteChunk(png, "IHDR", ihdr);

        using var deflated = new MemoryStream();
        using (var z = new ZLibStream(deflated, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(pixels);
        }
        WriteChunk(png, "IDAT", deflated.ToArray());
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static (byte, byte, byte) ParseHex(string hex)
    {
        /* A plan with no colour, or a bad one, must still produce a card. A missing picture is
         * how a shared link looks broken, and the leader cannot tell why. */
        string h = (hex ?? "").TrimStart('#');
        if (h.Length != 6 || !System.Text.RegularExpressions.Regex.IsMatch(h, "^[0-9a-fA-F]{6}$"))
        {
            return (0x2E, 0xC4, 0xB6);   // the BLUFOR teal
        }
        return (
            Convert.ToByte(h[..2], 16),
            Convert.ToByte(h.Substring(2, 2), 16),
            Convert.ToByte(h.Substring(4, 2), 16));
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);

        byte[] typeAndData = [.. Encoding.ASCII.GetBytes(type), .. data];
        s.Write(typeAndData);

        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typeAndData));
        s.Write(crc);
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
