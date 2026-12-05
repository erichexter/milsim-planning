using System.Text;
using ExcelDataReader;

namespace MilsimPlanning.Import.Readers;

/// <summary>
/// Reads .xlsx and .xls with ExcelDataReader (MIT). Legacy .xls declares single-byte code pages that .NET does
/// not carry by default, so the provider is registered once here.
/// </summary>
internal static class ExcelReader
{
    private static int _encodingRegistered;

    private static void EnsureEncodings()
    {
        if (Interlocked.Exchange(ref _encodingRegistered, 1) == 0)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
    }

    internal static Grid Read(Stream stream, ImportOptions opts)
    {
        EnsureEncodings();

        var maxRows = opts.MaxRows;

        // A spreadsheet is a zip, and ExcelDataReader loads sharedStrings.xml whole. A 1 MB upload whose
        // parts expand to gigabytes is the cheapest denial of service there is, so the parts are measured
        // before anything is parsed (ADVERSARIAL REVIEW M1).
        var zipRefusal = CheckZipExpansion(stream, opts);
        if (zipRefusal is not null) return Grid.Fatal(zipRefusal);

        IExcelDataReader reader;
        try
        {
            reader = ExcelReaderFactory.CreateReader(stream);
        }
        catch (Exception)
        {
            // Wrong file type, or a file that only claims to be a spreadsheet. Say so plainly.
            return Grid.Fatal("That file is not a spreadsheet we can read. Save it as .xlsx or .csv and try again.");
        }

        using (reader)
        {
            var raw = new List<List<string>>();
            var widestSeen = 0;
            try
            {
                do
                {
                    while (reader.Read())
                    {
                        // FieldCount follows the sheet's used range, which one stray cell at column
                        // 16,000 stretches that far. Read at most MaxColumns of it, but remember how wide
                        // it really was, because that is what decides whether to refuse the file.
                        // Read ONE column past the cap. That extra column is what makes the two cases
                        // tell themselves apart further down: a genuinely wide sheet fills it, while a
                        // sheet whose used range was stretched by one stray far-right cell leaves it
                        // blank. Measuring anything after the cut cannot distinguish them, because the
                        // cut has already removed the evidence.
                        if (reader.FieldCount > widestSeen) widestSeen = reader.FieldCount;
                        var width = Math.Min(reader.FieldCount, opts.MaxColumns + 1);
                        var cells = new List<string>(width);
                        for (var i = 0; i < width; i++)
                        {
                            var cell = CellToString(reader.GetValue(i));
                            cells.Add(cell.Length > opts.MaxCellLength ? cell[..opts.MaxCellLength] : cell);
                        }
                        raw.Add(cells);
                        if (raw.Count >= maxRows) break;
                    }
                    if (raw.Count > 0) break;    // Use the first sheet that holds anything.
                } while (reader.NextResult());
            }
            catch (Exception)
            {
                if (raw.Count == 0)
                    return Grid.Fatal("That spreadsheet could not be read to the end. Save it as .csv and try again.");
            }

            if (raw.Count == 0) return Grid.Fatal("That spreadsheet has no rows.");

            var grid = ToGrid(raw, opts, widestSeen);
            if (grid.FatalMessage is null && raw.Count >= maxRows)
            {
                grid = grid with
                {
                    Warning = $"Only the first {maxRows:N0} rows were read, so there may be players "
                              + "missing from the list below. Please split the sheet and import it in parts.",
                };
            }

            return grid;
        }
    }

    /// <summary>
    /// Turns raw sheet rows into a grid, skipping banner and merged title rows above the real header.
    /// A merged cell arrives as one filled cell followed by blanks, which is exactly what is skipped.
    /// </summary>
    private static Grid ToGrid(List<List<string>> raw, ImportOptions opts, int widestSeen)
    {
        var kept = new List<(int Line, List<string> Cells)>();
        for (var i = 0; i < raw.Count; i++)
        {
            if (raw[i].All(string.IsNullOrWhiteSpace)) continue;
            kept.Add((i + 1, raw[i]));
        }

        if (kept.Count == 0) return Grid.Fatal("That spreadsheet has no rows.");

        var headerIndex = 0;
        for (var i = 0; i < Math.Min(kept.Count, 10); i++)
        {
            var filled = kept[i].Cells.Count(c => !string.IsNullOrWhiteSpace(c));
            if (filled < 2) continue;                                // A merged banner fills one cell.
            if (kept[i].Cells.Any(c => c.Length > 120)) continue;    // A sentence is not a header.
            headerIndex = i;
            break;
        }

        var headers = kept[headerIndex].Cells.Select(h => h.Trim()).ToList();

        // A merged band above the real header: "Buyer" spanning two columns, then "Attendee" spanning two,
        // over "Name | Email | Name | Email". The band arrives as one filled cell followed by blanks, so on
        // its own it looks like the header row, the REAL header row becomes a player called "Name", and the
        // blank-headed columns get matched by their values instead -- which handed one attendee the buyer's
        // address as his own (ADVERSARIAL REVIEW M11).
        if (headerIndex + 1 < kept.Count && LooksLikeBand(headers))
        {
            var below = kept[headerIndex + 1].Cells.Select(h => h.Trim()).ToList();
            if (LooksLikeLabels(below))
            {
                headers = Combine(headers, below);
                headerIndex++;                       // the labels row is consumed, not a player
            }
        }

        // Drop trailing blank headers, which is what a stray far-right cell leaves behind.
        while (headers.Count > 0 && string.IsNullOrWhiteSpace(headers[^1])) headers.RemoveAt(headers.Count - 1);
        if (headers.Count == 0) return Grid.Fatal("That spreadsheet has no column headings.");

        // Refused, not quietly cut. A CSV this wide is refused, and a spreadsheet silently losing its
        // right-hand columns while a CSV is turned away is the kind of inconsistency that makes a leader
        // think the file was fine (re-verification 6).
        //
        // The test is how many columns actually carry a HEADING, not what the used range claims. One stray
        // cell makes a spreadsheet report thousands of columns, and that file has to be cut rather than
        // turned away (M1); a sheet with more real headings than the cap is genuinely too wide.
        var headed = headers.Count(h => !string.IsNullOrWhiteSpace(h));
        if (headed > opts.MaxColumns)
        {
            return Grid.Fatal($"That spreadsheet has {Math.Max(widestSeen, headed)} columns, which is more than the "
                              + $"{opts.MaxColumns} this can read. Please remove the extra columns and try again.");
        }

        var rows = new List<IReadOnlyList<string>>();
        var lines = new List<int>();
        for (var i = headerIndex + 1; i < kept.Count; i++)
        {
            var cells = kept[i].Cells;
            rows.Add(cells.Count > headers.Count ? cells.GetRange(0, headers.Count) : cells);
            lines.Add(kept[i].Line);
        }

        return new Grid { Headers = headers, Rows = rows, SourceRowNumbers = lines };
    }

