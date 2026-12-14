using System.Text.Json;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Infrastructure.Email;

/// <summary>
/// Holds an automatic email instead of sending it while an admin has paused its job (or everything).
/// Uses its own database scope, so it never saves a caller's unsaved changes by accident.
/// </summary>
public interface IEmailJobGate
{
    /// <summary>True when the email was held and must not be sent.</summary>
    Task<bool> HoldIfPausedAsync(EmailMessage message, CancellationToken cancellationToken = default);
}

public sealed class EmailJobGate(IServiceScopeFactory scopeFactory, ILogger<EmailJobGate> logger) : IEmailJobGate
{
    public async Task<bool> HoldIfPausedAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        if (message.SkipPauseCheck) return false;
        var job = EmailJobs.ForKind(message.Kind);
        if (job is null) return false;

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CorePlatformDbContext>();
        var paused = await db.EmailJobPauses
            .AnyAsync(p => !p.IsDeleted && (p.JobKey == job.Key || p.JobKey == EmailJobs.All), cancellationToken);
        if (!paused) return false;

        var now = DateTime.UtcNow;
        db.HeldEmails.Add(new HeldEmail
        {
            JobKey = job.Key,
            Kind = message.Kind!,
            ToEmail = Trim(message.To, 256),
            Subject = Trim(message.Subject, 300),
            TemplateAlias = message.TemplateAlias,
            VariablesJson = message.TemplateVariables is null ? null : JsonSerializer.Serialize(message.TemplateVariables),
            FromName = message.FromName,
            ReplyTo = message.ReplyTo,
            BusinessId = message.BusinessId,
            HeldAtUtc = now,
            Status = HeldEmailStatus.Held,
            IsActive = true,
            CreatedBy = "system",
            DateCreated = now
        });
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Held {Kind} email to {To}: the {Job} job is paused.", message.Kind, message.To, job.Key);
        return true;
    }

    private static string Trim(string value, int max) => value.Length <= max ? value : value[..max];
}
