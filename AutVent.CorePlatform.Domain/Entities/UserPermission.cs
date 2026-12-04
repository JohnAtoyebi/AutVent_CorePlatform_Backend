namespace AutVent.CorePlatform.Domain.Entities;

public class UserPermission : BaseEntity
{
    public long UserId { get; set; }
    public virtual User User { get; set; } = null!;
    public long PermissionId { get; set; }
    public virtual Permission Permission { get; set; } = null!;
}
