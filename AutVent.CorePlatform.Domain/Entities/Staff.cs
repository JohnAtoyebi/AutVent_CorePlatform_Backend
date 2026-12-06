namespace AutVent.CorePlatform.Domain.Entities;

public class Staff : BaseEntity
{
    public string FullName { get; set; } = string.Empty;
    public string EmailAddress { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public long BusinessId { get; set; }
    public virtual Business Business { get; set; } = null!;
    public long RoleId { get; set; }
    public virtual Role Role { get; set; } = null!;
    public long? UserId { get; set; }
    public virtual User? User { get; set; }
    public bool HasAccessToAllStores { get; set; }
    public string? Notes { get; set; }
    public string InviteStatus { get; set; } = "Pending";

    /// <summary>Their position, e.g. "Finance Manager". Company workspaces show it on People / HR.</summary>
    public string? JobTitle { get; set; }

    /// <summary>The department (an OrgUnit of kind Department) they work in.</summary>
    public long? DepartmentId { get; set; }
    public virtual OrgUnit? Department { get; set; }

    /// <summary>Who they report to: their line manager, another staff member of the same workspace.</summary>
    public long? ManagerId { get; set; }
    public virtual Staff? Manager { get; set; }
    /// <summary>Set by AutVent, not the owner: "ViewOnly" (can look, can't change) or "Blocked" (can't open the workspace). Null when not restricted.</summary>
    public string? RestrictionMode { get; set; }
    /// <summary>Why AutVent restricted this person. They and the owner see it.</summary>
    public string? RestrictionReason { get; set; }
    /// <summary>UTC time the restriction lifts by itself; null means until an admin lifts it.</summary>
    public DateTime? RestrictedUntil { get; set; }
    public virtual ICollection<StaffStoreAccess> StoreAccess { get; set; } = new List<StaffStoreAccess>();
    public virtual ICollection<StaffInvite> Invites { get; set; } = new List<StaffInvite>();
}
