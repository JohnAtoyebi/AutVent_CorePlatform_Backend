using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

public class OrgPerson : BaseEntity
{
    public long BusinessId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public OrgPersonRole Role { get; set; } = OrgPersonRole.Member;
    public OrgRecordStatus Status { get; set; } = OrgRecordStatus.Active;
    public OrgMembershipStatus? MembershipStatus { get; set; }
    public string? Tags { get; set; }
    public string? Notes { get; set; }

    public virtual Business Business { get; set; } = null!;
}
