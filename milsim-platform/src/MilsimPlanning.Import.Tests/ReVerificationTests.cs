using FluentAssertions;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// The six faults the re-verification found in my OWN review fixes. Five of the six were regressions I
/// introduced while fixing something else, and the first was hidden by a test of mine that happened to
/// have a second email column: it claimed RosterField.Email first, so the emergency contact's address
/// fell through to DoNotImport by luck rather than by rule.
/// </summary>
public class ReVerificationTests
{
    private static ImportPreview Csv(string text, ImportOptions? opts = null) =>
        ImportEngine.ParseText(text, "signups.csv", opts ?? new ImportOptions());

    // --- 1: an emergency contact's address is not the player's -----------------------------------

    [Fact]
    public void An_emergency_contact_email_is_refused_even_as_the_only_email_column()
    {
        // No other email column, so nothing else claims RosterField.Email. This is the case my own test
        // could not see.
        const string text = "Full name,Emergency Contact Email\nAva Brennan,maria@example.com\n";

        var preview = Csv(text);

        preview.Columns.Single(c => c.SourceColumn == "Emergency Contact Email")
            .Field.Should().Be(RosterField.DoNotImport);
        preview.Players.Single().Email.Should().BeNull("that is her next of kin's address, not hers");
    }

    [Theory]
    [InlineData("Emergency Contact Email")]
    [InlineData("Emergency Email")]
    [InlineData("Next of Kin Email")]
    [InlineData("Guardian Email")]
    [InlineData("Parent Email")]
    public void Any_other_persons_email_column_is_refused(string header)
    {
        var preview = Csv($"Full name,{header}\nAva Brennan,someone@example.com\n");

        preview.Columns.Single(c => c.SourceColumn == header).Field.Should().Be(RosterField.DoNotImport);
        preview.Players.Single().Email.Should().BeNull();
    }

    [Fact]
    public void The_players_own_email_address_is_still_imported()
    {
        // The counter-check. Putting "somebody else" first must not break the Google Forms header.
        var preview = Csv("Full name,Email Address\nAva Brennan,ava@example.com\n");

        preview.Columns.Single(c => c.SourceColumn == "Email Address").Field.Should().Be(RosterField.Email);
        preview.Players.Single().Email.Should().Be("ava@example.com");
    }

    // --- 2: fragments match whole words, not pieces of other words -------------------------------

    [Theory]
    [InlineData("Ticket Package")]      // contains "age"
    [InlineData("Team Manager")]        // contains "age"
    [InlineData("Parking pass")]        // contains "kin"
    [InlineData("Passenger")]           // contains "age"
    [InlineData("Message")]             // contains "age"
    public void A_word_that_merely_contains_a_blocked_fragment_is_not_locked(string header)
    {
        var preview = Csv($"Name,Email,{header}\nAva,ava@example.com,value\n");

        preview.Columns.Single(c => c.SourceColumn == header)
            .IsLocked.Should().BeFalse($"\"{header}\" is not about money or anybody else");
    }

    [Theory]
    [InlineData("Age")]
    [InlineData("Player Age")]
    [InlineData("Date of Birth")]
    [InlineData("Birthdate")]
    [InlineData("Billing Address")]
    [InlineData("Price")]
    [InlineData("Card")]
    [InlineData("Company Name")]
    public void A_genuinely_blocked_column_is_still_locked(string header)
    {
        // The counter-check that stops whole-word matching from quietly unlocking everything.
        var preview = Csv($"Name,Email,{header}\nAva,ava@example.com,value\n");

        preview.Columns.Single(c => c.SourceColumn == header).IsLocked.Should().BeTrue();
    }

    // --- 3: whitespace before an opening quote ----------------------------------------------------

    [Fact]
    public void A_space_before_a_quoted_cell_does_not_split_it()
    {
        const string text = "Name,Email,Team\nAva Brennan,ava@example.com, \"Bravo, 6\"\n";

        Csv(text).Players.Single().Team.Should().Be("Bravo, 6",
            "the quote still protects the comma, and the leading space is dropped");
    }

    [Fact]
    public void A_mid_cell_quote_is_still_treated_as_text()
    {
        // Fix 3 must not undo the M3 fix.
        const string text = "Name,Email\nSam \"Doc\" Patel,doc@example.com\nAva Brennan,ava@example.com\n";

        var preview = Csv(text);

        preview.Players.Should().HaveCount(2);
        preview.Players[0].Name.Should().Be("Sam \"Doc\" Patel");
    }

    // --- 4: a merge keeps the later row's email ---------------------------------------------------

    [Fact]
    public void A_name_and_discord_merge_keeps_the_email_from_the_later_row()
    {
        const string text = "Name,Discord name,Email\n"
                            + "Ava Brennan,ava#1,\n"
                            + "Ava Brennan,ava#1,ava@example.com\n";

        var ava = Csv(text).Players.Should().ContainSingle().Subject;

        ava.Email.Should().Be("ava@example.com", "she supplied it on the second submission");
        ava.IsPlaceToClaim.Should().BeFalse("so she gets an invitation, not a claim link");
    }

    [Fact]
    public void A_blank_email_on_the_later_row_does_not_erase_the_earlier_one()
    {
        const string text = "Name,Discord name,Email\n"
                            + "Ava Brennan,ava#1,ava@example.com\n"
                            + "Ava Brennan,ava#1,\n";

        Csv(text).Players.Should().ContainSingle().Which.Email.Should().Be("ava@example.com");
    }

    // --- 5: a side filter with nothing to filter on -----------------------------------------------

    [Fact]
    public void A_side_filter_with_no_side_or_team_column_keeps_everyone_and_says_so()
    {
        const string text = "Name,Email\nAva Brennan,ava@example.com\nCole Marsh,cole@example.com\n";

        var preview = Csv(text, new ImportOptions { SideFilter = "BLUFOR" });

        preview.Players.Should().HaveCount(2, "the file does not record sides, so nobody can be excluded");
        preview.Issues.Single(i => i.Kind == RowIssueKind.FileWarning)
            .Message.Should().Contain("no side or team column");
    }

    [Fact]
    public void A_side_filter_still_filters_when_there_is_a_column()
    {
        // The counter-check: ignoring the filter when it cannot apply must not disable it when it can.
        const string text = "Name,Email,Team\n"
                            + "Ava Brennan,ava@example.com,BLUFOR\n"
                            + "Mara Okafor,mara@example.com,OPFOR\n";

        var preview = Csv(text, new ImportOptions { SideFilter = "BLUFOR" });

        preview.Players.Should().ContainSingle().Which.Name.Should().Be("Ava Brennan");
        preview.Issues.Should().NotContain(i => i.Kind == RowIssueKind.FileWarning);
    }

    // --- 6: a too-wide spreadsheet is refused, like a too-wide CSV --------------------------------

    [Fact]
    public void A_spreadsheet_wider_than_the_limit_is_refused_not_quietly_cut()
    {
        var opts = new ImportOptions { MaxColumns = 5 };
        var headers = Enumerable.Range(0, 30).Select(i => $"Col{i}").ToList();
        var path = XlsxBuilder.FromRows([headers, headers.Select(_ => "v").ToList()]);

        using var stream = File.OpenRead(path);
        var preview = ImportEngine.Parse(stream, "wide.xlsx", opts);

        preview.IsFatal.Should().BeTrue("a CSV this wide is refused, so a spreadsheet must be too");
        preview.FatalMessage.Should().Contain("columns");
    }
}
