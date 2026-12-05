using System.Globalization;
using System.Net.Mail;
using AutVent.CorePlatform.Domain.Enums;
using ClosedXML.Excel;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>
/// The spreadsheet template for adding many people at once, and the reader for filled-in
/// copies. Columns are matched by their header, so people can reorder or drop optional ones.
/// Both .xlsx and .csv are read.
/// </summary>
public static class OrgPeopleImport
{
    public const int MaxRows = 1000;

    private static readonly (string Header, string Example, double Width)[] Columns =
    [
        ("Full name", "Jane Doe", 26),
        ("Title", "Programme Coordinator", 24),
        ("Email", "jane@example.com", 28),
        ("Phone", "08012345678", 16),
        ("Occupation", "Teacher", 18),
        ("Address", "12 Allen Avenue, Ikeja, Lagos", 34),
        ("Date of birth", "1990-05-14", 15),
        ("Notes", "Joined at the March outreach", 32),
    ];

    /// <summary>One row read from the file: the person to add, or why the row can't be used.</summary>
    public sealed record ParsedRow(int RowNumber, ImportedPerson? Person, string? Error);

    public sealed record ImportedPerson(
        string FullName,
        string? Title,
        string? Email,
        string? Phone,
        string? Occupation,
        string? Address,
        DateTime? DateOfBirth,
        string? Notes);

    public static MemoryStream GenerateTemplate(OrgPersonRole role)
    {
        using var workbook = new XLWorkbook();
        var plural = role switch
        {
            OrgPersonRole.Beneficiary => "Beneficiaries",
            OrgPersonRole.Staff => "Staff",
            _ => $"{role}s"
        };
        var sheet = workbook.Worksheets.Add(plural);

        for (var i = 0; i < Columns.Length; i++)
        {
            sheet.Cell(1, i + 1).Value = Columns[i].Header;
            sheet.Cell(2, i + 1).Value = Columns[i].Example;
            sheet.Column(i + 1).Width = Columns[i].Width;
        }
        // Phone and date as text, so Excel keeps the leading 0 and the date as typed.
        sheet.Column(4).Style.NumberFormat.Format = "@";
        sheet.Column(7).Style.NumberFormat.Format = "@";

        var header = sheet.Range(1, 1, 1, Columns.Length);
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#0B1B3F");
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Font.Bold = true;
        var example = sheet.Range(2, 1, 2, Columns.Length);
        example.Style.Font.Italic = true;
        example.Style.Font.FontColor = XLColor.Gray;
        sheet.SheetView.FreezeRows(1);

        var help = workbook.Worksheets.Add("How to fill this in");
        string[] lines =
        [
            $"Add one person per row on the {plural} sheet, starting on row 2.",
            "Replace or delete the grey example row before you upload.",
            "Only Full name is required. Leave any other column empty if you don't have it.",
            "Email: people with an email get a welcome email, if your welcome emails are on.",
            "Phone: Nigerian numbers like 08012345678 or +2348012345678.",
            "Date of birth: YYYY-MM-DD, e.g. 1990-05-14 (14/05/1990 also works).",
            "Rows whose email is already on your list are skipped, so uploading the same file twice is safe.",
            $"Up to {MaxRows:N0} people per file. Keep the header row as it is.",
        ];
        help.Cell(1, 1).Value = "How to fill this in";
        help.Cell(1, 1).Style.Font.Bold = true;
        for (var i = 0; i < lines.Length; i++) help.Cell(i + 3, 1).Value = $"{i + 1}. {lines[i]}";
        help.Column(1).Width = 100;

        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    /// <summary>Reads the rows, or returns a message when the file itself can't be used.</summary>
    public static (List<ParsedRow> Rows, string? Error) Read(Stream stream, string fileName)
    {
        List<string[]> table;
        try
        {
            table = Path.GetExtension(fileName).ToLowerInvariant() switch
            {
                ".xlsx" => ReadXlsx(stream),
                ".csv" => ReadCsv(stream),
                _ => throw new FormatException("Upload the .xlsx template, or a .csv file.")
            };
        }
        catch (FormatException ex)
        {
            return ([], ex.Message);
        }
        catch (Exception)
        {
            return ([], "We couldn't read that file. Save it again as .xlsx or .csv and try once more.");
        }

        if (table.Count == 0) return ([], "The file is empty.");

        var headers = table[0].Select(Normalize).ToList();
        int Col(params string[] names) => headers.FindIndex(h => names.Contains(h));
        var name = Col("fullname", "name");
        if (name < 0) return ([], "Add a \"Full name\" column. Download the template to see the layout.");
        var title = Col("title", "position", "titleorposition");
        var email = Col("email", "emailaddress");
        var phone = Col("phone", "phonenumber", "mobile");
        var occupation = Col("occupation", "job");
        var address = Col("address", "homeaddress");
        var dob = Col("dateofbirth", "dob", "birthday");
        var notes = Col("notes", "note");

        var rows = new List<ParsedRow>();
        for (var i = 1; i < table.Count; i++)
        {
            var cells = table[i];
            string? Cell(int index) =>
                index >= 0 && index < cells.Length && !string.IsNullOrWhiteSpace(cells[index]) ? cells[index].Trim() : null;

            if (cells.All(string.IsNullOrWhiteSpace)) continue;
            var rowNumber = i + 1;
            if (rows.Count >= MaxRows)
            {
                return ([], $"That's more than {MaxRows:N0} people. Split the file and upload each part.");
            }

            var fullName = Cell(name);
            // The template's grey example row, left in by mistake.
            if (fullName == Columns[0].Example && string.Equals(Cell(email), Columns[2].Example, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (fullName is null)
            {
                rows.Add(new ParsedRow(rowNumber, null, "Full name is missing."));
                continue;
            }

            var emailValue = Cell(email);
            if (emailValue is not null && !IsEmail(emailValue))
            {
                rows.Add(new ParsedRow(rowNumber, null, $"\"{emailValue}\" isn't a valid email."));
                continue;
            }

            DateTime? birthday = null;
            var dobValue = Cell(dob);
            if (dobValue is not null)
            {
                birthday = ParseDate(dobValue);
                if (birthday is null)
                {
                    rows.Add(new ParsedRow(rowNumber, null, $"Date of birth \"{dobValue}\" should look like 1990-05-14."));
                    continue;
                }
            }

            rows.Add(new ParsedRow(rowNumber, new ImportedPerson(
                Truncate(fullName, 200)!,
                Truncate(Cell(title), 100),
                emailValue?.ToLowerInvariant(),
                NormalizePhone(Cell(phone)),
                Truncate(Cell(occupation), 150),
                Truncate(Cell(address), 500),
                birthday,
                Truncate(Cell(notes), 2000)), null));
        }

        return (rows, null);
    }

    private static List<string[]> ReadXlsx(Stream stream)
    {
        using var workbook = new XLWorkbook(stream);
        // The data sheet is the first one; the help sheet comes after it.
        var sheet = workbook.Worksheets.First();
        var used = sheet.RangeUsed();
        if (used is null) return [];

        var lastColumn = used.LastColumn().ColumnNumber();
        var table = new List<string[]>();
        foreach (var row in sheet.Rows(1, used.LastRow().RowNumber()))
        {
            var cells = new string[lastColumn];
            for (var c = 1; c <= lastColumn; c++)
            {
                var cell = row.Cell(c);
                cells[c - 1] = cell.DataType == XLDataType.DateTime
                    ? cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : cell.GetFormattedString();
            }
            table.Add(cells);
        }
        return table;
    }

    private static List<string[]> ReadCsv(Stream stream)
    {
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        var table = new List<string[]>();
        var row = new List<string>();
        var field = new System.Text.StringBuilder();
        var quoted = false;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else field.Append(ch);
                continue;
            }
            switch (ch)
            {
                case '"': quoted = true; break;
                case ',': row.Add(field.ToString()); field.Clear(); break;
                case '\r': break;
                case '\n':
                    row.Add(field.ToString()); field.Clear();
                    table.Add([.. row]); row.Clear();
                    break;
                default: field.Append(ch); break;
            }
        }
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            table.Add([.. row]);
        }
        return table;
    }

