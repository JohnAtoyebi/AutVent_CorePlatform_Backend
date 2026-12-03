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

    public virtual Business Business { get; set; } = null!;
    public virtual ICollection<OrgAttendance> Attendance { get; set; } = new List<OrgAttendance>();
    public virtual ICollection<OrgEventAssignment> Assignments { get; set; } = new List<OrgEventAssignment>();
}
