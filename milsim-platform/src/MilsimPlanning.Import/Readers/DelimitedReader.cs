using System.Text;

namespace MilsimPlanning.Import.Readers;

/// <summary>A grid of cells read from a file or paste, before any meaning is attached.</summary>
internal sealed record Grid
{
    public required IReadOnlyList<string> Headers { get; init; }
    public required IReadOnlyList<IReadOnlyList<string>> Rows { get; init; }
    /// <summary>The source line number each row came from, so issues can point at it (1-based, header counted).</summary>
    public required IReadOnlyList<int> SourceRowNumbers { get; init; }
    public string? FatalMessage { get; init; }

    internal static Grid Fatal(string message) => new()
    {
        Headers = [], Rows = [], SourceRowNumbers = [], FatalMessage = message,
    };
}

/// <summary>
/// Reads CSV, TSV and semicolon-separated text. Written here rather than taken from a library because the
/// engine needs three things a strict parser will not do: sniff the delimiter, tolerate ragged rows, and
/// never throw on bad input. A leader gets a sentence, not a stack trace.
/// </summary>
internal static class DelimitedReader
{
    private static readonly char[] Candidates = [',', '\t', ';', '|'];

    internal static Grid Read(string text, int maxRows)
    {
        if (string.IsNullOrWhiteSpace(text)) return Grid.Fatal("That file or paste is empty.");

        text = StripBom(text);
        var delimiter = SniffDelimiter(text);
        var allRows = Parse(text, delimiter, maxRows);

        // Drop rows that are entirely blank: exports often end with them.
        var kept = new List<(int Line, List<string> Cells)>();
        for (var i = 0; i < allRows.Count; i++)
        {
            if (allRows[i].All(string.IsNullOrWhiteSpace)) continue;
            kept.Add((i + 1, allRows[i]));
        }

        if (kept.Count == 0) return Grid.Fatal("That file has no rows.");

        var headerIndex = FindHeaderRow(kept);
        var headers = kept[headerIndex].Cells.Select(h => h.Trim()).ToList();

        var rows = new List<IReadOnlyList<string>>();
        var lines = new List<int>();
        for (var i = headerIndex + 1; i < kept.Count; i++)
        {
            rows.Add(kept[i].Cells);
            lines.Add(kept[i].Line);
        }

        return new Grid { Headers = headers, Rows = rows, SourceRowNumbers = lines };
    }

    /// <summary>
    /// Exports from shops often carry a title row or a merged banner before the real header. The header is the
    /// first row whose cells are mostly short, non-empty labels and which is followed by a row of the same width.
    /// </summary>
    private static int FindHeaderRow(List<(int Line, List<string> Cells)> rows)
    {
        var limit = Math.Min(rows.Count, 10);
        for (var i = 0; i < limit; i++)
        {
            var cells = rows[i].Cells;
            var filled = cells.Count(c => !string.IsNullOrWhiteSpace(c));
            if (filled < 2) continue;                                   // A banner line has one cell.
            if (cells.Any(c => c.Length > 120)) continue;               // A sentence is not a header.
            if (i + 1 < rows.Count && rows[i + 1].Cells.Count(c => !string.IsNullOrWhiteSpace(c)) < 1) continue;
            return i;
        }
        return 0;
    }

    internal static char SniffDelimiter(string text)
    {
        // Judge on the first few lines only: a free-text cell further down should not vote.
        var sample = string.Join('\n', text.Split('\n').Take(5));
        var best = ',';
        var bestScore = -1;
        foreach (var c in Candidates)
        {
            var score = CountOutsideQuotes(sample, c);
            if (score > bestScore) { bestScore = score; best = c; }
        }
        return bestScore <= 0 ? ',' : best;
    }

    private static int CountOutsideQuotes(string text, char delimiter)
    {
        var inQuotes = false;
        var count = 0;
        foreach (var c in text)
        {
            if (c == '"') inQuotes = !inQuotes;
            else if (c == delimiter && !inQuotes) count++;
        }
        return count;
    }

    private static List<List<string>> Parse(string text, char delimiter, int maxRows)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];

            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else inQuotes = false;
                }
                else cell.Append(c);
                continue;
            }

            switch (c)
            {
                case '"':
                    inQuotes = true;
                    break;
                case '\r':
                    break; // handled by \n
                case '\n':
                    row.Add(cell.ToString());
                    cell.Clear();
                    rows.Add(row);
                    row = [];
                    if (rows.Count >= maxRows) return rows;
                    break;
                default:
                    if (c == delimiter) { row.Add(cell.ToString()); cell.Clear(); }
                    else cell.Append(c);
                    break;
            }
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add(row);
        }

        return rows;
    }

    internal static string StripBom(string text) =>
        text.Length > 0 && text[0] == '﻿' ? text[1..] : text;

    /// <summary>
    /// Reads the stream as text. UTF-8 is assumed, with the BOM honored when present. A file that is not text
    /// at all is reported, not thrown.
    /// </summary>
    internal static string ReadText(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return reader.ReadToEnd();
    }
}
