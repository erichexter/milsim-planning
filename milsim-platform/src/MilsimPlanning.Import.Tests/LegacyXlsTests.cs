using FluentAssertions;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// Issue #1102: the C03 acceptance test names .xlsx, .xls and .csv. These tests read a real legacy Excel
/// (BIFF8) file and check that it gives the same answer as the CSV.
///
/// The fixture is a committed binary because no MIT .NET library writes BIFF. It is made by
/// FixtureTools/make_kestrel_xls.py from kestrel-ridge-tickets.csv, with one change: ticket TK-20003 has an
/// accented name, "Mára Šimková". "á" fits in BIFF8's one-byte string form and "Š" forces the UTF-16 form,
/// so reading the name back exactly covers both ways BIFF8 stores text.
/// </summary>
public class LegacyXlsTests
{
    private const string XlsName = "kestrel-ridge-tickets.xls";
    private const string AccentedTicket = "TK-20003";
    private const string AccentedName = "Mára Šimková";

    private static ImportOptions BluforOnly => new() { SideFilter = "BLUFOR" };

    private static ImportPreview ParseXls(ImportOptions opts)
    {
        using var stream = Fixtures.Open(XlsName);
        return ImportEngine.Parse(stream, XlsName, opts);
    }

    private static ImportPreview ParseCsv(ImportOptions opts)
    {
        using var stream = Fixtures.Open("kestrel-ridge-tickets.csv");
        return ImportEngine.Parse(stream, "kestrel-ridge-tickets.csv", opts);
    }

    [Fact]
    public void The_fixture_is_a_real_biff_file_not_a_renamed_xlsx_or_csv()
    {
        // Without this, a fixture that was secretly an .xlsx (a zip, "PK") would make every test below pass
        // while the legacy reader was never used. BIFF8 lives in an OLE compound file, which starts D0 CF 11 E0.
        var head = File.ReadAllBytes(Fixtures.Path(XlsName)).Take(4).ToArray();

        head.Should().Equal(new byte[] { 0xD0, 0xCF, 0x11, 0xE0 });
    }

    [Fact]
    public void The_xls_gives_the_same_164_144_20_as_the_csv_and_xlsx()
    {
        var preview = ParseXls(BluforOnly);

        preview.IsFatal.Should().BeFalse(preview.FatalMessage);
        preview.SourceKind.Should().Be(ImportSourceKind.TicketExport);
        preview.Summary.SourceRowCount.Should().Be(300);
        preview.Summary.AfterSideFilter.Should().Be(164);
        preview.Summary.WithEmail.Should().Be(144);
        preview.Summary.PlacesToClaim.Should().Be(20);
        preview.Players.Count(p => p.TicketNumber == "TK-10188").Should().Be(3);
        preview.Players.Should().NotContain(p => p.Email == "dara.hollis@example.com");
    }

    [Fact]
    public void The_accented_name_is_read_back_exactly()
    {
        var preview = ParseXls(BluforOnly);

        var row = preview.Players.Single(p => p.TicketNumber == AccentedTicket);

        row.Name.Should().Be(AccentedName);
        row.Email.Should().Be("mara.brennan@example.com");
    }

    [Fact]
    public void Every_player_matches_the_csv_except_the_one_accented_name()
    {
        // The counts above could match by luck. This compares every player, field by field, so a column
        // read wrongly or a numeric cell turned into "1.0" on only some rows would show up here.
        static string Key(PlayerRow p) => string.Join(" | ", new[]
        {
            p.TicketNumber, p.Name, p.Email, p.Callsign, p.Team, p.TicketType, p.BuyerEmail,
            p.IsPlaceToClaim ? "claim" : "email",
        });

        var fromCsv = ParseCsv(new ImportOptions()).Players
            .Select(p => p.TicketNumber == AccentedTicket ? Key(p).Replace("Mara Brennan", AccentedName) : Key(p))
            .ToList();
        var fromXls = ParseXls(new ImportOptions()).Players.Select(Key).ToList();

        fromCsv.Should().HaveCount(300);
        fromXls.Should().Equal(fromCsv);
    }

    [Fact]
    public void Payment_columns_are_refused_in_the_xls_too()
    {
        var preview = ParseXls(BluforOnly);

        // In the .xls, Price and Quantity are number cells, not text. They must still be refused.
        preview.Columns
            .Where(c => c.Field == RosterField.DoNotImport)
            .Select(c => c.SourceColumn)
            .Should().Contain(["Price", "Card", "Billing Address", "Quantity"]);
    }
}
