using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

public class Business : BaseEntity
{
    public string BusinessName { get; set; } = string.Empty;
    public OrganizationType OrganizationType { get; set; } = OrganizationType.Business;
    public string? LogoUrl { get; set; }
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public string? Website { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Country { get; set; }
    /// <summary>What kind of organization it is, in the owner's words: a church's denomination, an NGO's focus, an association's category.</summary>
    public string? Category { get; set; }
    public long StaffRangeId { get; set; }
    public virtual StaffRange StaffRange { get; set; } = null!;
    public long UserId { get; set; }
    public User User { get; set; } = null!;
    public long BusinessIndustryId { get; set; }
    public virtual BusinessIndustry BusinessIndustry { get; set; } = null!;
    /// <summary>UTC time the business was suspended; null when active.</summary>
    public DateTime? DateSuspended { get; set; }
    /// <summary>JSON array of enabled module keys; null means use vertical defaults.</summary>
    public string? EnabledModulesJson { get; set; }
    /// <summary>inherit | trial | active | locked — admin access force for the merchant.</summary>
    public string? AccessForce { get; set; }
    /// <summary>Why AutVent suspended or locked the workspace. The owner sees it; staff don't.</summary>
    public string? RestrictionReason { get; set; }
    /// <summary>UTC time the suspension or lock lifts by itself; null means until an admin lifts it.</summary>
    public DateTime? RestrictedUntil { get; set; }
    /// <summary>JSON of which automatic emails go to members (welcome, receipts...); null means defaults.</summary>
    public string? MemberEmailSettingsJson { get; set; }
    public virtual ICollection<Store> Stores { get; set; } = [];
}
