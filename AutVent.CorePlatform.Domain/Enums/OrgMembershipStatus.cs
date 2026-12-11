namespace AutVent.CorePlatform.Domain.Enums;

public enum OrgMembershipStatus
{
    Active = 1,
    Lapsed = 2,
    Pending = 3,

    /// <summary>Still on the list but not taking part, e.g. moved away for a while.</summary>
    Inactive = 4,

    /// <summary>Barred for now by the organization.</summary>
    Suspended = 5,

    /// <summary>Moved to another branch or organization.</summary>
    Transferred = 6,
    Deceased = 7
}
