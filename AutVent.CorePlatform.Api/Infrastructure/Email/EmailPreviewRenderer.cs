using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using AutVent.CorePlatform.Api.Common.Email;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Infrastructure.Email;

/// <summary>
/// Shows an email as the recipient would see it: fetches its Resend template's HTML (kept for 10 minutes)
/// and fills in the variables the same way Resend does. Values are already encoded by the code that built them.
/// </summary>
public sealed partial class EmailPreviewRenderer(
    IHttpClientFactory httpClientFactory,
    IOptions<EmailOptions> options,
    IMemoryCache cache,
    ILogger<EmailPreviewRenderer> logger)
{
    public async Task<string?> RenderAsync(string? templateAlias, IReadOnlyDictionary<string, string> variables, CancellationToken cancellationToken)
    {
        var html = await TemplateHtmlAsync(templateAlias, cancellationToken);
        if (html is null) return null;
        return Placeholder().Replace(html, m =>
        {
            var name = m.Groups["triple"].Success ? m.Groups["triple"].Value : m.Groups["double"].Value;
            return variables.TryGetValue(name, out var value) ? value : string.Empty;
        });
    }

    /// <summary>Template variables as text, from a message or from a held email's JSON.</summary>
    public static Dictionary<string, string> Values(IDictionary<string, object>? variables) =>
        variables?.ToDictionary(x => x.Key, x => x.Value switch
        {
            null => string.Empty,
            JsonElement { ValueKind: JsonValueKind.String } e => e.GetString() ?? string.Empty,
            JsonElement e => e.ToString(),
            var v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty
        }) ?? [];

    public static Dictionary<string, string> Values(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? []
            : Values(JsonSerializer.Deserialize<Dictionary<string, object>>(json));

    private async Task<string?> TemplateHtmlAsync(string? alias, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(alias)) return null;
        var resend = options.Value.Resend;
        if (string.IsNullOrWhiteSpace(resend.ApiKey)) return null;

        return await cache.GetOrCreateAsync($"email-template-html:{alias}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            try
            {
                var client = httpClientFactory.CreateClient(nameof(EmailPreviewRenderer));
                using var request = new HttpRequestMessage(HttpMethod.Get, $"{resend.BaseUrl}/templates/{Uri.EscapeDataString(alias)}");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", resend.ApiKey);
                using var response = await client.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    logger.LogWarning("Couldn't load email template {Alias} for a preview: {Status}.", alias, (int)response.StatusCode);
                    entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);
                    return null;
                }
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                return doc.RootElement.TryGetProperty("html", out var html) ? html.GetString() : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                logger.LogWarning(ex, "Couldn't load email template {Alias} for a preview.", alias);
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);
                return null;
            }
        });
    }

    [GeneratedRegex(@"\{\{\{\s*(?<triple>[A-Za-z0-9_]+)\s*\}\}\}|\{\{\s*(?<double>[A-Za-z0-9_]+)\s*\}\}")]
    private static partial Regex Placeholder();
}
