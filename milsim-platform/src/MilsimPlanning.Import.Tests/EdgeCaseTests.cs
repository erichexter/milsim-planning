using System.Diagnostics;
using System.Text;
using FluentAssertions;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// The input a leader actually has: a byte-order mark, a semicolon file from a European Excel, a banner above
/// the header, an empty sheet, the wrong file entirely. None of it may throw.
/// </summary>
public class EdgeCaseTests
{
    [Fact]
    public void A_byte_order_mark_does_not_become_part_of_the_first_header()
    {
        using var stream = Fixtures.StreamOf("Name,Email\nAva Brennan,ava@example.com\n", withBom: true);

        var preview = ImportEngine.Parse(stream, "signups.csv", new ImportOptions());

        preview.Columns[0].SourceColumn.Should().Be("Name");
        preview.Columns[0].Field.Should().Be(RosterField.Name);
        preview.Players.Single().Name.Should().Be("Ava Brennan");
    }

    [Fact]
    public void A_semicolon_file_is_read_as_a_table_not_one_long_column()
    {
        const string text = "Name;Email;Callsign\nAva Brennan;ava@example.com;RAVEN\n";

        var preview = ImportEngine.ParseText(text, "signups.csv", new ImportOptions());

        preview.Columns.Should().HaveCount(3);
        preview.Players.Single().Email.Should().Be("ava@example.com");
        preview.Players.Single().Callsign.Should().Be("RAVEN");
    }

    [Fact]
    public void A_tab_separated_paste_from_a_spreadsheet_is_read_as_a_table()
    {
        const string text = "Name\tEmail\nAva Brennan\tava@example.com\nCole Marsh\tcole@example.com\n";

        var preview = ImportEngine.ParseText(text, "paste", new ImportOptions());

        preview.Players.Should().HaveCount(2);
        preview.Players.Select(p => p.Email).Should().BeEquivalentTo(["ava@example.com", "cole@example.com"]);
    }

    [Fact]
    public void A_banner_row_above_the_header_is_skipped()
    {
        const string text = """
            Kestrel Ridge 2026 attendee export,,
            Generated 2026-12-01,,
            Name,Email,Team
            Ava Brennan,ava@example.com,BLUFOR
            """;

        var preview = ImportEngine.ParseText(text, "export.csv", new ImportOptions());

        preview.Columns.Select(c => c.SourceColumn).Should().Contain(["Name", "Email", "Team"]);
        preview.Players.Single().Name.Should().Be("Ava Brennan");
    }

    [Fact]
    public void An_empty_file_says_so_and_does_not_throw()
    {
        using var stream = Fixtures.StreamOf("");

        var preview = ImportEngine.Parse(stream, "empty.csv", new ImportOptions());

        preview.IsFatal.Should().BeTrue();
        preview.FatalMessage.Should().NotBeNullOrWhiteSpace();
        preview.Players.Should().BeEmpty();
    }

    [Fact]
    public void An_empty_sheet_says_so_and_does_not_throw()
    {
        var xlsx = XlsxBuilder.FromRows([]);
        try
        {
            using var stream = File.OpenRead(xlsx);
            var preview = ImportEngine.Parse(stream, "empty.xlsx", new ImportOptions());

            preview.IsFatal.Should().BeTrue();
            preview.Players.Should().BeEmpty();
        }
        finally { File.Delete(xlsx); }
    }

