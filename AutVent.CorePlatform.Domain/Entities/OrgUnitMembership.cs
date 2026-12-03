namespace AutVent.CorePlatform.Domain.Entities;

public class OrgUnitMembership : BaseEntity
{
    public long BusinessId { get; set; }
    public long UnitId { get; set; }
    public long PersonId { get; set; }
    public string? RoleLabel { get; set; }
    public string? Notes { get; set; }

    public virtual Business Business { get; set; } = null!;
    public virtual OrgUnit Unit { get; set; } = null!;
    public virtual OrgPerson Person { get; set; } = null!;
}
