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
    /// <summary>JSON of the recurring dues schedule (amount, weekly/monthly/yearly); null means none.</summary>
    public string? DuesScheduleJson { get; set; }
    public virtual ICollection<Store> Stores { get; set; } = [];

    // ── AutShop (public online shop at shop.autvent.com/{ShopSlug}) ──
    /// <summary>Lowercase letters, numbers and hyphens; unique across businesses. Null until the owner picks one.</summary>
    public string? ShopSlug { get; set; }
    /// <summary>True when customers can open the shop and pay.</summary>
    public bool ShopEnabled { get; set; }
    public string? ShopDescription { get; set; }
    /// <summary>Customers can collect online orders themselves.</summary>
    public bool ShopPickupEnabled { get; set; }
    /// <summary>Where and when to collect, shown to the customer.</summary>
    public string? ShopPickupNote { get; set; }
    /// <summary>The branch whose products the shop lists and whose stock online sales reduce. Customers never see it.</summary>
    public long? ShopStoreId { get; set; }
    public virtual Store? ShopStore { get; set; }
    /// <summary>Paystack bank code of the account shop money settles into.</summary>
    public string? ShopSettlementBankCode { get; set; }
    public string? ShopSettlementBankName { get; set; }
    public string? ShopSettlementAccountNumber { get; set; }
    /// <summary>The account name Paystack's resolve call returned.</summary>
    public string? ShopSettlementAccountName { get; set; }
    /// <summary>Paystack subaccount (ACCT_…) that customer payments split into.</summary>
    public string? PaystackSubaccountCode { get; set; }
}
