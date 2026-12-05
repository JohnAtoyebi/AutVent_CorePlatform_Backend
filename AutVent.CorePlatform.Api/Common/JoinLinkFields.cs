using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AutVent.CorePlatform.Api.Common;

/// <summary>An extra question the owner adds to a join link, on top of name, email and phone.</summary>
public sealed class JoinLinkField
{
    /// <summary>Stable id for the answer. Generated from the label when left empty.</summary>
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;

    /// <summary>text, paragraph, number, date, choice or yesno.</summary>
    public string Type { get; set; } = JoinLinkFields.Text;
    public bool Required { get; set; }

    /// <summary>The choices for a "choice" question.</summary>
    public List<string>? Options { get; set; }
}

/// <summary>What one joiner answered, kept with the label so it still reads if the question changes later.</summary>
public sealed class JoinLinkAnswer
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

internal static class JoinLinkFields
{
    public const string Text = "text";
    public const string Paragraph = "paragraph";
    public const string Number = "number";
    public const string Date = "date";
    public const string Choice = "choice";
    public const string YesNo = "yesno";

    public const int MaxFields = 20;
    public const int MaxOptions = 30;
    private const int MaxLabel = 100;
    private const int MaxOption = 100;
    private const int MaxText = 300;
    private const int MaxParagraph = 2000;

    private static readonly HashSet<string> Types = [Text, Paragraph, Number, Date, Choice, YesNo];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static List<JoinLinkField> ReadFields(string? json) => Read<JoinLinkField>(json);
    public static List<JoinLinkAnswer> ReadAnswers(string? json) => Read<JoinLinkAnswer>(json);

    public static string? Write<T>(IReadOnlyCollection<T> items) =>
        items.Count == 0 ? null : JsonSerializer.Serialize(items, Json);

    private static List<T> Read<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<T>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Cleans the owner's questions. Returns an error message when one can't be used.</summary>
    public static (List<JoinLinkField> Fields, string? Error) Normalize(IEnumerable<JoinLinkField>? input)
    {
        var fields = new List<JoinLinkField>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in input ?? [])
        {
            var label = (raw.Label ?? string.Empty).Trim();
            if (label.Length == 0) return ([], "Every question needs a label.");
            if (label.Length > MaxLabel) return ([], $"Keep each question under {MaxLabel} characters.");

            var type = (raw.Type ?? string.Empty).Trim().ToLowerInvariant();
            if (!Types.Contains(type)) return ([], $"\"{label}\" has a question type we don't know.");

            List<string>? options = null;
            if (type == Choice)
            {
                options = (raw.Options ?? [])
                    .Select(o => (o ?? string.Empty).Trim())
                    .Where(o => o.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (options.Count < 2) return ([], $"Give \"{label}\" at least two choices.");
                if (options.Count > MaxOptions) return ([], $"\"{label}\" can have up to {MaxOptions} choices.");
                if (options.Any(o => o.Length > MaxOption)) return ([], $"Keep each choice under {MaxOption} characters.");
            }

            var key = Slug(string.IsNullOrWhiteSpace(raw.Key) ? label : raw.Key);
            if (key.Length == 0) key = "q";
            var unique = key;
            for (var n = 2; !keys.Add(unique); n++) unique = $"{key}-{n}";

            fields.Add(new JoinLinkField { Key = unique, Label = label, Type = type, Required = raw.Required, Options = options });
        }

        if (fields.Count > MaxFields) return ([], $"A link can ask up to {MaxFields} extra questions.");
        return (fields, null);
    }

    /// <summary>Checks a joiner's answers against the link's questions.</summary>
    public static (List<JoinLinkAnswer> Answers, string? Field, string? Error) Validate(
        IReadOnlyCollection<JoinLinkField> fields, IDictionary<string, string?>? input)
    {
        var answers = new List<JoinLinkAnswer>();
        foreach (var field in fields)
        {
            string? raw = null;
            input?.TryGetValue(field.Key, out raw);
            var value = (raw ?? string.Empty).Trim();

            if (value.Length == 0)
            {
                if (field.Required) return ([], field.Key, $"Please answer \"{field.Label}\".");
                continue;
            }

            switch (field.Type)
            {
                case Text when value.Length > MaxText:
                case Paragraph when value.Length > MaxParagraph:
                    return ([], field.Key, $"Your answer to \"{field.Label}\" is too long.");
                case Number:
                    if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
                        return ([], field.Key, $"\"{field.Label}\" needs a number.");
                    value = number.ToString(CultureInfo.InvariantCulture);
                    break;
                case Date:
                    if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                        return ([], field.Key, $"\"{field.Label}\" needs a date.");
                    value = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    break;
                case Choice:
                    var match = field.Options?.FirstOrDefault(o => string.Equals(o, value, StringComparison.OrdinalIgnoreCase));
                    if (match is null) return ([], field.Key, $"Pick one of the choices for \"{field.Label}\".");
                    value = match;
                    break;
                case YesNo:
                    if (value.Equals("yes", StringComparison.OrdinalIgnoreCase)) value = "Yes";
                    else if (value.Equals("no", StringComparison.OrdinalIgnoreCase)) value = "No";
                    else return ([], field.Key, $"Answer \"{field.Label}\" with yes or no.");
                    break;
            }

            answers.Add(new JoinLinkAnswer { Key = field.Key, Label = field.Label, Value = value });
        }

        return (answers, null, null);
    }

    /// <summary>"Label: value" lines for the person's notes, cut to fit what's left of the limit.</summary>
    public static string AsNotes(IEnumerable<JoinLinkAnswer> answers, int maxLength)
    {
        var text = string.Join("\n", answers.Select(a => $"{a.Label}: {a.Value}"));
        if (maxLength <= 0) return string.Empty;
        return text.Length <= maxLength ? text : text[..Math.Max(0, maxLength - 1)] + "…";
    }

    private static string Slug(string value)
    {
        var sb = new StringBuilder();
        foreach (var c in value.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c)) sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
            if (sb.Length >= 40) break;
        }
        return sb.ToString().Trim('-');
    }
}
