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
    public virtual ICollection<StaffStoreAccess> StoreAccess { get; set; } = new List<StaffStoreAccess>();
    public virtual ICollection<StaffInvite> Invites { get; set; } = new List<StaffInvite>();
}
