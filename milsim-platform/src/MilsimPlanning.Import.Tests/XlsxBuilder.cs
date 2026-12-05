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

    /// <summary>
    /// Writes a sheet with one value far to the right, which is what makes a spreadsheet report a used
    /// range that wide. ExcelDataReader's FieldCount then follows it, and one ColumnMapping per column
    /// is what cost 133 MB in the review's probe (ADVERSARIAL REVIEW M1).
    /// </summary>
    internal static string WithStrayCell(
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string>> rows,
        int strayColumn)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Attendees");

        for (var c = 0; c < headers.Count; c++) sheet.Cell(1, c + 1).SetValue(headers[c]);
        for (var r = 0; r < rows.Count; r++)
            for (var c = 0; c < rows[r].Count; c++)
                sheet.Cell(r + 2, c + 1).SetValue(rows[r][c]);

        sheet.Cell(1, strayColumn).SetValue("x");

        var path = Path.Combine(Path.GetTempPath(), $"import-stray-{Guid.NewGuid():N}.xlsx");
        workbook.SaveAs(path);
        return path;
    }

    /// <summary>
    /// Writes a sheet where the ticket number is a NUMBER and the date is a DATE, which is how a real
    /// export stores them. Everything else here writes strings, so the numeric and date branches of
    /// CellToString were never exercised (ADVERSARIAL REVIEW m12).
    /// </summary>
    internal static string WithTypedCells()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Attendees");

        sheet.Cell(1, 1).SetValue("Attendee Name");
        sheet.Cell(1, 2).SetValue("Attendee Email");
        sheet.Cell(1, 3).SetValue("Order #");
        sheet.Cell(1, 4).SetValue("Purchased");

        sheet.Cell(2, 1).SetValue("Ava Brennan");
        sheet.Cell(2, 2).SetValue("ava@example.com");
        sheet.Cell(2, 3).SetValue(10188);                            // a number, not text
        sheet.Cell(2, 4).SetValue(new DateTime(2026, 12, 1));        // a real date

        var path = Path.Combine(Path.GetTempPath(), $"import-typed-{Guid.NewGuid():N}.xlsx");
        workbook.SaveAs(path);
        return path;
    }

    /// <summary>
    /// Writes a sheet with a MERGED two-row header: "Buyer" spanning two columns and "Attendee" spanning
    /// two, over "Name | Email | Name | Email". This is how ticketing sites lay out an order export, and
    /// it is the shape that handed an attendee the buyer's address (ADVERSARIAL REVIEW M11).
    /// </summary>
    internal static string WithMergedBandHeader()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Orders");

        sheet.Cell(1, 1).SetValue("Buyer");
        sheet.Range(1, 1, 1, 2).Merge();
        sheet.Cell(1, 3).SetValue("Attendee");
        sheet.Range(1, 3, 1, 4).Merge();

        sheet.Cell(2, 1).SetValue("Name");
        sheet.Cell(2, 2).SetValue("Email");
        sheet.Cell(2, 3).SetValue("Name");
        sheet.Cell(2, 4).SetValue("Email");

        sheet.Cell(3, 1).SetValue("Dana Ruiz");
        sheet.Cell(3, 2).SetValue("dana@example.com");
        sheet.Cell(3, 3).SetValue("Luis Ruiz");
        sheet.Cell(3, 4).SetValue("luis@example.com");

        sheet.Cell(4, 1).SetValue("Dana Ruiz");
        sheet.Cell(4, 2).SetValue("dana@example.com");
        sheet.Cell(4, 3).SetValue("Ana Ruiz");
        sheet.Cell(4, 4).SetValue(string.Empty);          // no address of her own

        var path = Path.Combine(Path.GetTempPath(), $"import-band-{Guid.NewGuid():N}.xlsx");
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
