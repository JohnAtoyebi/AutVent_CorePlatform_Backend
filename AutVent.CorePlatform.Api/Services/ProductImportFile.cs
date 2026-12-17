using System.Text;
using ClosedXML.Excel;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>One product row as typed. The row number is the one the person sees in their spreadsheet.</summary>
public sealed record ProductImportRow(int RowNumber, string Name, string Price, string Quantity);

/// <summary>Reads the product import file (name, price, quantity under a header row) from Excel or CSV.</summary>
public static class ProductImportFile
{
    private static readonly string[] Extensions = [".xlsx", ".csv", ".txt"];

    public static bool Supports(string? extension) =>
        Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<ProductImportRow> Read(Stream stream, string extension)
    {
        var rows = string.Equals(extension, ".xlsx", StringComparison.OrdinalIgnoreCase) ? ReadExcel(stream) : ReadCsv(stream);
        return rows
            // Blank rows are gaps, not the end of the list.
            .Where(r => r.Name.Length + r.Price.Length + r.Quantity.Length > 0)
            // Templates downloaded before instructions had their own sheet.
            .TakeWhile(r => !(r.Name.Equals("Instructions:", StringComparison.OrdinalIgnoreCase) && r.Price.Length == 0))
            .Where(r => r is not { Name: "Example Product", Price: "99.99", Quantity: "100" })
            .ToList();
    }

    private static List<ProductImportRow> ReadExcel(Stream stream)
    {
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheets.First();
        var last = sheet.LastRowUsed()?.RowNumber() ?? 1;
        var rows = new List<ProductImportRow>();
        for (var number = 2; number <= last; number++)
        {
            rows.Add(new ProductImportRow(number, Cell(number, 1), Cell(number, 2), Cell(number, 3)));
        }
        return rows;

        string Cell(int row, int column) => sheet.Cell(row, column).GetString().Trim();
    }

    private static List<ProductImportRow> ReadCsv(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var text = reader.ReadToEnd();
        // An Excel workbook or other binary file renamed to .csv.
        if (text.Contains('\0')) throw new InvalidDataException("Not a text file.");

        var firstLine = text.Split('\n', 2)[0];
        var separator = firstLine.Contains('\t') ? '\t' : firstLine.Contains(';') && !firstLine.Contains(',') ? ';' : ',';

        return Parse(text, separator)
            .Select((cells, index) => new ProductImportRow(index + 1, At(cells, 0), At(cells, 1), At(cells, 2)))
            .Skip(1)
            .ToList();

        static string At(List<string> cells, int index) => index < cells.Count ? cells[index].Trim() : string.Empty;
    }

    /// <summary>Standard CSV: quoted cells may hold separators, line breaks and doubled quotes.</summary>
    private static List<List<string>> Parse(string text, char separator)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"') quoted = true;
            else if (c == separator) EndCell();
            else if (c == '\n') EndRow();
            else if (c != '\r') cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) EndRow();
        return rows;

        void EndCell()
        {
            row.Add(cell.ToString());
            cell.Clear();
        }

        void EndRow()
        {
            EndCell();
            rows.Add(row);
            row = [];
        }
    }
}
