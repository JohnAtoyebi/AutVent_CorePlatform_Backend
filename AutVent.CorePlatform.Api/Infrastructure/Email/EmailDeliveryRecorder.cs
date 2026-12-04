using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;

namespace AutVent.CorePlatform.Api.Infrastructure.Email;

public interface IEmailDeliveryRecorder
{
    /// <summary>Writes one send to the delivery log. Never throws.</summary>
    Task RecordAsync(EmailMessage message, EmailSendOutcome outcome);
}

/// <summary>
/// Saves in its own scope so it never commits, or is rolled back with, the caller's
/// unsaved changes. A failure here is logged and ignored: losing a log row must not
/// stop an email.
/// </summary>
public sealed class EmailDeliveryRecorder(
    IServiceScopeFactory scopeFactory,
    ILogger<EmailDeliveryRecorder> logger) : IEmailDeliveryRecorder
{
    public async Task RecordAsync(EmailMessage message, EmailSendOutcome outcome)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var now = DateTime.UtcNow;
            await db.CreateAsync(new EmailDelivery
            {
                Kind = Clip(message.Kind ?? "other", 60),
                ToEmail = Clip(message.To.Trim(), 256),
                DeliveredTo = outcome.DeliveredTo is null ? null : Clip(outcome.DeliveredTo, 256),
                Subject = Clip(message.Subject, 300),
                BusinessId = message.BusinessId,
                Status = outcome.Status,
                Error = outcome.Error is null ? null : Clip(outcome.Error, 1000),
                ProviderMessageId = outcome.ProviderMessageId is null ? null : Clip(outcome.ProviderMessageId, 100),
                AttemptedAtUtc = now,
                IsActive = true,
                CreatedBy = "system",
                DateCreated = now
            });
            // Not tied to the request: a cancelled request still gets its row.
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not record the email to {To} in the delivery log.", message.To);
        }
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];
}
