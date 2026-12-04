using System.Text.Json;

namespace AutVent.CorePlatform.Api.Common;

internal static class BusinessModulesJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string[]? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<string[]>(json, Options);
        }
        catch
        {
            return null;
        }
    }

    public static string Serialize(IEnumerable<string> modules) =>
        JsonSerializer.Serialize(
            modules
                .Select(m => m.Trim())
                .Where(m => m.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            Options);
}
