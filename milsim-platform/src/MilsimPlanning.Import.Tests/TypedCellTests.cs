using FluentAssertions;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// ADVERSARIAL REVIEW m12. Every other xlsx fixture writes its cells as strings, so the numeric and date
/// branches of CellToString were never run by any test. A real export stores an order number as a number,
/// and that is exactly the value that must not arrive as 1.0188E+04.
/// </summary>
public class TypedCellTests
{
    private static ImportPreview Parse()
    {
        using var stream = File.OpenRead(XlsxBuilder.WithTypedCells());
        return ImportEngine.Parse(stream, "typed.xlsx", new ImportOptions());
    }

    [Fact]
    public void A_numeric_ticket_number_is_not_turned_into_scientific_notation()
    {
        var player = Parse().Players.Should().ContainSingle().Subject;

        player.TicketNumber.Should().Be("10188");
        player.TicketNumber.Should().NotContain("E+");
    }

    [Fact]
    public void The_player_either_side_of_the_numeric_cell_is_still_read()
    {
        var player = Parse().Players.Single();

        player.Name.Should().Be("Ava Brennan");
        player.Email.Should().Be("ava@example.com");
    }

    [Fact]
    public void A_real_date_cell_does_not_become_a_serial_number()
    {
        // The Purchased column is not imported, but it must not break the row or arrive as "46023".
        var preview = Parse();

        preview.IsFatal.Should().BeFalse();
        preview.Columns.Should().Contain(c => c.SourceColumn == "Purchased");
        preview.Columns.Single(c => c.SourceColumn == "Purchased")
            .ExampleValues.Should().AllSatisfy(v => v.Should().Contain("2026"));
    }
}
