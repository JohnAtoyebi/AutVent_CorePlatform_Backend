namespace AutVent.CorePlatform.Api.Common;

/// <summary>Where AutVent Edu lives on the web.</summary>
internal static class EduLinks
{
    /// <summary>The value a request's <c>App</c> carries when the person is using AutVent Edu.</summary>
    public const string App = "edu";

    public static bool IsEdu(string? app) => string.Equals(app?.Trim(), App, StringComparison.OrdinalIgnoreCase);

    /// <summary>Edu:BaseUrl when set, otherwise /edu on the main website. No trailing slash.</summary>
    public static string Base(IConfiguration configuration, string? frontendBaseUrl)
    {
        var edu = configuration["Edu:BaseUrl"];
        if (!string.IsNullOrWhiteSpace(edu)) return edu.TrimEnd('/');
        return (string.IsNullOrWhiteSpace(frontendBaseUrl) ? "http://localhost:3000" : frontendBaseUrl.TrimEnd('/')) + "/edu";
    }
}
