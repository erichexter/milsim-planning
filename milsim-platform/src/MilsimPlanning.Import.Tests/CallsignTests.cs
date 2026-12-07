using FluentAssertions;
using MilsimPlanning.Import.Rules;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// One rule everywhere (ADVERSARIAL-REVIEW-2 M3, board R04): a duplicate or unusable callsign never drops the
/// player. It is marked, and the send waits until every callsign is unique and storable.
/// </summary>
public class CallsignTests
{
    private const string Header = "Name,Email,Callsign\n";

    private static ImportPreview ParseCsv(string body, ImportOptions? opts = null) =>
        ImportEngine.ParseText(Header + body, "signups.csv", opts ?? new ImportOptions());

    [Fact]
    public void A_duplicate_callsign_still_imports_the_player()
    {
        var preview = ParseCsv("""
            Dana Ruiz,dana.ruiz@example.com,VIPER
            Ben Kerr,b.kerr@example.com,VIPER
            """);

        preview.Players.Should().HaveCount(2, "Ben is signed up; he is not silently dropped");
        preview.Players.Select(p => p.Name).Should().Contain("Ben Kerr");
    }

    [Fact]
    public void A_players_own_callsign_coming_back_is_not_a_duplicate()
    {
        /* RE-IMPORTING THE SAME LIST is the normal case: a leader exports the ticket file again
         * after more sales, and the same people come back with the same callsigns. Without an owner
         * for each existing callsign, every returning player was told to pick another one and the
         * Check screen showed a dozen callsigns to fix that nobody had to fix. */
        var opts = new ImportOptions
        {
            ExistingCallsigns = ["VIPER", "KNOX"],
            CallsignOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["VIPER"] = "dana.ruiz@example.com",
                ["KNOX"] = "marcus.lee@example.com",
            },
            ExistingEmails = ["dana.ruiz@example.com", "marcus.lee@example.com"],
        };

        var preview = ParseCsv("""
            Dana Ruiz,dana.ruiz@example.com,VIPER
            Ben Kerr,b.kerr@example.com,KNOX
            """, opts);

        preview.Summary.CallsignsToFix.Should().Be(1,
            "Dana brought her own callsign back; Ben asked for one that is Marcus's");

        PlayerRow dana = preview.Players.First(p => p.Name == "Dana Ruiz");
        dana.Issues.Should().NotContain(i => i.Kind == RowIssueKind.DuplicateCallsign);

        PlayerRow ben = preview.Players.First(p => p.Name == "Ben Kerr");
        ben.Issues.Should().Contain(i => i.Kind == RowIssueKind.DuplicateCallsign,
            "KNOX really is somebody else's, and that must still be marked");
    }

    [Fact]
    public void A_summary_counts_only_the_new_players_who_can_be_emailed()
    {
        /* The number printed on "email them the link now". Not every new player (a place to claim
         * has no address) and not every player with an address (the ones already on the side have
         * had the link before). */
        var opts = new ImportOptions { ExistingEmails = ["dana.ruiz@example.com"] };

        var preview = ParseCsv("""
            Dana Ruiz,dana.ruiz@example.com,VIPER
            Ben Kerr,b.kerr@example.com,KNOX
            Omar Haddad,,
            """, opts);

        preview.Summary.NewPlayers.Should().Be(2, "Ben and Omar are not on the side yet");
        preview.Summary.WithEmail.Should().Be(2, "Dana and Ben have an address");
        preview.Summary.NewWithEmail.Should().Be(1, "only Ben is both new and reachable");
    }

    [Fact]
    public void The_duplicate_is_marked_and_names_who_holds_it()
    {
        var preview = ParseCsv("""
            Dana Ruiz,dana.ruiz@example.com,VIPER
            Ben Kerr,b.kerr@example.com,VIPER
            """);

        var ben = preview.Players.Single(p => p.Name == "Ben Kerr");
        var issue = ben.Issues.Single(i => i.Kind == RowIssueKind.DuplicateCallsign);

        issue.StillImported.Should().BeTrue();
        issue.Message.Should().Contain("VIPER").And.Contain("Dana Ruiz").And.Contain("pick another");
        preview.Summary.CallsignsToFix.Should().Be(1);
    }

    [Fact]
    public void Case_and_spacing_do_not_hide_a_duplicate()
    {
        var preview = ParseCsv("""
            Dana Ruiz,dana.ruiz@example.com,VIPER
            Ben Kerr,b.kerr@example.com, viper
            """);

        preview.Summary.CallsignsToFix.Should().Be(1);
    }

    [Fact]
    public void A_callsign_already_on_the_roster_counts_as_a_duplicate()
    {
        var opts = new ImportOptions { ExistingCallsigns = ["VIPER"] };
        var preview = ParseCsv("Ben Kerr,b.kerr@example.com,VIPER", opts);

        preview.Players.Should().HaveCount(1);
        preview.Players[0].Issues.Should().ContainSingle(i => i.Kind == RowIssueKind.DuplicateCallsign);
    }

    [Fact]
    public void A_callsign_tracking_cannot_store_is_imported_with_a_suggestion()
    {
        var preview = ParseCsv("Piotr Nowak,p.nowak@example.com,ŻUBR");

        var player = preview.Players.Single();
        var issue = player.Issues.Single(i => i.Kind == RowIssueKind.UnstorableCallsign);

        issue.StillImported.Should().BeTrue();
        issue.Suggestion.Should().Be("ZUBR");
        issue.Message.Should().Contain("we suggest ZUBR");
        player.Callsign.Should().Be("ŻUBR", "the original is kept until the player picks a new one");
    }

    [Theory]
    [InlineData("ŻUBR", "ZUBR")]            // Z with a dot above
    [InlineData("José", "JOSE")]            // e acute: Latin-1, but folded for the suggestion
    [InlineData("ŁUKASZ", "UKASZ")]         // L with stroke has no Latin-1 form
    public void Suggestions_fold_to_plain_uppercase(string input, string expected)
    {
        CallsignRules.Suggest(input).Should().Be(expected);
    }

    [Fact]
    public void An_email_in_the_callsign_column_is_not_storable()
    {
        CallsignRules.IsStorable("ben@example.com").Should().BeFalse();
        CallsignRules.Suggest("ben@example.com").Should().Be("BEN");
    }

    [Fact]
    public void A_missing_callsign_is_fine_at_import()
    {
        var preview = ParseCsv("Ava Brennan,ava@example.com,");

        preview.Players.Single().Callsign.Should().BeNull();
        preview.Summary.CallsignsToFix.Should().Be(0);
        CallsignRules.IsStorable(null).Should().BeTrue();
    }

    [Fact]
    public void A_callsign_over_32_characters_is_not_storable_and_the_suggestion_is_cut()
    {
        var long_ = new string('A', 40);

        CallsignRules.IsStorable(long_).Should().BeFalse();
        CallsignRules.Suggest(long_)!.Length.Should().Be(32);
    }
}
