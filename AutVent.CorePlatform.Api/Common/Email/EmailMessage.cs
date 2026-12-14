namespace AutVent.CorePlatform.Api.Common.Email;

public sealed class EmailMessage
{
    public string To { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string? TemplateAlias { get; init; }
    public Dictionary<string, object>? TemplateVariables { get; init; }
    public DateTime? ExpiresAtUtc { get; set; }
    public List<EmailAttachment>? Attachments { get; init; }

    /// <summary>Overrides the sender's display name, e.g. "Grace Church via AutVent".</summary>
    public string? FromName { get; init; }

    /// <summary>Where replies go, e.g. the organization's own email.</summary>
    public string? ReplyTo { get; init; }

    /// <summary>What this email is, for the delivery log, e.g. "staff-invite". Never sent to the provider.</summary>
    public string? Kind { get; init; }

    /// <summary>The workspace it is sent for, when there is one. Never sent to the provider.</summary>
    public long? BusinessId { get; init; }

    /// <summary>
    /// Sends even while its job is paused: set only when an admin releases a held email. Never sent to the provider.
    /// </summary>
    public bool SkipPauseCheck { get; init; }

    /// <summary>Sent instead when this one can't be, e.g. its template isn't published. For emails someone is stuck without, like codes.</summary>
    public EmailMessage? Fallback { get; init; }
}

public sealed class EmailAttachment
{
    public string Filename { get; init; } = string.Empty;
    public string Content { get; init; } = string.Empty; // Base64 encoded content
    public string ContentType { get; init; } = "application/octet-stream";
}
