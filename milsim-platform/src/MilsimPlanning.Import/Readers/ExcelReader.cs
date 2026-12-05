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

    internal static Grid Read(Stream stream, int maxRows)
    {
        EnsureEncodings();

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
            try
            {
                do
                {
                    while (reader.Read())
                    {
                        var cells = new List<string>(reader.FieldCount);
                        for (var i = 0; i < reader.FieldCount; i++)
                        {
                            cells.Add(CellToString(reader.GetValue(i)));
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

            return ToGrid(raw);
        }
    }

    /// <summary>
    /// Turns raw sheet rows into a grid, skipping banner and merged title rows above the real header.
    /// A merged cell arrives as one filled cell followed by blanks, which is exactly what is skipped.
    /// </summary>
    private static Grid ToGrid(List<List<string>> raw)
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
        var rows = new List<IReadOnlyList<string>>();
        var lines = new List<int>();
        for (var i = headerIndex + 1; i < kept.Count; i++)
        {
            rows.Add(kept[i].Cells);
            lines.Add(kept[i].Line);
        }

        return new Grid { Headers = headers, Rows = rows, SourceRowNumbers = lines };
    }

    private static string CellToString(object? value) => value switch
    {
        null => string.Empty,
        string s => s.Trim(),
        DateTime d => d.ToString("yyyy-MM-dd"),
        double dbl => dbl == Math.Floor(dbl) && Math.Abs(dbl) < 1e15
            ? ((long)dbl).ToString()                 // A ticket number must not become 1.02934E+04.
            : dbl.ToString("G15"),
        _ => value.ToString()?.Trim() ?? string.Empty,
    };
}
