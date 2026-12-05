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

    /// <summary>
    /// Set when the file was re-read because its quoting was unbalanced. The rows are usable, but the
    /// leader has to be told, because a stray quote is exactly the kind of fault that otherwise shows up
    /// as "most of my players are missing" (ADVERSARIAL REVIEW M3).
    /// </summary>
    public string? Warning { get; init; }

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
    static DelimitedReader()
    {
        // Needed for code page 1252 below. ExcelReader registers this too, but a CSV import never touches
        // ExcelReader, so relying on that would leave the fallback quietly degraded to Latin-1.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    private static readonly char[] Candidates = [',', '\t', ';', '|'];

    internal static Grid Read(string text, ImportOptions opts)
    {
        if (string.IsNullOrWhiteSpace(text)) return Grid.Fatal("That file or paste is empty.");

        var maxRows = opts.MaxRows;
        text = StripBom(text);
        var delimiter = SniffDelimiter(text);
        var allRows = Parse(text, delimiter, maxRows, out var unterminated);

        string? warning = null;

        // Hitting the row cap means rows were left behind. Saying nothing looks exactly like a short file
        // (ADVERSARIAL REVIEW m1).
        if (allRows.Count >= maxRows)
        {
            warning = $"Only the first {maxRows:N0} rows were read, so there may be players missing from "
                      + "the list below. Please split the file and import it in parts.";
        }

        if (unterminated)
        {
            // The file ended inside a quoted section, so the quoting cannot be trusted at all. Read it
            // again with quoting switched off: a cell keeps its stray quote as a character, which is far
            // better than losing every row after the one that opened it.
            warning = "A quotation mark on one row is not closed, so quoted cells were ignored and the "
                      + "quote marks were kept as text. Check the rows below before you send them.";
            allRows = ParseWithoutQuotes(text, delimiter, maxRows);
        }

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

        // Trailing empty headers come from a stray value far to the right, or from a sheet saved with
        // selected-but-empty columns. They are not columns anybody wants to map.
        while (headers.Count > 0 && string.IsNullOrWhiteSpace(headers[^1])) headers.RemoveAt(headers.Count - 1);

        if (headers.Count == 0) return Grid.Fatal("That file has no column headings.");

        if (headers.Count > opts.MaxColumns)
        {
            return Grid.Fatal($"That file has {headers.Count} columns, which is more than the "
                              + $"{opts.MaxColumns} this can read. Please remove the extra columns and try again.");
        }

        var rows = new List<IReadOnlyList<string>>();
        var lines = new List<int>();
        for (var i = headerIndex + 1; i < kept.Count; i++)
        {
            rows.Add(Trim(kept[i].Cells, headers.Count, opts.MaxCellLength));
            lines.Add(kept[i].Line);
        }

        return new Grid { Headers = headers, Rows = rows, SourceRowNumbers = lines, Warning = warning };
    }

    /// <summary>
    /// Cuts a row to the width of the header and each cell to a sane length. A cell longer than this is
    /// never a name, an email or a callsign, and keeping megabytes of it costs memory on every row.
    /// </summary>
    private static List<string> Trim(List<string> cells, int width, int maxCell)
    {
        var trimmed = new List<string>(Math.Min(cells.Count, width));
        for (var i = 0; i < cells.Count && i < width; i++)
        {
            var cell = cells[i];
            trimmed.Add(cell.Length > maxCell ? cell[..maxCell] : cell);
        }
        return trimmed;
    }

    /// <summary>Splits on the delimiter and newlines only, treating a quote as an ordinary character.</summary>
    private static List<List<string>> ParseWithoutQuotes(string text, char delimiter, int maxRows)
    {
        var rows = new List<List<string>>();
        foreach (var line in text.Split('\n'))
        {
            if (rows.Count >= maxRows) break;
            rows.Add([.. line.TrimEnd('\r').Split(delimiter)]);
        }
        return rows;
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

    /// <summary>
    /// Splits the text into rows. Lenient on purpose, in two ways that both come from real sign-up sheets.
    ///
    /// A double quote only opens a quoted section at the START of a cell. Airsoft rosters are full of
    /// nicknames written as Sam "Doc" Patel, and under strict RFC 4180 that bare quote opens a section
    /// that runs to the next quote -- or, with an odd number of them, to the end of the file. The result
    /// was a 51-row file collapsing to 1 player with no issue raised at all: fifty people silently gone
    /// (ADVERSARIAL REVIEW M3).
    ///
    /// If the text still ends inside a quoted section, the quoting was unbalanced, and the caller is told
    /// through <paramref name="unterminatedQuote"/> so it can re-read the file with quoting off rather
    /// than hand back a plausible-looking fragment.
    /// </summary>
    private static List<List<string>> Parse(string text, char delimiter, int maxRows, out bool unterminatedQuote)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var inQuotes = false;
        var atCellStart = true;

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
                    // Only a quote at the start of a cell opens a section. Anywhere else it is part of a
                    // name, as in Sam "Doc" Patel. Leading whitespace still counts as the start, because
                    // exports write `, "Bravo, 6"` and the space must not stop the quote from protecting
                    // the comma inside (re-verification 3).
                    if (atCellStart)
                    {
                        inQuotes = true;
                        cell.Clear();           // drop any spaces that preceded the quote
                    }
                    else cell.Append('"');
                    break;
                case '\r':
                    break; // handled by \n
                case '\n':
                    row.Add(cell.ToString());
                    cell.Clear();
                    rows.Add(row);
                    row = [];
                    if (rows.Count >= maxRows) { unterminatedQuote = false; return rows; }
                    break;
                default:
                    if (c == delimiter) { row.Add(cell.ToString()); cell.Clear(); }
                    else cell.Append(c);
                    break;
            }

            // The next character starts a new cell only just after a delimiter or a line break.
            // A new cell begins after a delimiter or a line break, and whitespace does not end it.
            atCellStart = c == delimiter || c == '\n' || c == '\r'
                          || (atCellStart && char.IsWhiteSpace(c));
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add(row);
        }

        unterminatedQuote = inQuotes;
        return rows;
    }

    internal static string StripBom(string text) =>
        text.Length > 0 && text[0] == '﻿' ? text[1..] : text;

    /// <summary>
    /// Reads the stream as text, honoring a byte-order mark when there is one.
    ///
    /// Without a BOM, UTF-8 is tried in STRICT mode and Windows-1252 is the fallback. This is not a
    /// theoretical nicety: Excel on Windows writes "CSV (Comma delimited)" as ANSI, which is the single
    /// most common way a leader produces a CSV. Decoding those bytes as UTF-8 with the usual replacement
    /// behavior turns "Jose Pena" with its accents into U+FFFD characters, and a callsign like PENA then
    /// becomes unstorable with the suggestion "PEA" -- a silently mangled name rather than an error
    /// anybody could see (ADVERSARIAL REVIEW M4).
    /// </summary>
    internal static string ReadText(Stream stream)
    {
        // The stream has to be read twice if the first decode fails, so buffer it.
        byte[] bytes;
        if (stream is MemoryStream ms && ms.TryGetBuffer(out var seg))
        {
            bytes = seg.AsSpan().ToArray();
        }
        else
        {
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            bytes = buffer.ToArray();
        }

        // A byte-order mark is the author telling us outright; believe it.
        if (HasBom(bytes))
        {
            using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }

        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(bytes);
        }
        catch (ArgumentException)
        {
            // Not valid UTF-8, so these are almost certainly Windows-1252 bytes from Excel. 1252 maps every
            // byte, so this cannot fail in turn.
            try
            {
                return Encoding.GetEncoding(1252).GetString(bytes);
            }
            catch (Exception)
            {
                // The code-page provider is registered in ExcelReader's static constructor; if it somehow
                // is not, Latin-1 is built in and close enough to read the names.
                return Encoding.Latin1.GetString(bytes);
            }
        }
    }

    /// <summary>True for a UTF-8, UTF-16 or UTF-32 byte-order mark.</summary>
    private static bool HasBom(byte[] b) =>
        (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF)      // UTF-8
        || (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE)                   // UTF-16 LE / UTF-32 LE
        || (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF);                  // UTF-16 BE
}
