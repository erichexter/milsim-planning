using System.Text;
using FluentAssertions;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// ADVERSARIAL REVIEW M4. Excel on Windows saves "CSV (Comma delimited)" as ANSI, not UTF-8, so this is
/// the ordinary case rather than an exotic one. Decoded as UTF-8 with replacement, an accented name turns
/// into U+FFFD and the player is silently mangled: no error, no issue, just a wrong name on the roster.
/// </summary>
public class EncodingTests
{
    static EncodingTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static ImportPreview ParseBytes(byte[] bytes, string fileName = "signups.csv") =>
        ImportEngine.Parse(new MemoryStream(bytes), fileName, new ImportOptions());

    private const string Csv = "Name,Email,Callsign\nJosé Peña,jose@example.com,PEÑA\nAva Brennan,ava@example.com,HAWK\n";

    [Fact]
    public void A_windows_1252_csv_keeps_its_accents()
    {
        var bytes = Encoding.GetEncoding(1252).GetBytes(Csv);

        var preview = ParseBytes(bytes);

        var jose = preview.Players.Should().ContainSingle(p => p.Email == "jose@example.com").Subject;
        jose.Name.Should().Be("José Peña");
        jose.Name.Should().NotContain("�", "a replacement character means the bytes were misread");
    }

    [Fact]
    public void A_correctly_decoded_accented_callsign_is_storable_and_needs_no_suggestion()
    {
        // This is where the bug showed its teeth. Ñ is U+00D1, inside the Latin-1 range Tracking stores,
        // so PEÑA is a perfectly good callsign and the leader should never be asked about it. Misread as
        // UTF-8 it becomes U+FFFD, which is NOT storable, so the leader was being told to rename a
        // callsign that was fine, and the offered suggestion had the accented letters missing.
        var bytes = Encoding.GetEncoding(1252).GetBytes(Csv);

        var jose = ParseBytes(bytes).Players.Single(p => p.Email == "jose@example.com");

        jose.Callsign.Should().Be("PEÑA");
        jose.Issues.Should().NotContain(i => i.Kind == RowIssueKind.UnstorableCallsign,
            "an accented callsign inside Latin-1 is storable as it stands");
    }

    [Fact]
    public void A_callsign_outside_latin1_is_still_folded_to_an_ascii_suggestion()
    {
        // The counter-check, so the test above is not just asserting that nothing ever happens: Ż is
        // U+017B, outside Latin-1, so it genuinely cannot be stored and a suggestion is due.
        var bytes = Encoding.UTF8.GetBytes("Name,Email,Callsign\nPiotr Nowak,p@example.com,ŻUBR\n");

        var issue = ParseBytes(bytes).Players.Single().Issues
            .Single(i => i.Kind == RowIssueKind.UnstorableCallsign);

        issue.Suggestion.Should().Be("ZUBR");
    }

    [Fact]
    public void A_utf8_csv_with_no_bom_still_reads_as_utf8()
    {
        // The fallback must not fire on valid UTF-8, which would mojibake every correct file.
        var bytes = new UTF8Encoding(false).GetBytes(Csv);

        ParseBytes(bytes).Players.Single(p => p.Email == "jose@example.com").Name.Should().Be("José Peña");
    }

    [Fact]
    public void A_utf8_csv_with_a_bom_still_reads_as_utf8()
    {
        var bytes = new UTF8Encoding(true).GetBytes(Csv);

        var preview = ParseBytes(bytes);

        preview.Players.Single(p => p.Email == "jose@example.com").Name.Should().Be("José Peña");
        preview.Columns[0].SourceColumn.Should().Be("Name", "the BOM is not part of the first header");
    }

    [Fact]
    public void A_utf16_csv_from_excels_unicode_text_option_reads_correctly()
    {
        var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(Csv)).ToArray();

        ParseBytes(bytes).Players.Single(p => p.Email == "jose@example.com").Name.Should().Be("José Peña");
    }

    [Fact]
    public void Plain_ascii_is_unaffected()
    {
        var bytes = Encoding.ASCII.GetBytes("Name,Email\nAva Brennan,ava@example.com\n");

        ParseBytes(bytes).Players.Single().Name.Should().Be("Ava Brennan");
    }
}
