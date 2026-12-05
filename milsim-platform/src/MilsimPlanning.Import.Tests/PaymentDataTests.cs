using System.Text.Json;
using FluentAssertions;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// ADVERSARIAL REVIEW M2. "Payment columns are dropped before storage and never written" has to hold for
/// the preview object too, because that is exactly what the API hands to the browser and what the
/// import_roster MCP tool hands to a model. Checking the players alone cannot see this defect: the card
/// numbers were never on a player, they were in ColumnMapping.ExampleValues.
/// </summary>
public class PaymentDataTests
{
    private static ImportPreview Parse() =>
        ImportEngine.Parse(Fixtures.Open("kestrel-ridge-tickets.csv"), "kestrel-ridge-tickets.csv",
            new ImportOptions { SideFilter = "BLUFOR" });

    [Fact]
    public void The_whole_serialized_preview_carries_no_card_price_or_address()
    {
        var json = JsonSerializer.Serialize(Parse());

        json.Should().NotContain("4242", "a card number must not leave the library");
        json.Should().NotContain("95.00", "a price must not leave the library");
        json.Should().NotContain("Example Road", "a billing address must not leave the library");
    }

    [Fact]
    public void A_locked_column_shows_the_leader_no_example_values()
    {
        var preview = Parse();

        foreach (var name in new[] { "Price", "Card", "Billing Address" })
        {
            var column = preview.Columns.Single(c => c.SourceColumn == name);
            column.IsLocked.Should().BeTrue();
            column.ExampleValues.Should().BeEmpty($"{name} is locked, so its values are not shown");
        }
    }

    [Fact]
    public void A_column_the_leader_may_map_still_shows_examples()
    {
        // The counter-check: if locking withheld every column's values, the test above would pass while
        // the Match columns screen became useless.
        var preview = Parse();

        var attendee = preview.Columns.Single(c => c.SourceColumn == "Attendee Name");
        attendee.IsLocked.Should().BeFalse();
        attendee.ExampleValues.Should().NotBeEmpty();
    }

    [Fact]
    public void An_override_cannot_map_a_card_column_onto_a_player_field()
    {
        var preview = Parse();

        var applied = ImportEngine.Apply(preview, new MappingOverrides
        {
            ByName = new Dictionary<string, RosterField>(StringComparer.OrdinalIgnoreCase)
            {
                ["Card"] = RosterField.Callsign,
            },
        });

        applied.Columns.Single(c => c.SourceColumn == "Card").Field.Should().Be(RosterField.DoNotImport);
        applied.Issues.Should().Contain(i => i.Kind == RowIssueKind.LockedColumn);
        applied.Players.Should().NotContain(p => p.Callsign != null && p.Callsign.Contains("4242"));

        JsonSerializer.Serialize(applied).Should().NotContain("4242");
    }

    [Fact]
    public void Email_address_is_not_locked_even_though_it_contains_the_word_address()
    {
        // The reason the ordering in ColumnMatcher matters: "Email Address" is the header Google Forms
        // writes on every export, and a fragment blocklist containing "address" would eat it.
        const string text = "Full name,Email Address\nAva Brennan,ava@example.com\n";

        var preview = ImportEngine.ParseText(text, "form.csv", new ImportOptions());
        var column = preview.Columns.Single(c => c.SourceColumn == "Email Address");

        column.IsLocked.Should().BeFalse();
        column.Field.Should().Be(RosterField.Email);
        preview.Players.Single().Email.Should().Be("ava@example.com");
    }
}
