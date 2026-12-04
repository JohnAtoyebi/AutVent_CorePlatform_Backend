namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>
/// One automatic email sent to someone in an organization. Lets scheduled jobs
/// (event reminders, dues reminders, weekly summaries) avoid sending twice.
/// </summary>
public class OrgEmailLog : BaseEntity
{
    public long BusinessId { get; set; }

    /// <summary>What was sent, e.g. "event-reminder", "dues-reminder", "weekly-summary".</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The record it was about (event id, ledger entry id...). 0 when not tied to one.</summary>
    public long EntityId { get; set; }

    /// <summary>Person it went to, when they are an org person.</summary>
    public long? PersonId { get; set; }

    public string ToEmail { get; set; } = string.Empty;

    public DateTime SentAtUtc { get; set; }
}
