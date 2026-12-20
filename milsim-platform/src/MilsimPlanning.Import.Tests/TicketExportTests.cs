using FluentAssertions;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// The C03 acceptance test, in full: a 300-row ticket export filters to 164 BLUFOR rows, one buyer with three
/// attendee tickets becomes three players, and payment columns are dropped before storage and never written.
/// </summary>
public class TicketExportTests
{
    private static ImportOptions BluforOnly => new() { SideFilter = "BLUFOR" };

    private static ImportPreview Parse() =>
        ImportEngine.Parse(Fixtures.Open("kestrel-ridge-tickets.csv"), "kestrel-ridge-tickets.csv", BluforOnly);

    [Fact]
    public void Reads_all_300_rows_and_keeps_the_164_on_our_side()
    {
        var preview = Parse();

        preview.IsFatal.Should().BeFalse();
        preview.SourceKind.Should().Be(ImportSourceKind.TicketExport);
        preview.Summary.SourceRowCount.Should().Be(300);
        preview.Summary.AfterSideFilter.Should().Be(164);
        preview.Players.Should().HaveCount(164);
    }

    [Fact]
    public void Splits_the_164_into_144_with_an_email_and_20_places_to_claim()
    {
        var preview = Parse();

        // 144 + 20, not 147 + 17. The board's own numbers were written when the buyer's address was
        // thought to stand in for an attendee who had none; it never does, so the three rows that were
        // borrowing it are places to claim like any other row with no address of its own.
        // Wolf 2026-12-05: "use 144 + 20, and I'll get the design numbers corrected."
        preview.Summary.WithEmail.Should().Be(144);
        preview.Summary.PlacesToClaim.Should().Be(20);
        preview.Players.Count(p => p.IsPlaceToClaim).Should().Be(20);

        // The two together still account for every row on our side.
        (preview.Summary.WithEmail + preview.Summary.PlacesToClaim).Should().Be(164);
    }

