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
    IEmailDeliveryRecorder recorder,
    IEmailJobGate gate) : IEmailProvider
{
    private readonly EmailOptions _options = options.Value;

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        // An automatic email whose job an admin paused is kept for them to release or discard.
        if (await gate.HoldIfPausedAsync(message, cancellationToken)) return;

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
