using FluentAssertions;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// The M5–M10 follow-ups from the adversarial review. Each one lost or corrupted a real player's data
/// without raising anything, which is the shape of defect the fixtures could not see.
/// </summary>
public class FollowUpTests
{
    private static ImportPreview Paste(string text) =>
        ImportEngine.ParseText(text, "paste", new ImportOptions());

    private static ImportPreview Csv(string text, ImportOptions? opts = null) =>
        ImportEngine.ParseText(text, "signups.csv", opts ?? new ImportOptions());

    // --- M5: a hyphenated surname is not a Discord handle -----------------------------------------

    [Theory]
    [InlineData("Ana Ruiz-Lopez")]
    [InlineData("Mary-Jane Watson")]
    [InlineData("Jean-Luc Picard")]
    [InlineData("Smith-Jones")]
    public void A_hyphenated_name_stays_whole(string name)
    {
        var player = Paste($"{name}\nAva Brennan\n").Players.Should()
            .ContainSingle(p => p.Name == name).Subject;

        player.DiscordName.Should().BeNull("the surname is part of the name, not a handle");
    }

    [Fact]
    public void A_dash_with_spaces_around_it_is_still_a_discord_handle()
    {
        // The counter-check, so M5's fix does not simply stop reading Discord lists.
        var player = Paste("Sam Patel — duke2231\n").Players.Should().ContainSingle().Subject;

        player.Name.Should().Be("Sam Patel");
        player.DiscordName.Should().Be("duke2231");
    }

    [Fact]
    public void A_handle_in_brackets_is_still_read()
    {
        var player = Paste("Sam Patel (duke)\n").Players.Should().ContainSingle().Subject;

        player.Name.Should().Be("Sam Patel");
        player.DiscordName.Should().Be("duke");
    }

    // --- M6: "Going · Bravo-6 Airsoft" is a club, not a person ------------------------------------

    [Fact]
    public void A_state_line_with_a_club_attaches_it_to_the_person_above()
    {
        const string text = "Ava Brennan\nGoing · Bravo-6 Airsoft\nCole Marsh\nGoing · 2 mutual friends\n";

        var preview = Paste(text);

        preview.Players.Select(p => p.Name).Should().Equal("Ava Brennan", "Cole Marsh");
        preview.Players[0].Team.Should().Be("Bravo-6 Airsoft");
        preview.Players[1].Team.Should().BeNull("\"2 mutual friends\" is chrome, not a club");
    }

    [Fact]
    public void A_club_line_never_becomes_a_player()
    {
        var preview = Paste("Ava Brennan\nGoing · Bravo-6 Airsoft\n");

        preview.Players.Should().NotContain(p => p.Name!.Contains("Bravo-6 Airsoft"));
        preview.Players.Should().NotContain(p => p.Name!.StartsWith("Going"));
    }

    // --- M7: somebody else's details are never the player's --------------------------------------

    [Theory]
    [InlineData("Emergency Contact Name")]
    [InlineData("Emergency Contact Email")]
    [InlineData("Company Name")]
    [InlineData("Next of Kin")]
    [InlineData("Date of Birth")]
    public void A_column_about_somebody_else_is_never_imported(string header)
    {
        var text = $"Attendee Name,Attendee Email,{header}\nAva Brennan,ava@example.com,Maria Brennan\n";

        var preview = Csv(text);

        preview.Columns.Single(c => c.SourceColumn == header).Field.Should().Be(RosterField.DoNotImport);
        preview.Players.Single().Name.Should().Be("Ava Brennan", "and not \"Ava Brennan Maria\"");
    }

    [Fact]
    public void Ticket_holder_name_is_the_players_name_not_a_ticket_number()
    {
        const string text = "Ticket Holder Name,Attendee Email,Ticket Type\n"
                            + "Ava Brennan,ava@example.com,Weekend\n";

        var player = Csv(text).Players.Should().ContainSingle().Subject;

        player.Name.Should().Be("Ava Brennan");
        player.TicketNumber.Should().NotBe("Ava Brennan");
    }

    // --- M8: a side is not a club ----------------------------------------------------------------

    [Fact]
    public void A_file_with_both_side_and_team_keeps_the_club()
    {
        const string text = "Name,Email,Side,Team\n"
                            + "Ava Brennan,ava@example.com,BLUFOR,Bravo-6 Airsoft\n"
                            + "Mara Okafor,mara@example.com,OPFOR,Red Dragons\n";

        var preview = Csv(text, new ImportOptions { SideFilter = "BLUFOR" });

        var player = preview.Players.Should().ContainSingle().Subject;
        player.Name.Should().Be("Ava Brennan");
        player.Team.Should().Be("Bravo-6 Airsoft", "the club survives the side filter");
        player.Team.Should().NotBe("BLUFOR", "a side is not a club");
    }

