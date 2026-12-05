using FluentAssertions;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// ADVERSARIAL REVIEW M11. A ticketing export often lays out an order as a merged band -- "Buyer" over two
/// columns, "Attendee" over two -- and a merged cell arrives as one filled cell followed by blanks. The band
/// therefore looked like the header row all by itself, the real header row became a player called "Name",
/// and the blank-headed columns were matched by their VALUES in file order, so the buyer's address landed in
/// Email and the attendee's in BuyerEmail. Luis Ruiz was given Dana's address as his own.
/// </summary>
public class MergedHeaderTests
{
    private static ImportPreview Parse()
    {
        using var stream = File.OpenRead(XlsxBuilder.WithMergedBandHeader());
        return ImportEngine.Parse(stream, "orders.xlsx", new ImportOptions());
    }

    [Fact]
    public void The_two_header_rows_are_combined_into_real_column_names()
    {
        var names = Parse().Columns.Select(c => c.SourceColumn).ToList();

        names.Should().Contain("Buyer Name");
        names.Should().Contain("Buyer Email");
        names.Should().Contain("Attendee Name");
        names.Should().Contain("Attendee Email");
    }

    [Fact]
    public void The_header_row_does_not_become_a_player()
    {
        Parse().Players.Should().NotContain(p => p.Name == "Name" || p.Name == "Email");
    }

    [Fact]
    public void The_attendee_is_the_player_and_the_buyer_is_not()
    {
        var preview = Parse();

        preview.Players.Select(p => p.Name).Should().Equal("Luis Ruiz", "Ana Ruiz");
        preview.Players.Should().NotContain(p => p.Name == "Dana Ruiz", "Dana paid; she is not playing");
    }

    [Fact]
    public void The_attendee_keeps_his_own_address_and_not_the_buyers()
    {
        var luis = Parse().Players.Single(p => p.Name == "Luis Ruiz");

        luis.Email.Should().Be("luis@example.com");
        luis.Email.Should().NotBe("dana@example.com", "that is the payer's address");
    }

    [Fact]
    public void An_attendee_with_no_address_is_a_place_to_claim_not_the_buyer()
    {
        // B2 and M11 together: Ana has no address of her own, so she is a place to claim, and Dana's
        // address is kept only as the leader's contact hint.
        var ana = Parse().Players.Single(p => p.Name == "Ana Ruiz");

        ana.Email.Should().BeNull();
        ana.IsPlaceToClaim.Should().BeTrue();
        ana.BuyerEmail.Should().Be("dana@example.com");
    }

    [Fact]
    public void A_normal_single_row_header_is_untouched()
    {
        // The counter-check: band detection must not fire on an ordinary sheet.
        using var stream = File.OpenRead(XlsxBuilder.WithTypedCells());
        var preview = ImportEngine.Parse(stream, "typed.xlsx", new ImportOptions());

        preview.Columns.Select(c => c.SourceColumn).Should().Contain("Attendee Name");
        preview.Players.Should().ContainSingle().Which.Name.Should().Be("Ava Brennan");
    }
}
