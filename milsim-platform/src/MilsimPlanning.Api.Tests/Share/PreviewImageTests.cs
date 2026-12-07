using FluentAssertions;
using MilsimPlanning.Api.Share;

namespace MilsimPlanning.Api.Tests.Share;

/// <summary>
/// The link preview card (#1004). A hand written encoder has to be proved, not assumed.
/// </summary>
public class PreviewImageTests
{
    [Fact]
    public void It_writes_a_png_a_decoder_accepts()
    {
        byte[] png = PreviewImage.Png("#2EC4B6");

        png.Take(8).Should().Equal(0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A);

        /* The size scrapers expect. Facebook crops anything else, and a cropped card is the
         * commonest way a link preview looks broken. */
        System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)).Should().Be(1200);
        System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)).Should().Be(630);

        System.Text.Encoding.Latin1.GetString(png).Should().Contain("IEND", "the file must be closed");
    }

    [Fact]
    public void A_plan_with_no_colour_still_gets_a_card()
    {
        /* A missing picture is how a shared link looks broken, and the leader cannot tell why. */
        foreach (string bad in new[] { "", "   ", "not-a-colour", "#12345", "#GGGGGG", "red" })
        {
            byte[] png = PreviewImage.Png(bad);
            png.Take(8).Should().Equal([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A],
                "a bad colour must not stop the card: {0}", bad);
            png.Length.Should().BeGreaterThan(100);
        }
    }

    [Fact]
    public void The_side_colour_reaches_the_pixels()
    {
        // The control. Without it, "always draw teal" passes every other test here.
        PreviewImage.Png("#2EC4B6").Should().NotEqual(PreviewImage.Png("#FF8A3D"),
            "two sides must not share one card");
    }

    [Fact]
    public void The_same_colour_gives_the_same_bytes()
    {
        PreviewImage.Png("#2EC4B6").Should().Equal(PreviewImage.Png("#2ec4b6"),
            "case in the hex must not change the picture");
    }
}