    [Fact]
    public void A_side_column_is_used_for_filtering_and_not_stored()
    {
        const string text = "Name,Email,Side,Team\nAva Brennan,ava@example.com,BLUFOR,Bravo-6 Airsoft\n";

        var preview = Csv(text);

        preview.Columns.Single(c => c.SourceColumn == "Side").Field.Should().Be(RosterField.Side);
        preview.Columns.Single(c => c.SourceColumn == "Team").Field.Should().Be(RosterField.Team);
    }

    [Fact]
    public void A_team_column_alone_still_filters_as_the_side()
    {
        // Board C03's own shape: one "Team" column holding BLUFOR, used as the side filter.
        const string text = "Name,Email,Team\n"
                            + "Ava Brennan,ava@example.com,BLUFOR\n"
                            + "Mara Okafor,mara@example.com,OPFOR\n";

        var preview = Csv(text, new ImportOptions { SideFilter = "BLUFOR" });

        preview.Players.Should().ContainSingle().Which.Name.Should().Be("Ava Brennan");
        preview.Players.Single().Team.Should().BeNull("that column was the side, so it is not also a club");
    }

    // --- M9: a suggestion never takes a real player's callsign ------------------------------------

    [Fact]
    public void A_suggestion_does_not_steal_a_callsign_held_further_down_the_file()
    {
        // Piotr's ŻUBR folds to ZUBR, which Dana holds on the row BELOW. Reserving it as we walked the
        // file told Dana her own callsign was Piotr's, and under the duplicate rule she was the one asked
        // to rename.
        const string text = "Name,Email,Callsign\n"
                            + "Piotr Nowak,p@example.com,ŻUBR\n"
                            + "Dana Ruiz,dana@example.com,ZUBR\n";

        var preview = Csv(text);

        var dana = preview.Players.Single(p => p.Name == "Dana Ruiz");
        dana.Issues.Should().NotContain(i => i.Kind == RowIssueKind.DuplicateCallsign,
            "Dana holds ZUBR; nobody else does");

        var piotr = preview.Players.Single(p => p.Name == "Piotr Nowak");
        piotr.Issues.Single(i => i.Kind == RowIssueKind.UnstorableCallsign)
            .Suggestion.Should().NotBe("ZUBR", "that one is really taken");
    }

    [Fact]
    public void A_genuine_duplicate_is_still_reported()
    {
        const string text = "Name,Email,Callsign\n"
                            + "Ava Brennan,ava@example.com,HAWK\n"
                            + "Cole Marsh,cole@example.com,HAWK\n";

        var preview = Csv(text);

        preview.Players.Should().HaveCount(2, "a duplicate callsign never drops the player");
        preview.Issues.Should().ContainSingle(i => i.Kind == RowIssueKind.DuplicateCallsign);
    }

    // --- M10: the later row's corrections win ----------------------------------------------------

    [Fact]
    public void A_resubmission_corrects_the_earlier_row()
    {
        const string text = "Name,Email,Callsign,Discord name\n"
                            + "Ava Brennan,ava@example.com,HWAK,\n"
                            + "Ava Brennan,ava@example.com,HAWK,ava#1234\n";

        var preview = Csv(text);

        var ava = preview.Players.Should().ContainSingle().Subject;
        ava.Callsign.Should().Be("HAWK", "she resubmitted to fix the typo");
        ava.DiscordName.Should().Be("ava#1234", "and to add her Discord name");
        ava.SourceRows.Should().HaveCount(2);
    }

    [Fact]
    public void A_blank_on_the_later_row_does_not_erase_the_earlier_value()
    {
        const string text = "Name,Email,Callsign\n"
                            + "Ava Brennan,ava@example.com,HAWK\n"
                            + "Ava Brennan,ava@example.com,\n";

        Csv(text).Players.Should().ContainSingle()
            .Which.Callsign.Should().Be("HAWK", "an empty field is not a request to delete");
    }

    [Fact]
    public void A_real_correction_is_named_in_the_merge_issue()
    {
        const string text = "Name,Email,Callsign\n"
                            + "Ava Brennan,ava@example.com,HWAK\n"
                            + "Ava Brennan,ava@example.com,HAWK\n";

        var issue = Csv(text).Issues.Single(i => i.Kind == RowIssueKind.MergedRepeat);

        issue.Message.Should().Contain("callsign", "the leader should see what changed");
    }
}