    [Fact]
    public void One_buyer_with_three_attendee_tickets_becomes_three_players()
    {
        var preview = Parse();

        var trio = preview.Players.Where(p => p.TicketNumber == "TK-10188").ToList();

        trio.Should().HaveCount(3, "three attendee tickets are three people, not one order");
        trio.Select(p => p.Name).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void The_buyers_address_is_never_written_onto_an_attendee()
    {
        var preview = Parse();

        // Board C03: "we never use the buyer's email for them". Dara Hollis paid for three tickets and
        // is not a player. If her address were copied onto the three attendees, all three would collide
        // on Tracking's unique (EventId, Email), the three would fold into one, and Dara -- who is not
        // playing -- could claim all three places (ADVERSARIAL REVIEW B2).
        preview.Players.Should().NotContain(p => p.Email == "dara.hollis@example.com");

        var trio = preview.Players.Where(p => p.TicketNumber == "TK-10188").ToList();
        trio.Should().AllSatisfy(p =>
        {
            p.Email.Should().BeNull("an attendee who gave no address has none");
            p.IsPlaceToClaim.Should().BeTrue();
            p.BuyerEmail.Should().Be("dara.hollis@example.com", "kept beside the row for the leader only");
        });
    }

    [Fact]
    public void No_two_players_share_an_email_so_the_send_cannot_collide()
    {
        var preview = Parse();

        // Tracking has a unique (EventId, Email). Anything that hands two players one address breaks
        // the send, so this holds over the whole fixture rather than only the trio.
        var emails = preview.Players.Where(p => p.Email is not null).Select(p => p.Email).ToList();

        emails.Should().HaveCount(144);
        emails.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Payment_and_address_columns_are_refused_on_purpose()
    {
        var preview = Parse();

        var refused = preview.Columns
            .Where(c => c.Field == RosterField.DoNotImport)
            .Select(c => c.SourceColumn)
            .ToList();

        refused.Should().Contain(["Price", "Card", "Billing Address", "Quantity"]);

        // And the refusal is deliberate, not a shrug: the engine is sure about these.
        preview.Columns
            .Where(c => c.SourceColumn is "Price" or "Card" or "Billing Address")
            .Should().AllSatisfy(c => c.Confidence.Should().Be(MatchConfidence.High));
    }

    [Fact]
    public void No_player_carries_a_price_a_card_or_an_address_in_any_field()
    {
        var preview = Parse();

        foreach (var player in preview.Players)
        {
            var everything = string.Join(" | ", new[]
            {
                player.Name, player.Email, player.Callsign, player.DiscordName,
                player.Team, player.TicketType, player.TicketNumber, player.Phone,
            });

            everything.Should().NotContain("4242");
            everything.Should().NotContain("95.00");
            everything.Should().NotContain("Example Road");
        }
    }

    [Fact]
    public void The_attendee_name_is_used_not_the_buyer_name()
    {
        var preview = Parse();

        var trio = preview.Players.Where(p => p.TicketNumber == "TK-10188").ToList();
        trio.Select(p => p.Name).Should().NotContain("Dara Hollis",
            "the person who paid is not automatically a player");
    }

    [Fact]
    public void Columns_are_matched_with_confidence_for_the_match_columns_screen()
    {
        var preview = Parse();

        preview.Columns.Single(c => c.SourceColumn == "Attendee Name").Field.Should().Be(RosterField.Name);
        preview.Columns.Single(c => c.SourceColumn == "Attendee Email").Field.Should().Be(RosterField.Email);
        preview.Columns.Single(c => c.SourceColumn == "Buyer Email").Field.Should().Be(RosterField.BuyerEmail);
        preview.Columns.Single(c => c.SourceColumn == "Callsign").Field.Should().Be(RosterField.Callsign);
        preview.Columns.Single(c => c.SourceColumn == "Team").Field.Should().Be(RosterField.Team);
        preview.Columns.Single(c => c.SourceColumn == "Ticket Type").Field.Should().Be(RosterField.TicketType);

        preview.Columns.Single(c => c.SourceColumn == "Attendee Name")
            .ExampleValues.Should().NotBeEmpty("R03 shows example values next to each guess");
    }

    [Fact]
    public void Without_a_side_filter_every_row_is_kept()
    {
        using var stream = Fixtures.Open("kestrel-ridge-tickets.csv");
        var preview = ImportEngine.Parse(stream, "kestrel-ridge-tickets.csv", new ImportOptions());

        preview.Summary.AfterSideFilter.Should().Be(300);
        preview.Players.Should().HaveCount(300);
    }

    [Theory]
    [InlineData("Blue")]
    [InlineData("blufor")]
    [InlineData("BLUE FORCE")]
    public void Side_synonyms_select_the_same_164(string filter)
    {
        using var stream = Fixtures.Open("kestrel-ridge-tickets.csv");
        var opts = new ImportOptions { SideFilter = filter };
        var preview = ImportEngine.Parse(stream, "kestrel-ridge-tickets.csv", opts);

        preview.Summary.AfterSideFilter.Should().Be(164);
    }

    [Theory]
    [InlineData("BLUFOR", 164)]
    [InlineData("Blue Force", 164)]
    [InlineData("OPFOR", 136)]
    [InlineData(null, 0)]
    public void A_known_side_in_the_synonyms_selects_that_side(string? playsAs, int expected)
    {
        // #1374: the filter is the side's own short name, which the Team column never says. The side's
        // known side comes in as a synonym, in any of its spellings.
        using var stream = Fixtures.Open("kestrel-ridge-tickets.csv");
        var opts = new ImportOptions
        {
            SideFilter = "WAS",
            SideSynonyms = new[] { "Wolf Acceptance Side", "WAS", playsAs }.OfType<string>().ToList(),
        };
        var preview = ImportEngine.Parse(stream, "kestrel-ridge-tickets.csv", opts);

        preview.Summary.SourceRowCount.Should().Be(300);
        preview.Summary.AfterSideFilter.Should().Be(expected);
    }

    [Theory]
    [InlineData("Task Force Raven", null)]
    [InlineData("blue force", "BLUFOR")]
    [InlineData("Red Team", "OPFOR")]
    [InlineData("Militia", "GREEN")]
    [InlineData(null, null)]
    public void Known_side_of_a_name(string? name, string? expected) =>
        MilsimPlanning.Import.Rules.SideMatcher.KnownSideOf(name).Should().Be(expected);

    [Fact]
    public void The_same_data_as_a_real_xlsx_gives_the_same_answer()
    {
        var xlsx = XlsxBuilder.FromCsv(Fixtures.Path("kestrel-ridge-tickets.csv"));
        try
        {
            using var stream = File.OpenRead(xlsx);
            var preview = ImportEngine.Parse(stream, "kestrel-ridge-tickets.xlsx", BluforOnly);

            preview.IsFatal.Should().BeFalse();
            preview.Summary.AfterSideFilter.Should().Be(164);
            preview.Summary.WithEmail.Should().Be(144);
            preview.Summary.PlacesToClaim.Should().Be(20);
            preview.Players.Count(p => p.TicketNumber == "TK-10188").Should().Be(3);
        }
        finally
        {
            File.Delete(xlsx);
        }
    }
}
