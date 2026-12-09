using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// Marks an answer the student typed. Spacing, a final full stop and the style of quotes and dashes never count against
/// them; capitals only when the question says so. ae, oe, ue and ss pass for ä, ö, ü and ß, for keyboards without them,
/// but not the other way round: "daß" is wrong for "dass".
/// </summary>
internal static partial class TypedAnswer
{
    public const int MaxLength = 200;
    public const int MaxAccepted = 10;

    public static bool IsRight(string? given, IEnumerable<string> accepted, bool matchCase)
    {
        var typed = Tidy(given, matchCase);
        if (typed.Length == 0) return false;
        foreach (var answer in accepted)
        {
            var right = Tidy(answer, matchCase);
            if (right.Length == 0) continue;
            if (typed == right || typed == WithoutUmlauts(right)) return true;
            if (Number(typed) is { } a && Number(right) is { } b && a == b) return true;
        }
        return false;
    }

    private static string Tidy(string? value, bool matchCase)
    {
        var s = Spaces().Replace((value ?? "").Normalize(NormalizationForm.FormC), " ").Trim();
        s = s.Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"').Replace('„', '"')
             .Replace('–', '-').Replace('—', '-').Replace('−', '-');
        var bare = s.Trim('"', ' ').TrimEnd('.', ',', ';', ':', '!', '?', ' ').Trim('"', ' ');
        // A question can ask for a punctuation mark; then there is nothing to strip.
        if (bare.Length > 0) s = bare;
        return matchCase ? s : s.ToLowerInvariant();
    }

    private static string WithoutUmlauts(string s) => s
        .Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue")
        .Replace("Ä", "Ae").Replace("Ö", "Oe").Replace("Ü", "Ue").Replace("ß", "ss");

    /// <summary>0.5 = .5 = 0.50 and 1,000 = 1000. "3,5" is not a number here, so it never passes for 35.</summary>
    private static decimal? Number(string s)
    {
        if (Thousands().IsMatch(s)) s = s.Replace(",", "");
        return decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^-?\d{1,3}(,\d{3})+(\.\d+)?$")]
    private static partial Regex Thousands();
}
