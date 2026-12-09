using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Infrastructure.Email;

/// <summary>
/// The one door every email goes through. It sends with the configured provider and writes
/// the outcome to the delivery log the admin console reads.
/// </summary>
public sealed class EmailProviderFactory(
    IServiceProvider serviceProvider,
    IOptions<EmailOptions> options,
    IEmailDeliveryRecorder recorder) : IEmailProvider
{
    private readonly EmailOptions _options = options.Value;

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var provider = ResolveProvider();
        var outcome = await provider.DeliverAsync(message, cancellationToken);
        await recorder.RecordAsync(message, outcome);
        if (outcome.Status == EmailDeliveryStatus.Failed && message.Fallback is { } fallback)
        {
            outcome = await provider.DeliverAsync(fallback, cancellationToken);
            await recorder.RecordAsync(fallback, outcome);
        }
        ResendEmailProvider.ThrowIfRequired(outcome, _options);
    }

    private ResendEmailProvider ResolveProvider() =>
        _options.Provider?.ToLowerInvariant() switch
        {
            "resend" => serviceProvider.GetRequiredService<ResendEmailProvider>(),
            _ => throw new InvalidOperationException($"Email provider '{_options.Provider}' is not supported.")
        };
}