    private static string Normalize(string header) =>
        new string(header.Where(char.IsLetter).ToArray()).ToLowerInvariant();

    private static bool IsEmail(string value)
    {
        if (value.Length > 200) return false;
        try
        {
            return new MailAddress(value).Address == value;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static readonly string[] DateFormats =
        ["yyyy-MM-dd", "d/M/yyyy", "dd/MM/yyyy", "d-M-yyyy", "dd-MM-yyyy", "d MMM yyyy", "d MMMM yyyy", "yyyy/MM/dd"];

    private static DateTime? ParseDate(string value)
    {
        DateTime date;
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial))
        {
            // A real date in a text-formatted cell comes through as Excel's day number.
            if (serial < 1 || serial > 2958465) return null;
            date = DateTime.FromOADate(serial);
        }
        else if (!DateTime.TryParseExact(value, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            return null;
        }
        if (date > DateTime.UtcNow || date.Year < 1900) return null;
        return DateTime.SpecifyKind(date.Date, DateTimeKind.Utc);
    }

    /// <summary>Nigerian numbers to +234…; Excel often drops the leading 0. Anything else is kept as typed.</summary>
    private static string? NormalizePhone(string? value)
    {
        if (value is null) return null;
        var digits = new string(value.Where(char.IsDigit).ToArray());
        if (digits.Length == 11 && digits.StartsWith('0')) return $"+234{digits[1..]}";
        if (digits.Length == 10 && "789".Contains(digits[0])) return $"+234{digits}";
        if (digits.Length == 13 && digits.StartsWith("234")) return $"+{digits}";
        return Truncate(value, 40);
    }

    private static string? Truncate(string? value, int max) =>
        value is null ? null : value.Length <= max ? value : value[..max];
}
