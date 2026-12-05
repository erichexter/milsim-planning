using FluentAssertions;
using MilsimPlanning.Import.Readers;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// The rules Wolf settled on 2026-12-05, each one pinned so a later change has to argue with a test.
/// </summary>
public class WolfAnswersTests
{
    // --- answer 1: phone is recognized, but the leader has to ask for it --------------------------

    [Fact]
    public void A_phone_column_is_recognized_but_not_imported_by_default()
    {
        const string text = "Name,Email,Phone\nAva Brennan,ava@example.com,555-0101\n";

        var preview = ImportEngine.ParseText(text, "signups.csv", new ImportOptions());

        preview.Columns.Single(c => c.SourceColumn == "Phone").Field.Should().Be(RosterField.DoNotImport);
        preview.Players.Single().Phone.Should().BeNull("a roster should not quietly collect phone numbers");
    }

    [Fact]
    public void The_leader_can_map_phone_and_then_it_is_imported()
    {
        const string text = "Name,Email,Phone\nAva Brennan,ava@example.com,555-0101\n";
        var preview = ImportEngine.ParseText(text, "signups.csv", new ImportOptions());

        var mapped = ImportEngine.Apply(preview, new MappingOverrides
        {
            ByName = new Dictionary<string, RosterField>(StringComparer.OrdinalIgnoreCase)
            {
                ["Phone"] = RosterField.Phone,
            },
        });

        mapped.Columns.Single(c => c.SourceColumn == "Phone").Field.Should().Be(RosterField.Phone);
        mapped.Columns.Single(c => c.SourceColumn == "Phone").IsOverride.Should().BeTrue();
        mapped.Players.Single().Phone.Should().Be("555-0101");
    }

    // --- answer 4: a suggestion must not land on a callsign somebody already holds -----------------

    [Fact]
    public void A_suggestion_that_collides_gets_a_digit_and_says_so()
    {
        // ZUBR is already taken, so the fold of ZUBR-with-a-diacritic cannot be offered as-is.
        const string text = """
            Name,Email,Callsign
            Dana Ruiz,dana@example.com,ZUBR
            Piotr Nowak,p.nowak@example.com,ŻUBR
            """;

        var preview = ImportEngine.ParseText(text, "signups.csv", new ImportOptions());

        var piotr = preview.Players.Single(p => p.Name == "Piotr Nowak");
        var issue = piotr.Issues.Single(i => i.Kind == RowIssueKind.UnstorableCallsign);

        issue.Suggestion.Should().Be("ZUBR2");
        issue.Message.Should().Contain("ZUBR is taken");
        issue.StillImported.Should().BeTrue();
    }

    [Fact]
    public void Two_unstorable_callsigns_never_get_the_same_suggestion()
    {
        var text = "Name,Email,Callsign\n"
                   + "A One,a@example.com,ŻUBR\n"
                   + "B Two,b@example.com,ŻUBR\n";

        var preview = ImportEngine.ParseText(text, "signups.csv", new ImportOptions());

        var suggestions = preview.Issues
            .Where(i => i.Kind == RowIssueKind.UnstorableCallsign)
            .Select(i => i.Suggestion)
            .ToList();

        suggestions.Should().HaveCount(2);
        suggestions.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void A_suggestion_with_its_suffix_still_fits_trackings_limit()
    {
        var long_ = new string('Ż', 40);            // 40 unstorable characters
        var text = $"Name,Email,Callsign\nA One,a@example.com,{new string('Z', 32)}\nB Two,b@example.com,{long_}\n";

        var preview = ImportEngine.ParseText(text, "signups.csv", new ImportOptions());

        // Assert the count first: without this the loop body never runs if no suggestion is made, and the
        // test passes while proving nothing (ADVERSARIAL REVIEW m12).
        var suggestions = preview.Issues.Where(i => i.Suggestion is not null).ToList();
        suggestions.Should().NotBeEmpty("the fixture holds a callsign that cannot be stored");

        foreach (var issue in suggestions)
        {
            issue.Suggestion!.Length.Should().BeLessThanOrEqualTo(32);
        }
    }

    // --- answer 7: every noise rule is a named list a real sample can be matched against -----------

    [Theory]
    [InlineData("Going")]
    [InlineData("Interested")]
    [InlineData("Add friend")]
    [InlineData("Message")]
    [InlineData("Top contributor")]
    [InlineData("Moderator")]
    [InlineData("Author")]
    [InlineData("Edited")]
    [InlineData("See more")]
    [InlineData("Delivered")]
    [InlineData("Online")]
    [InlineData("2 mutual friends")]
    [InlineData("14 comments")]
    [InlineData("View 3 more replies")]
    [InlineData("View all 12 comments")]
    [InlineData("Like · Reply · 3h")]
    [InlineData("Just now")]
    [InlineData("3 hours ago")]
    public void Known_noise_never_becomes_a_player(string noise)
    {
        var text = $"Ava Brennan\n{noise}\nCole Marsh\n";

        var preview = ImportEngine.ParseText(text, "paste", new ImportOptions());

        preview.Players.Select(p => p.Name).Should().Equal("Ava Brennan", "Cole Marsh");
    }

    [Fact]
    public void The_noise_categories_are_separate_lists_so_a_real_sample_is_a_one_line_change()
    {
        // Each category is named and reachable on its own; adding a phrase means editing one list.
        PasteReader.ListState.Should().Contain("going");
        PasteReader.ActionButtons.Should().Contain("add friend");
        PasteReader.Badges.Should().Contain("top contributor");
        PasteReader.Navigation.Should().Contain("see more");
        PasteReader.ChatStatus.Should().Contain("delivered");
        PasteReader.DiscordPresence.Should().Contain("online");

        // And no category is empty, which would silently disable a whole class of stripping.
        foreach (var list in new[]
                 {
                     PasteReader.ListState, PasteReader.ActionButtons, PasteReader.Badges,
                     PasteReader.Navigation, PasteReader.ChatStatus, PasteReader.DiscordPresence,
                 })
        {
            list.Should().NotBeEmpty();
        }
    }

    [Fact]
    public void A_name_that_merely_contains_a_noise_word_is_still_a_person()
    {
        // "Reed" contains "read"; "Frank Going" is a person. Stripping is by whole line, not substring.
        const string text = "Tom Reed\nFrank Going\nAva Brennan\n";

        var preview = ImportEngine.ParseText(text, "paste", new ImportOptions());

        preview.Players.Select(p => p.Name).Should().Equal("Tom Reed", "Frank Going", "Ava Brennan");
    }
}
