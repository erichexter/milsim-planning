using ClosedXML.Excel;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// Writes a genuine .xlsx from a CSV fixture, so the Excel path is tested against a real workbook rather than
/// a stand-in. ClosedXML is test-only (MIT); the library itself reads with ExcelDataReader.
/// </summary>
internal static class XlsxBuilder
{
    internal static string FromCsv(string csvPath, string sheetName = "Attendees")
    {
        var rows = File.ReadAllLines(csvPath).Select(SplitCsvLine).ToList();
        return FromRows(rows, sheetName);
    }

    internal static string FromRows(IReadOnlyList<IReadOnlyList<string>> rows, string sheetName = "Sheet1")
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(sheetName);

        for (var r = 0; r < rows.Count; r++)
        {
            for (var c = 0; c < rows[r].Count; c++)
            {
                sheet.Cell(r + 1, c + 1).SetValue(rows[r][c]);
            }
        }

        var path = Path.Combine(Path.GetTempPath(), $"import-test-{Guid.NewGuid():N}.xlsx");
        workbook.SaveAs(path);
        return path;
    }

    /// <summary>A small CSV splitter, enough for the fixtures this helper reads.</summary>
    private static List<string> SplitCsvLine(string line)
    {
        var cells = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                    else inQuotes = false;
                }
                else current.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { cells.Add(current.ToString()); current.Clear(); }
            else current.Append(c);
        }

        cells.Add(current.ToString());
        return cells;
    }
}
