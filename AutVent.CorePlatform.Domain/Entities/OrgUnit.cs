using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

public class OrgUnit : BaseEntity
{
    public long BusinessId { get; set; }
    public string Name { get; set; } = string.Empty;
    public OrgUnitKind Kind { get; set; } = OrgUnitKind.Department;
    public string? Description { get; set; }
    public OrgRecordStatus Status { get; set; } = OrgRecordStatus.Active;

    public virtual Business Business { get; set; } = null!;
    public virtual ICollection<OrgUnitMembership> Memberships { get; set; } = new List<OrgUnitMembership>();
}
