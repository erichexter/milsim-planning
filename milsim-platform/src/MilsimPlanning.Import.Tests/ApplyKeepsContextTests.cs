using FluentAssertions;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// ADVERSARIAL REVIEW B1. Apply() rebuilds the preview, and it used to rebuild it with default options and
/// row numbers 1..N. The effect was invisible in every existing test, because none of them called Apply with
/// a side filter: the leader corrected one column on "Match columns" and the Check screen then showed the
/// whole file instead of their own side, with every row renumbered.
/// </summary>
public class ApplyKeepsContextTests
{
    private static ImportPreview Kestrel(ImportOptions opts) =>
        ImportEngine.Parse(Fixtures.Open("kestrel-ridge-tickets.csv"), "kestrel-ridge-tickets.csv", opts);

    [Fact]
    public void Apply_with_no_overrides_changes_nothing_at_all()
    {
        var parsed = Kestrel(new ImportOptions { SideFilter = "BLUFOR" });
        var applied = ImportEngine.Apply(parsed, new MappingOverrides());

        applied.Summary.AfterSideFilter.Should().Be(parsed.Summary.AfterSideFilter);
        applied.Summary.WithEmail.Should().Be(parsed.Summary.WithEmail);
        applied.Summary.PlacesToClaim.Should().Be(parsed.Summary.PlacesToClaim);
        applied.Players.Should().HaveCount(parsed.Players.Count);
    }

    [Fact]
    public void The_side_filter_survives_a_column_correction()
    {
        var parsed = Kestrel(new ImportOptions { SideFilter = "BLUFOR" });
        parsed.Players.Should().HaveCount(164);

        // The leader corrects one unrelated column. Their side must not widen to all 300 rows.
        var applied = ImportEngine.Apply(parsed, new MappingOverrides
        {
            ByName = new Dictionary<string, RosterField>(StringComparer.OrdinalIgnoreCase)
            {
                ["Ticket Type"] = RosterField.TicketType,
            },
        });

        applied.Players.Should().HaveCount(164, "correcting a column does not change which side is ours");
        applied.Summary.SourceRowCount.Should().Be(300);
    }

    [Fact]
    public void The_existing_roster_still_counts_as_updates_after_apply()
    {
        var opts = new ImportOptions
        {
            SideFilter = "BLUFOR",
            // An address the fixture really carries as an ATTENDEE's own. Ana Ruiz is the board's example
            // of a row with no attendee email, so under the corrected B2 rule she is a place to claim and
            // could never be an update.
            ExistingEmails = ["ava.brennan@example.com"],
        };

        var parsed = Kestrel(opts);
        var applied = ImportEngine.Apply(parsed, new MappingOverrides());

        applied.Summary.UpdatesAndMergedRepeats.Should().Be(parsed.Summary.UpdatesAndMergedRepeats);
        applied.Summary.UpdatesAndMergedRepeats.Should().BeGreaterThan(0,
            "the fixture holds that address, so it is an update, not a new player");
    }

    [Fact]
    public void A_row_number_the_leader_was_shown_does_not_move()
    {
        // This fixture has a banner above the header, so the real row numbers are not 1..N. That is the
        // case where renumbering shows up: with no banner, 1..N happens to be right and the bug hides.
        const string text = "Kestrel Ridge — weekend game\nexported 2026-12-01\n\n"
                            + "Name,Email,Callsign\n"
                            + "Ava Brennan,ava@example.com,HAWK\n"
                            + "Cole Marsh,cole@example.com,HAWK\n";

        var parsed = ImportEngine.ParseText(text, "banner.csv", new ImportOptions());
        var before = parsed.Players.Select(p => p.SourceRows.Single()).ToList();

        var applied = ImportEngine.Apply(parsed, new MappingOverrides());
        var after = applied.Players.Select(p => p.SourceRows.Single()).ToList();

        before.Should().NotEqual([1, 2], "the banner pushes the first player past line 1");
        after.Should().Equal(before, "a row the leader was shown keeps its number");
    }

    [Fact]
    public void An_issue_keeps_the_row_number_it_was_reported_against()
    {
        const string text = "Kestrel Ridge — weekend game\n\n"
                            + "Name,Email,Callsign\n"
                            + "Ava Brennan,ava@example.com,HAWK\n"
                            + "Cole Marsh,cole@example.com,HAWK\n";

        var parsed = ImportEngine.ParseText(text, "banner.csv", new ImportOptions());
        var applied = ImportEngine.Apply(parsed, new MappingOverrides());

        var before = parsed.Issues.Select(i => (i.Kind, i.SourceRow)).OrderBy(x => x.SourceRow).ToList();
        var after = applied.Issues.Select(i => (i.Kind, i.SourceRow)).OrderBy(x => x.SourceRow).ToList();

        before.Should().NotBeEmpty("two players share HAWK, so there is a duplicate-callsign issue");
        after.Should().Equal(before);
    }
}
