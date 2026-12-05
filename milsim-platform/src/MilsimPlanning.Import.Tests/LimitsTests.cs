using System.Text;
using FluentAssertions;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// ADVERSARIAL REVIEW M1. A roster upload comes from a browser, so its size and shape are not the leader's
/// good intentions -- they are whatever arrives. Every limit answers with a sentence a leader can read
/// rather than an exception, because this library promises never to throw on bad input.
/// </summary>
public class LimitsTests
{
    private static ImportPreview Parse(byte[] bytes, string name, ImportOptions? opts = null) =>
        ImportEngine.Parse(new MemoryStream(bytes), name, opts ?? new ImportOptions());

    [Fact]
    public void A_file_over_the_byte_cap_is_refused_with_a_sentence()
    {
        var opts = new ImportOptions { MaxBytes = 4096 };
        var big = Encoding.UTF8.GetBytes("Name,Email\n" + string.Concat(
            Enumerable.Range(0, 500).Select(i => $"Player {i},p{i}@example.com\n")));

        big.Length.Should().BeGreaterThan(opts.MaxBytes, "the fixture has to actually exceed the cap");

        var preview = Parse(big, "huge.csv", opts);

        preview.IsFatal.Should().BeTrue();
        preview.FatalMessage.Should().Contain("larger than");
    }

    [Fact]
    public void A_file_just_under_the_byte_cap_is_read_normally()
    {
        // The counter-check. A cap that refuses everything would pass the test above.
        var text = "Name,Email\nAva Brennan,ava@example.com\n";
        var opts = new ImportOptions { MaxBytes = 4096 };

        var preview = Parse(Encoding.UTF8.GetBytes(text), "small.csv", opts);

        preview.IsFatal.Should().BeFalse();
        preview.Players.Should().ContainSingle();
    }

    [Fact]
    public void A_file_with_too_many_columns_is_refused()
    {
        var opts = new ImportOptions { MaxColumns = 20 };
        var header = string.Join(',', Enumerable.Range(0, 50).Select(i => $"Col{i}"));
        var row = string.Join(',', Enumerable.Range(0, 50).Select(i => $"v{i}"));

        var preview = Parse(Encoding.UTF8.GetBytes($"{header}\n{row}\n"), "wide.csv", opts);

        preview.IsFatal.Should().BeTrue();
        preview.FatalMessage.Should().Contain("columns");
    }

    [Fact]
    public void Trailing_empty_columns_do_not_count_toward_the_column_cap()
    {
        // A sheet saved with empty selected columns writes trailing commas. Those are not columns the
        // leader has to map, so refusing the file over them would be wrong.
        var opts = new ImportOptions { MaxColumns = 5 };
        var text = "Name,Email,,,,,,,,,,,\nAva Brennan,ava@example.com,,,,,,,,,,,\n";

        var preview = Parse(Encoding.UTF8.GetBytes(text), "padded.csv", opts);

        preview.IsFatal.Should().BeFalse();
        preview.Columns.Should().HaveCount(2);
        preview.Players.Single().Email.Should().Be("ava@example.com");
    }

    [Fact]
    public void An_enormous_cell_is_cut_rather_than_kept_whole()
    {
        var opts = new ImportOptions { MaxCellLength = 50 };
        var huge = new string('x', 5_000);

        var preview = Parse(Encoding.UTF8.GetBytes($"Name,Email\n{huge},ava@example.com\n"), "fat.csv", opts);

        preview.IsFatal.Should().BeFalse();
        preview.Players.Single().Name!.Length.Should().BeLessThanOrEqualTo(50);
    }

    [Fact]
    public void A_long_team_cell_does_not_take_the_process_down()
    {
        // ADVERSARIAL REVIEW B3. This used to be an uncatchable stack overflow, which ends the whole API
        // rather than one request, so the assertion is really "we got here at all".
        var team = new string('B', 400_000);
        var text = $"Name,Email,Team\nAva Brennan,ava@example.com,{team}\n";

        var preview = ImportEngine.ParseText(text, "signups.csv", new ImportOptions { SideFilter = "BLUFOR" });

        preview.Should().NotBeNull();
        preview.IsFatal.Should().BeFalse();
    }

    [Fact]
    public void Reading_only_the_first_rows_is_said_out_loud()
    {
        // ADVERSARIAL REVIEW m1: truncation used to be silent, which looks exactly like a short file.
        var opts = new ImportOptions { MaxRows = 10 };
        var text = "Name,Email\n" + string.Concat(
            Enumerable.Range(0, 20).Select(i => $"Player {i},p{i}@example.com\n"));

        var preview = Parse(Encoding.UTF8.GetBytes(text), "many.csv", opts);

        preview.Players.Count.Should().BeLessThan(20);
        preview.Issues.Should().Contain(i => i.Kind == RowIssueKind.FileWarning,
            "the leader must be told rows were left behind");
    }

    [Fact]
    public void A_file_inside_every_limit_raises_no_warning()
    {
        var preview = Parse(Encoding.UTF8.GetBytes("Name,Email\nAva Brennan,ava@example.com\n"), "fine.csv");

        preview.Issues.Should().NotContain(i => i.Kind == RowIssueKind.FileWarning);
    }

    [Fact]
    public void A_stray_cell_far_to_the_right_does_not_create_thousands_of_columns()
    {
        // The probe that found this: 1,000 rows plus one value at column 16,000 produced 16,000
        // ColumnMappings and 133 MB of heap.
        var path = XlsxBuilder.WithStrayCell(
            headers: ["Name", "Email"],
            rows: [["Ava Brennan", "ava@example.com"]],
            strayColumn: 4_000);

        using var stream = File.OpenRead(path);
        var preview = ImportEngine.Parse(stream, "stray.xlsx", new ImportOptions());

        preview.Columns.Count.Should().BeLessThanOrEqualTo(200);
        preview.Players.Should().ContainSingle();
        preview.Players.Single().Email.Should().Be("ava@example.com");
    }
}
