using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>
/// An automatic email that was due to go out while its job was paused. Kept whole, so an admin can read
/// it and then send it (release) or drop it (discard). Only automatic emails are ever held: never sign-in
/// codes, resets or invites, so the variables don't carry secrets.
/// </summary>
public class HeldEmail : BaseEntity
{
    public string JobKey { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string ToEmail { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string? TemplateAlias { get; set; }

    /// <summary>The template variables, as JSON.</summary>
    public string? VariablesJson { get; set; }

    public string? FromName { get; set; }
    public string? ReplyTo { get; set; }
    public long? BusinessId { get; set; }

    public DateTime HeldAtUtc { get; set; }
    public HeldEmailStatus Status { get; set; }

    /// <summary>The admin who released or discarded it, and when.</summary>
    public long? DecidedByUserId { get; set; }
    public DateTime? DecidedAtUtc { get; set; }
}
