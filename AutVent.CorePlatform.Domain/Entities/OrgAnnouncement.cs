using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

public class OrgAnnouncement : BaseEntity
{
    public long BusinessId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public DateTime PublishedAtUtc { get; set; }
    public OrgAnnouncementStatus Status { get; set; } = OrgAnnouncementStatus.Published;

    public virtual Business Business { get; set; } = null!;
}
