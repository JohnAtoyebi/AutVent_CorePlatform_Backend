using AutVent.CorePlatform.Api.Common.Email;
using Microsoft.Extensions.Options;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace AutVent.CorePlatform.Api.Infrastructure.Email;

public sealed class ResendEmailProvider(
    IOptions<EmailOptions> options,
    IHttpClientFactory httpClientFactory,
    ILogger<ResendEmailProvider> logger) : IEmailProvider
{
    private readonly EmailOptions _options = options.Value;

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        try
        {
            var resend = _options.Resend;

            if (string.IsNullOrWhiteSpace(resend.ApiKey))
            {
                var missingKey = $"Resend API key is not configured. Email to {message.To} was not sent.";
                logger.LogWarning(missingKey);
                if (_options.FailOnError)
                {
                    throw new InvalidOperationException(missingKey);
                }
                return;
            }

            if (string.IsNullOrWhiteSpace(message.TemplateAlias))
            {
                var missingTemplate = $"No template alias provided. Email to {message.To} was not sent.";
                logger.LogWarning(missingTemplate);
                if (_options.FailOnError)
                {
                    throw new InvalidOperationException(missingTemplate);
                }
                return;
            }

            var client = httpClientFactory.CreateClient(nameof(ResendEmailProvider));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", resend.ApiKey);

            var attachments = message.Attachments?.Select(a => new
            {
                filename = a.Filename,
                content = a.Content,
                content_type = a.ContentType
            }).ToList();

            var payload = new
            {
                from = $"{_options.FromName} <{_options.FromAddress}>",
                to = new[] { message.To },
                // Overrides the template's saved subject so the per-email copy in EmailTemplates wins.
                subject = string.IsNullOrWhiteSpace(message.Subject) ? null : message.Subject,
                template = new
                {
                    id = message.TemplateAlias,
                    variables = message.TemplateVariables ?? new Dictionary<string, object>()
                },
                attachments = attachments
            };

            var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
            {
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            });

            var content = new StringContent(json, Encoding.UTF8, "application/json");
            var httpResponse = await client.PostAsync($"{resend.BaseUrl}/emails", content, cancellationToken);

            if (!httpResponse.IsSuccessStatusCode)
            {
                var responseBody = await httpResponse.Content.ReadAsStringAsync(cancellationToken);
                logger.LogError(
                    "Resend returned {StatusCode} for email to {To}. Response: {Body}",
                    (int)httpResponse.StatusCode, message.To, responseBody);

                if (_options.FailOnError)
                {
                    throw new InvalidOperationException(
                        $"Failed to send email to {message.To}. Provider returned {(int)httpResponse.StatusCode}.");
                }
            }
            else
            {
                logger.LogInformation("Email sent successfully to {To} using template '{Template}'.", message.To, message.TemplateAlias);
            }
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error sending email to {To}.", message.To);
            if (_options.FailOnError)
            {
                throw;
            }
        }
    }
}
