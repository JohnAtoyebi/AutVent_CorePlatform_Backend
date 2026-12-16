using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.Extensions.Options;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace AutVent.CorePlatform.Api.Infrastructure.Email;

/// <summary>What happened to one send, for the delivery log.</summary>
public sealed record EmailSendOutcome(
    EmailDeliveryStatus Status,
    string? Error = null,
    string? ProviderMessageId = null,
    string? DeliveredTo = null,
    Exception? Exception = null);

public sealed class ResendEmailProvider(
    IOptions<EmailOptions> options,
    IHttpClientFactory httpClientFactory,
    EmailPreviewRenderer renderer,
    ILogger<ResendEmailProvider> logger) : IEmailProvider
{
    /// <summary>Resend refuses the whole email when one template variable is longer than this.</summary>
    internal const int MaxVariableLength = 2000;

    private readonly EmailOptions _options = options.Value;

    /// <summary>Display names can't carry characters that break the "Name &lt;address&gt;" header.</summary>
    private static string SafeDisplayName(string name) =>
        new string(name.Where(c => c != '<' && c != '>' && c != '"' && !char.IsControl(c)).ToArray()).Trim();

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var outcome = await DeliverAsync(message, cancellationToken);
        ThrowIfRequired(outcome, _options);
    }

    /// <summary>With FailOnError on, anything but a send throws, as it always has.</summary>
    public static void ThrowIfRequired(EmailSendOutcome outcome, EmailOptions options)
    {
        if (outcome.Status == EmailDeliveryStatus.Sent || !options.FailOnError) return;
        if (outcome.Exception is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(outcome.Exception).Throw();
        }
        throw new InvalidOperationException(outcome.Error ?? "Email was not sent.");
    }

    /// <summary>Sends one email and says what happened. Never throws.</summary>
    public async Task<EmailSendOutcome> DeliverAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        try
        {
            var resend = _options.Resend;

            if (string.IsNullOrWhiteSpace(resend.ApiKey))
            {
                var missingKey = $"Resend API key is not configured. Email to {message.To} was not sent.";
                logger.LogWarning(missingKey);
                return new EmailSendOutcome(EmailDeliveryStatus.Skipped, "Resend API key is not configured.");
            }

            if (string.IsNullOrWhiteSpace(message.TemplateAlias))
            {
                var missingTemplate = $"No template alias provided. Email to {message.To} was not sent.";
                logger.LogWarning(missingTemplate);
                return new EmailSendOutcome(EmailDeliveryStatus.Skipped, "No email template is configured for this email.");
            }

            var client = httpClientFactory.CreateClient(nameof(ResendEmailProvider));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", resend.ApiKey);

            var attachments = message.Attachments?.Select(a => new
            {
                filename = a.Filename,
                content = a.Content,
                content_type = a.ContentType
            }).ToList();

            var redirect = string.IsNullOrWhiteSpace(_options.RedirectAllTo) ? null : _options.RedirectAllTo.Trim();

            // Too long for a template variable (e.g. a long Edu broadcast): fill in the template here and send the finished page.
            string? html = null;
            var variables = message.TemplateVariables ?? [];
            if (variables.Values.Any(v => v is string { Length: > MaxVariableLength } or JsonElement { ValueKind: JsonValueKind.String } && v.ToString()!.Length > MaxVariableLength))
            {
                html = await renderer.RenderAsync(message.TemplateAlias, EmailPreviewRenderer.Values(variables), cancellationToken);
                if (html is null)
                {
                    logger.LogError("Email to {To} is too long for template '{Template}', and the template couldn't be loaded to send it whole.", message.To, message.TemplateAlias);
                    return new EmailSendOutcome(EmailDeliveryStatus.Failed, "The email is too long for its template, and the template couldn't be loaded to send it whole.", DeliveredTo: redirect);
                }
            }

            var payload = new
            {
                from = $"{SafeDisplayName(message.FromName ?? _options.FromName)} <{_options.FromAddress}>",
                reply_to = string.IsNullOrWhiteSpace(message.ReplyTo) ? null : new[] { message.ReplyTo },
                to = new[] { redirect ?? message.To },
                // Overrides the template's saved subject so the per-email copy in EmailTemplates wins.
                subject = string.IsNullOrWhiteSpace(message.Subject) ? null : message.Subject,
                html,
                template = html is not null ? null : new
                {
                    id = message.TemplateAlias,
                    variables
                },
                attachments = attachments
            };

            var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
            {
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            });

            var content = new StringContent(json, Encoding.UTF8, "application/json");
            var httpResponse = await client.PostAsync($"{resend.BaseUrl}/emails", content, cancellationToken);
            var responseBody = await httpResponse.Content.ReadAsStringAsync(cancellationToken);

            if (!httpResponse.IsSuccessStatusCode)
            {
                logger.LogError(
                    "Resend returned {StatusCode} for email to {To}. Response: {Body}",
                    (int)httpResponse.StatusCode, message.To, responseBody);

                return new EmailSendOutcome(
                    EmailDeliveryStatus.Failed,
                    $"Failed to send email to {message.To}. Provider returned {(int)httpResponse.StatusCode}: {ProviderError(responseBody)}",
                    DeliveredTo: redirect);
            }

            logger.LogInformation("Email sent successfully to {To} using template '{Template}'.", message.To, message.TemplateAlias);
            return new EmailSendOutcome(EmailDeliveryStatus.Sent, ProviderMessageId: ProviderId(responseBody), DeliveredTo: redirect);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error sending email to {To}.", message.To);
            return new EmailSendOutcome(EmailDeliveryStatus.Failed, ex.Message, Exception: ex);
        }
    }

    private static string? ProviderId(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("id", out var id) ? id.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Resend's own message, e.g. "The gmail.con domain is not verified".</summary>
    private static string ProviderError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var message) && message.GetString() is { Length: > 0 } text)
            {
                return text;
            }
        }
        catch (JsonException)
        {
        }
        return body.Length > 300 ? body[..300] : body;
    }
}