    [Fact]
    public void A_file_that_is_not_a_spreadsheet_is_reported_in_plain_words()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("this is not a spreadsheet at all"));

        var preview = ImportEngine.Parse(stream, "notes.xlsx", new ImportOptions());

        preview.IsFatal.Should().BeTrue();
        preview.FatalMessage.Should().Contain("not a spreadsheet");
        preview.FatalMessage.Should().NotContain("Exception");
    }

    [Fact]
    public void A_row_with_no_name_and_no_email_is_the_only_kind_that_is_not_imported()
    {
        const string text = """
            Name,Email,Callsign
            Ava Brennan,ava@example.com,RAVEN
            ,,GHOST
            ,cole@example.com,
            """;

        var preview = ImportEngine.ParseText(text, "signups.csv", new ImportOptions());

        preview.Summary.Errors.Should().Be(1);
        preview.Issues.Should().ContainSingle(i => i.Kind == RowIssueKind.NothingToKeep)
            .Which.StillImported.Should().BeFalse();

        // The row with an email but no name IS kept, and marked.
        preview.Players.Should().HaveCount(2);
        preview.Issues.Should().ContainSingle(i => i.Kind == RowIssueKind.MissingName);
    }

    [Fact]
    public void A_value_that_is_not_an_email_is_reported_and_left_out()
    {
        const string text = "Name,Email\nAva Brennan,not-an-email\n";

        var preview = ImportEngine.ParseText(text, "signups.csv", new ImportOptions());

        preview.Issues.Should().ContainSingle(i => i.Kind == RowIssueKind.NotAnEmail);
        preview.Players.Single().Email.Should().BeNull();
        preview.Players.Single().IsPlaceToClaim.Should().BeTrue();
    }

    [Fact]
    public void A_team_label_tracking_would_refuse_is_flagged_before_the_send()
    {
        var text = "Name,Email,Team\nAva Brennan,ava@example.com," + new string('X', 40) + "\n";

        var preview = ImportEngine.ParseText(text, "signups.csv", new ImportOptions());

        var issue = preview.Issues.Should().ContainSingle(i => i.Kind == RowIssueKind.TeamLabelTooLong).Subject;
        issue.Suggestion!.Length.Should().Be(32);
    }

    [Fact]
    public void Ragged_rows_do_not_throw()
    {
        const string text = """
            Name,Email,Callsign,Team
            Ava Brennan,ava@example.com
            Cole Marsh,cole@example.com,RAVEN,BLUFOR,extra,more
            """;

        var preview = ImportEngine.ParseText(text, "signups.csv", new ImportOptions());

        preview.IsFatal.Should().BeFalse();
        preview.Players.Should().HaveCount(2);
    }

    [Fact]
    public void A_quoted_comma_stays_inside_its_cell()
    {
        const string text = "Name,Team\n\"Brennan, Ava\",BLUFOR\n";

        var preview = ImportEngine.ParseText(text, "signups.csv", new ImportOptions());

        preview.Players.Single().Name.Should().Be("Brennan, Ava");
        preview.Players.Single().Team.Should().Be("BLUFOR");
    }

    [Fact]
    public void Five_thousand_rows_are_read_quickly()
    {
        var builder = new StringBuilder("Name,Email,Callsign,Team\n");
        for (var i = 0; i < 5000; i++)
        {
            builder.Append($"Player {i},player{i}@example.com,SIGN{i},BLUFOR\n");
        }

        var watch = Stopwatch.StartNew();
        var preview = ImportEngine.ParseText(builder.ToString(), "big.csv", new ImportOptions());
        watch.Stop();

        preview.Players.Should().HaveCount(5000);
        watch.ElapsedMilliseconds.Should().BeLessThan(5000,
            "the brief asks for 5,000 rows quickly; this is a generous ceiling for a slow CI box");
    }
}

/// <summary>
/// A side filter needs something to filter ON (#1002).
/// </summary>
public class EmptySideColumnTests
{
    private static ImportOptions FilteredToRaven() => new()
    {
        SideFilter = "Raven",
        SideSynonyms = ["Task Force Raven", "Raven"],
        ExistingEmails = [],
        ExistingCallsigns = [],
        MaxBytes = 10 * 1024 * 1024,
        MaxRows = 50_000,
    };

    [Fact]
    public void A_pasted_name_list_is_not_filtered_away_by_an_empty_team_column()
    {
        /* THE BUG THIS GUARDS. A pasted list gets a Team column synthesised for it, always empty.
         * That made the filter look possible, every row was compared against "Raven", every row
         * failed, and the leader got an empty import with no warning. Pasting a Facebook Going
         * list into a side with a short name imported nothing, silently. */
        ImportPreview preview = ImportEngine.Parse(
            Fixtures.StreamOf("Omar Haddad\nTom Reed\nSam Patel\nRae Lin"),
            "pasted.txt",
            FilteredToRaven());

        preview.Summary.SourceRowCount.Should().Be(4);
        preview.Summary.AfterSideFilter.Should().Be(4, "nothing in the paste says which side anybody is on");
        preview.Players.Should().HaveCount(4);
        preview.Players.Should().OnlyContain(p => p.IsPlaceToClaim);
    }

    [Fact]
    public void The_leader_is_told_the_filter_could_not_be_applied()
    {
        // Ignoring the filter silently would be the other half of the same fault.
        ImportPreview preview = ImportEngine.Parse(
            Fixtures.StreamOf("Omar Haddad\nTom Reed"),
            "pasted.txt",
            FilteredToRaven());

        preview.Issues.Should().Contain(i => i.Message.Contains("filter was not applied"));
    }

    [Fact]
    public void A_real_side_column_still_filters()
    {
        /* The control. Without it, "never filter" passes both tests above and a leader importing a
         * 300 row ticket export gets the other side's players too. */
        ImportPreview preview = ImportEngine.Parse(
            Fixtures.StreamOf("Name,Email,Side\nDana,dana@example.com,Raven\nSam,sam@example.com,OPFOR\n"),
            "export.csv",
            FilteredToRaven());

        preview.Summary.SourceRowCount.Should().Be(2);
        preview.Summary.AfterSideFilter.Should().Be(1, "only Raven's row is ours");
        preview.Players.Should().ContainSingle(p => p.Email == "dana@example.com");
    }
}
