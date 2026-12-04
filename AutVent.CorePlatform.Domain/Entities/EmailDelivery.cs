using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>
/// Every email the platform tried to send, and what happened. Written by the email provider
/// so nothing is missed; the admin console reads it. No body or template variables are kept:
/// they can hold sign-in codes and reset links.
/// </summary>
public class EmailDelivery : BaseEntity
{
    /// <summary>What it was, e.g. "sign-in-code", "staff-invite", "event-reminder".</summary>
    public string Kind { get; set; } = string.Empty;

    public string ToEmail { get; set; } = string.Empty;

    /// <summary>Where it actually went, when a development redirect was on.</summary>
    public string? DeliveredTo { get; set; }

    public string Subject { get; set; } = string.Empty;

    /// <summary>The workspace it was sent for, when known.</summary>
    public long? BusinessId { get; set; }

    public EmailDeliveryStatus Status { get; set; }

    /// <summary>Why it failed or was skipped.</summary>
    public string? Error { get; set; }

    /// <summary>The provider's id for the email, to look it up in Resend.</summary>
    public string? ProviderMessageId { get; set; }

    public DateTime AttemptedAtUtc { get; set; }
}
