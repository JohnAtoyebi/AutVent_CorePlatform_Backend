using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

public class OrgUnit : BaseEntity
{
    public long BusinessId { get; set; }
    public string Name { get; set; } = string.Empty;
    public OrgUnitKind Kind { get; set; } = OrgUnitKind.Department;
    public string? Description { get; set; }
    public OrgRecordStatus Status { get; set; } = OrgRecordStatus.Active;

    /// <summary>Most people the group can hold. Null means no limit.</summary>
    public int? MaxMembers { get; set; }

    /// <summary>Departments: the staff member who leads it (head of department).</summary>
    public long? HeadStaffId { get; set; }
    public virtual Staff? HeadStaff { get; set; }

    public virtual Business Business { get; set; } = null!;
    public virtual ICollection<OrgUnitMembership> Memberships { get; set; } = new List<OrgUnitMembership>();
}
