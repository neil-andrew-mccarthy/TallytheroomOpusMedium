using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using CsvHelper;
using CsvHelper.Configuration;

namespace TallyTheRoom.Api.Spreadsheets;

public record Sheet(List<string> Headers, List<string[]> Rows);

public class SpreadsheetException(string message) : Exception(message);

/// <summary>Reads the first sheet of a .csv or .xlsx file as text: a header row, then data rows.</summary>
public static class SpreadsheetReader
{
    public const long MaxBytes = 10 * 1024 * 1024;
    public const int MaxRows = 20_000;
    public const int MaxColumns = 100;

    public static async Task<Sheet> ReadAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length == 0) throw new SpreadsheetException("The file is empty.");
        if (file.Length > MaxBytes) throw new SpreadsheetException("The file is larger than 10 MB. Split it into smaller files.");

        // Copied into memory first: both libraries need to seek, and the size is already capped.
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        buffer.Position = 0;

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        var sheet = extension switch
        {
            ".csv" or ".txt" => ReadCsv(buffer.ToArray()),
            ".xlsx" => ReadXlsx(buffer),
            ".xls" => throw new SpreadsheetException("Old .xls files are not supported. In Excel, use Save As and choose .xlsx."),
            _ => throw new SpreadsheetException("Upload a .csv or .xlsx file."),
        };
        if (sheet.Headers.Count == 0 || sheet.Headers.All(string.IsNullOrWhiteSpace))
            throw new SpreadsheetException("The first row should contain column names, such as Email and First name.");
        return sheet;
    }

    private static Sheet ReadCsv(byte[] bytes)
    {
        var config = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            DetectDelimiter = true,
            HasHeaderRecord = false,
            BadDataFound = null,
            MissingFieldFound = null,
        };
        using var reader = new StringReader(Decode(bytes));
        using var csv = new CsvReader(reader, config);
        var rows = new List<string[]>();
        while (csv.Read())
        {
            var record = csv.Parser.Record ?? [];
            if (rows.Count == 0 && record.All(string.IsNullOrWhiteSpace)) continue;
            rows.Add(record.Take(MaxColumns).ToArray());
            if (rows.Count > MaxRows + 1) throw TooManyRows();
        }
        return Split(rows);
    }

    /// <summary>UTF-8 when valid, otherwise the Western European encoding older Excel versions use for CSV.</summary>
    private static string Decode(byte[] bytes)
    {
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); }
    }

    private static Sheet ReadXlsx(Stream stream)
    {
        XLWorkbook workbook;
        try { workbook = new XLWorkbook(stream); }
        catch (Exception) { throw new SpreadsheetException("This file could not be read as an Excel workbook."); }

        using (workbook)
        {
            var worksheet = workbook.Worksheets.FirstOrDefault(w => w.Visibility == XLWorksheetVisibility.Visible)
                ?? throw new SpreadsheetException("The workbook has no sheets.");
            var used = worksheet.RangeUsed();
            if (used is null) throw new SpreadsheetException("The first sheet is empty.");

            var lastColumn = Math.Min(used.LastColumn().ColumnNumber(), MaxColumns);
            var rows = new List<string[]>();
            foreach (var row in used.Rows())
            {
                var values = new string[lastColumn];
                for (var c = 1; c <= lastColumn; c++) values[c - 1] = CellText(row.WorksheetRow().Cell(c));
                if (values.All(string.IsNullOrWhiteSpace)) continue;
                rows.Add(values);
                if (rows.Count > MaxRows + 1) throw TooManyRows();
            }
            return Split(rows);
        }
    }

    private static string CellText(IXLCell cell)
    {
        // Dates are written the UK way. Everything else appears as the user sees it in Excel.
        if (cell.DataType == XLDataType.DateTime) return cell.GetDateTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        try { return cell.GetFormattedString(); }
        catch (Exception) { return cell.Value.ToString(CultureInfo.InvariantCulture); }
    }

    private static Sheet Split(List<string[]> rows) => rows.Count == 0
        ? new Sheet([], [])
        : new Sheet(rows[0].Select(h => h.Trim()).ToList(), rows.Skip(1).ToList());

    private static SpreadsheetException TooManyRows() =>
        new($"The file has more than {MaxRows:N0} rows. Split it into smaller files.");
}

/// <summary>Writes a table as .csv or .xlsx, with dates shown as DD/MM/YYYY.</summary>
public static class SpreadsheetWriter
{
    public static IResult File(string format, string name, IReadOnlyList<string> headers, IEnumerable<object?[]> rows)
    {
        var stamp = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return format == "xlsx"
            ? Results.File(Xlsx(headers, rows), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{name}-{stamp}.xlsx")
            : Results.File(Csv(headers, rows), "text/csv; charset=utf-8", $"{name}-{stamp}.csv");
    }

    private static byte[] Csv(IReadOnlyList<string> headers, IEnumerable<object?[]> rows)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        using (var csv = new CsvWriter(writer, CultureInfo.InvariantCulture))
        {
            foreach (var h in headers) csv.WriteField(h);
            csv.NextRecord();
            foreach (var row in rows)
            {
                foreach (var value in row) csv.WriteField(CsvText(value));
                csv.NextRecord();
            }
        }
        // The byte order mark makes Excel read the file as UTF-8, so names and £ signs survive.
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(writer.ToString())).ToArray();
    }

    private static string CsvText(object? value)
    {
        var text = value switch
        {
            null => "",
            DateOnly d => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            DateTime d => d.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };
        // Spreadsheet programs run cells that start with these as formulas. Imported data is untrusted.
        return text.Length > 0 && "=+-@\t\r".Contains(text[0]) ? "'" + text : text;
    }

    private static byte[] Xlsx(IReadOnlyList<string> headers, IEnumerable<object?[]> rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Export");
        for (var c = 0; c < headers.Count; c++) sheet.Cell(1, c + 1).Value = headers[c];
        sheet.Row(1).Style.Font.Bold = true;

        var r = 2;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++)
            {
                var cell = sheet.Cell(r, c + 1);
                // Strings set this way are stored as text, never as formulas.
                switch (row[c])
                {
                    case null: break;
                    case DateOnly d:
                        cell.Value = d.ToDateTime(TimeOnly.MinValue);
                        cell.Style.DateFormat.Format = "dd/mm/yyyy";
                        break;
                    case DateTime d:
                        cell.Value = d;
                        cell.Style.DateFormat.Format = "dd/mm/yyyy hh:mm";
                        break;
                    case int i: cell.Value = i; break;
                    case decimal m: cell.Value = m; break;
                    default: cell.Value = row[c]!.ToString(); break;
                }
            }
            r++;
        }
        sheet.SheetView.FreezeRows(1);
        sheet.Columns().AdjustToContents(1, Math.Min(r, 200));

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}
