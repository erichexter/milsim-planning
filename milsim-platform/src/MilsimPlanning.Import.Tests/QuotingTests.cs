using FluentAssertions;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// ADVERSARIAL REVIEW M3. Airsoft sign-up sheets are full of nicknames in quotes, and under strict
/// RFC 4180 one unbalanced quote opens a section that swallows the rest of the file. The old behavior was
/// the worst possible shape of failure: 51 rows became 1 player, with no issue and no fatal message, so
/// the leader saw a clean screen with fifty people missing from it.
/// </summary>
public class QuotingTests
{
    private static ImportPreview Parse(string text) =>
        ImportEngine.ParseText(text, "signups.csv", new ImportOptions());

    private static string Sheet(string nameOnRowTwo)
    {
        var lines = new List<string> { "Name,Email,Callsign" };
        lines.Add($"{nameOnRowTwo},doc@example.com,DOC");
        for (var i = 2; i <= 50; i++) lines.Add($"Player {i:D2},p{i:D2}@example.com,SIGN{i:D2}");
        return string.Join('\n', lines) + "\n";
    }

    [Fact]
    public void A_nickname_in_quotes_keeps_every_other_row()
    {
        // The reviewer's probe: one cell reading Sam "Doc Patel, with an odd number of quotes.
        var preview = Parse(Sheet("Sam \"Doc Patel"));

        preview.Players.Should().HaveCount(50, "one stray quote must not eat the file");
        preview.IsFatal.Should().BeFalse();
    }

    [Fact]
    public void A_nickname_in_balanced_quotes_is_kept_as_written()
    {
        var preview = Parse(Sheet("Sam \"Doc\" Patel"));

        preview.Players.Should().HaveCount(50);
        preview.Players[0].Name.Should().Be("Sam \"Doc\" Patel");
    }

    [Fact]
    public void A_mid_cell_quote_needs_no_warning_because_nothing_was_lost()
    {
        // Sam "Doc Patel never opens a quoted section at all now, so there is nothing to warn about.
        var preview = Parse(Sheet("Sam \"Doc Patel"));

        preview.Players.Should().HaveCount(50);
        preview.Players[0].Name.Should().Be("Sam \"Doc Patel");
        preview.Issues.Should().NotContain(i => i.Kind == RowIssueKind.FileWarning);
    }

    [Fact]
    public void A_quote_that_opens_a_cell_and_never_closes_is_reported_and_loses_nobody()
    {
        // This is the case that genuinely cannot be parsed: the quote is in the first position, so it does
        // open a section, and the file ends while still inside it. The file is read again with quoting off.
        const string text = "Name,Email,Callsign\n"
                            + "\"Sam Patel,doc@example.com,DOC\n"
                            + "Ava Brennan,ava@example.com,HAWK\n";

        var preview = Parse(text);

        preview.Players.Should().HaveCount(2, "the row after the stray quote is still a player");
        preview.Players.Select(p => p.Email).Should().Equal("doc@example.com", "ava@example.com");
        preview.Issues.Single(i => i.Kind == RowIssueKind.FileWarning)
            .Message.Should().Contain("not closed");
    }

    [Fact]
    public void A_properly_quoted_cell_containing_the_delimiter_still_works()
    {
        // The counter-check: leniency must not break real RFC 4180 quoting, which is how a team name with
        // a comma in it survives at all.
        const string text = "Name,Email,Team\n\"Brennan, Ava\",ava@example.com,\"Bravo-6, Blue Section\"\n";

        var preview = Parse(text);

        var player = preview.Players.Should().ContainSingle().Subject;
        player.Name.Should().Be("Brennan, Ava");
        player.Team.Should().Be("Bravo-6, Blue Section");
        preview.Issues.Should().NotContain(i => i.Kind == RowIssueKind.FileWarning);
    }

    [Fact]
    public void A_doubled_quote_inside_a_quoted_cell_is_one_quote()
    {
        const string text = "Name,Email\n\"Sam \"\"Doc\"\" Patel\",doc@example.com\n";

        Parse(text).Players.Should().ContainSingle()
            .Which.Name.Should().Be("Sam \"Doc\" Patel");
    }

    [Fact]
    public void A_formula_with_an_inner_comma_is_still_misread_but_never_silently()
    {
        // KNOWN LIMITATION, pinned deliberately rather than left to be discovered.
        //
        // A raw =HYPERLINK("http://x","Click") is not valid CSV: Excel itself exports it fully quoted.
        // Written raw, its inner comma is a real delimiter, so the row gains a column and the email
        // shifts into the callsign position. Leniency does not fix that and was never meant to.
        //
        // What matters for M3 is that it is no longer SILENT: the shifted row raises both a "that is not
        // an email" issue and an unstorable-callsign issue against row 2, so the leader is looking at two
        // red marks on exactly the row that is wrong. Making the parser formula-aware is a separate piece
        // of work; losing fifty people without a word was the defect.
        const string text = "Name,Email,Callsign\n=HYPERLINK(\"http://x\",\"Click\"),ava@example.com,HAWK\n";

        var preview = Parse(text);

        preview.Players.Should().ContainSingle();
        preview.Issues.Should().Contain(i => i.Kind == RowIssueKind.NotAnEmail && i.SourceRow == 2);
        preview.Issues.Should().Contain(i => i.Kind == RowIssueKind.UnstorableCallsign && i.SourceRow == 2);
    }
}
