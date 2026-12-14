namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>
/// An automatic email job an admin has paused, e.g. "dues-reminder", or "all" for every job.
/// While a row exists, that job's emails are held (see HeldEmail) instead of sent. Resuming deletes the row.
/// </summary>
public class EmailJobPause : BaseEntity
{
    public string JobKey { get; set; } = string.Empty;

    /// <summary>Why it was paused, for the other admins.</summary>
    public string? Reason { get; set; }

    /// <summary>The admin user who paused it.</summary>
    public long PausedByUserId { get; set; }

    public DateTime PausedAtUtc { get; set; }
}
