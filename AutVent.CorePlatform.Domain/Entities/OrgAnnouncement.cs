using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

public class OrgAnnouncement : BaseEntity
{
    public long BusinessId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public DateTime PublishedAtUtc { get; set; }

    /// <summary>When set, the announcement is emailed to members at this time. Cleared once sent.</summary>
    public DateTime? EmailAtUtc { get; set; }
    public OrgAnnouncementStatus Status { get; set; } = OrgAnnouncementStatus.Published;
    public OrgAnnouncementCategory Category { get; set; } = OrgAnnouncementCategory.General;

    /// <summary>Email only the people in this unit (e.g. one programme). Null = everyone.</summary>
    public long? RecipientUnitId { get; set; }

    /// <summary>Comma-separated person ids to email instead of everyone. Wins over RecipientUnitId.</summary>
    public string? RecipientPersonIds { get; set; }

    public virtual Business Business { get; set; } = null!;
}
