using FluentAssertions;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// A Google Forms export, which ADVERSARIAL-REVIEW-2 M1 names directly: headers like "Email Address",
/// "Full name" and "What's your callsign?", a timestamp column, and rows that repeat when somebody
/// submits the form twice.
/// </summary>
public class GoogleFormTests
{
    private static ImportPreview Parse(ImportOptions? opts = null) =>
        ImportEngine.Parse(Fixtures.Open("google-form.csv"), "Signups (Responses) - Form Responses 1.csv",
            opts ?? new ImportOptions());

    [Fact]
    public void It_is_recognized_as_a_google_form()
    {
        Parse().SourceKind.Should().Be(ImportSourceKind.GoogleForm);
    }

    [Fact]
    public void The_question_text_is_matched_to_the_right_field()
    {
        var preview = Parse();

        preview.Columns.Single(c => c.SourceColumn == "Email Address").Field.Should().Be(RosterField.Email);
        preview.Columns.Single(c => c.SourceColumn == "Full name").Field.Should().Be(RosterField.Name);
        preview.Columns.Single(c => c.SourceColumn == "What's your callsign?").Field.Should().Be(RosterField.Callsign);
        // "Which side?" is a SIDE, not a club (ADVERSARIAL REVIEW M8): it filters the file down to our own
        // players and is never written to a player as a team label.
        preview.Columns.Single(c => c.SourceColumn == "Which side?").Field.Should().Be(RosterField.Side);
        preview.Columns.Single(c => c.SourceColumn == "Discord name").Field.Should().Be(RosterField.DiscordName);
    }

    [Fact]
    public void The_timestamp_column_is_not_imported()
    {
        Parse().Columns.Single(c => c.SourceColumn == "Timestamp").Field.Should().Be(RosterField.DoNotImport);
    }

    [Fact]
    public void A_player_who_submitted_twice_becomes_one_player()
    {
        var preview = Parse();

        var ava = preview.Players.Where(p => p.Email == "ava.brennan@example.com").ToList();

        ava.Should().ContainSingle("the same email is the same person, however many times she filled it in");
        ava[0].SourceRows.Should().HaveCount(2, "both submissions are remembered");
        preview.Summary.UpdatesAndMergedRepeats.Should().BeGreaterThan(0);
    }

    [Fact]
    public void The_side_filter_works_on_a_form_answer()
    {
        var preview = Parse(new ImportOptions { SideFilter = "BLUFOR" });

        preview.Players.Should().HaveCount(4, "five BLUFOR rows, two of which are Ava twice");
        preview.Players.Should().NotContain(p => p.Name == "Mara Okafor");
    }

    [Fact]
    public void A_blank_callsign_is_accepted_because_it_is_optional_at_import()
    {
        var preview = Parse();

        var dev = preview.Players.Single(p => p.Name == "Dev Valdez");
        dev.Callsign.Should().BeNull();
        dev.Email.Should().Be("dev.valdez@example.com");
    }

    [Fact]
    public void Phone_is_recognized_but_left_unmapped_until_the_leader_asks()
    {
        // Wolf, 2026-12-05 answer 1: the form may collect a phone number, but the roster does not take
        // it unless the leader maps it on R03.
        var preview = Parse();

        preview.Columns.Single(c => c.SourceColumn == "Phone").Field.Should().Be(RosterField.DoNotImport);
        preview.Players.Single(p => p.Name == "Cole Marsh").Phone.Should().BeNull();

        var mapped = ImportEngine.Apply(preview, new MappingOverrides
        {
            ByName = new Dictionary<string, RosterField>(StringComparer.OrdinalIgnoreCase)
            {
                ["Phone"] = RosterField.Phone,
            },
        });

        mapped.Players.Single(p => p.Name == "Cole Marsh").Phone.Should().Be("555-0102");
    }
}
