using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

public class OrgEvent : BaseEntity
{
    public long BusinessId { get; set; }
    public string Title { get; set; } = string.Empty;
    public OrgEventKind Kind { get; set; } = OrgEventKind.Event;
    public DateTime StartsAtUtc { get; set; }
    public DateTime? EndsAtUtc { get; set; }
    public string? Location { get; set; }
    public OrgEventStatus Status { get; set; } = OrgEventStatus.Scheduled;
    public string? Notes { get; set; }

    /// <summary>Zoom, Google Meet or similar link; the meeting itself runs outside AutVent.</summary>
    public string? MeetingUrl { get; set; }

    /// <summary>Comma-separated OrgPerson ids to email. Empty means everyone in the usual audience.</summary>
    public string? RecipientPersonIds { get; set; }

    /// <summary>Comma-separated Staff ids to email too (company meetings). Staff aren't org people.</summary>
    public string? RecipientStaffIds { get; set; }

    /// <summary>When set (and in the future), the "new event" email waits until then. Cleared once sent.</summary>
    public DateTime? NoticeAtUtc { get; set; }

    public virtual Business Business { get; set; } = null!;
    public virtual ICollection<OrgAttendance> Attendance { get; set; } = new List<OrgAttendance>();
    public virtual ICollection<OrgEventAssignment> Assignments { get; set; } = new List<OrgEventAssignment>();
}
