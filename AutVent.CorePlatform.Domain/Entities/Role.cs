namespace AutVent.CorePlatform.Domain.Entities;

public class Role : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsDefault { get; set; }

    /// <summary>
    /// JSON array of module keys people with this role can open (e.g. ["members","events"]).
    /// Null means every module the workspace has on. An empty array means none.
    /// </summary>
    public string? AllowedModulesJson { get; set; }

    /// <summary>
    /// The workspace that owns this role. Null for system roles (Owner and back-office roles),
    /// which no workspace can change.
    /// </summary>
    public long? BusinessId { get; set; }
    public virtual Business? Business { get; set; }
    public virtual ICollection<Staff> StaffMembers { get; set; } = new List<Staff>();
    public virtual ICollection<RolePermission> RolePermissions { get; set; } = new List<RolePermission>();
}
