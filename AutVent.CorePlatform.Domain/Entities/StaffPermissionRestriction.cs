namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>
/// Takes one permission away from one staff member, whatever their role allows. Lets an owner
/// limit a single person without changing the role everyone else on it shares.
/// </summary>
public class StaffPermissionRestriction : BaseEntity
{
    public long StaffId { get; set; }
    public virtual Staff Staff { get; set; } = null!;
    public long PermissionId { get; set; }
    public virtual Permission Permission { get; set; } = null!;
}