    /// <summary>
    /// True for a row that looks like a merged band: at least one filled cell, at least one gap after a
    /// filled one, and fewer filled cells than half the width.
    /// </summary>
    private static bool LooksLikeBand(List<string> row)
    {
        var filled = row.Count(c => !string.IsNullOrWhiteSpace(c));
        if (filled == 0 || row.Count < 3) return false;
        if (filled * 2 > row.Count) return false;

        // A gap directly after a filled cell is the signature of a merged span.
        for (var i = 0; i < row.Count - 1; i++)
        {
            if (!string.IsNullOrWhiteSpace(row[i]) && string.IsNullOrWhiteSpace(row[i + 1])) return true;
        }
        return false;
    }

    /// <summary>True when every cell is a short, non-empty label, which is what a header row is.</summary>
    private static bool LooksLikeLabels(List<string> row)
    {
        if (row.Count == 0) return false;
        var nonEmpty = row.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        if (nonEmpty.Count < 2) return false;
        if (nonEmpty.Count * 2 <= row.Count) return false;      // mostly blank is not a header
        return nonEmpty.All(c => c.Length <= 40);
    }

    /// <summary>
    /// Forward-fills the band across the columns it spans and joins it to the label beneath, so
    /// "Buyer / Attendee" over "Name / Email" becomes "Buyer Name", "Buyer Email", "Attendee Name",
    /// "Attendee Email" -- headers the column matcher already knows by name.
    /// </summary>
    private static List<string> Combine(List<string> band, List<string> labels)
    {
        var width = Math.Max(band.Count, labels.Count);
        var combined = new List<string>(width);
        var current = string.Empty;

        for (var i = 0; i < width; i++)
        {
            var above = i < band.Count ? band[i] : string.Empty;
            var below = i < labels.Count ? labels[i] : string.Empty;

            if (!string.IsNullOrWhiteSpace(above)) current = above.Trim();

            combined.Add(string.IsNullOrWhiteSpace(below)
                ? current
                : string.IsNullOrWhiteSpace(current) ? below.Trim() : $"{current} {below.Trim()}");
        }

        return combined;
    }

    /// <summary>
    /// Measures a spreadsheet's zip parts and refuses one that expands out of proportion. Returns null when
    /// the file is fine, or is not a zip at all -- a legacy .xls is not, and is covered by the byte cap.
    /// </summary>
    private static string? CheckZipExpansion(Stream stream, ImportOptions opts)
    {
        var start = stream.CanSeek ? stream.Position : 0;
        try
        {
            using var zip = new System.IO.Compression.ZipArchive(stream,
                System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true);

            long uncompressed = 0, compressed = 0;
            foreach (var entry in zip.Entries)
            {
                uncompressed += entry.Length;
                compressed += entry.CompressedLength;
            }

            if (uncompressed > opts.MaxUncompressedBytes)
            {
                return "That spreadsheet expands to far more data than a roster needs. Please save the "
                       + "player rows as a .csv and upload that instead.";
            }

            if (compressed > 0 && uncompressed / compressed > opts.MaxCompressionRatio)
            {
                return "That spreadsheet is compressed in a way this cannot safely open. Please save the "
                       + "player rows as a .csv and upload that instead.";
            }

            return null;
        }
        catch (Exception)
        {
            return null;    // Not a zip: a legacy .xls, or a file that is not a spreadsheet at all.
        }
        finally
        {
            if (stream.CanSeek) stream.Position = start;
        }
    }

    private static string CellToString(object? value) => value switch
    {
        null => string.Empty,
        string s => s.Trim(),
        DateTime d => d.ToString("yyyy-MM-dd"),
        double dbl => dbl == Math.Floor(dbl) && Math.Abs(dbl) < 1e15
            ? ((long)dbl).ToString()                 // A ticket number must not become 1.02934E+04.
            : dbl.ToString("G15", System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString()?.Trim() ?? string.Empty,
    };
}
