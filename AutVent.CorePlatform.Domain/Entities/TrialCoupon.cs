namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>
/// A code an admin hands out that adds free days to a workspace's trial when the owner redeems it.
/// Each workspace can redeem a given code once.
/// </summary>
public class TrialCoupon : BaseEntity
{
    /// <summary>Upper-case, unique, e.g. "CHURCH30".</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Internal note for admins, e.g. "Lagos church outreach, Dec 2026".</summary>
    public string? Description { get; set; }

    /// <summary>Days added to the trial when redeemed.</summary>
    public int ExtraDays { get; set; }

    /// <summary>How many workspaces may redeem it in total. Null = no limit.</summary>
    public int? MaxRedemptions { get; set; }

    public int RedemptionCount { get; set; }

    /// <summary>Last moment the code can be redeemed. Null = never expires.</summary>
    public DateTime? ExpiresAtUtc { get; set; }

    public virtual ICollection<TrialCouponRedemption> Redemptions { get; set; } = new List<TrialCouponRedemption>();
}

public class TrialCouponRedemption : BaseEntity
{
    public long TrialCouponId { get; set; }
    public long BusinessId { get; set; }
    public long RedeemedByUserId { get; set; }
    public int DaysAdded { get; set; }
    public DateTime PreviousEndDate { get; set; }
    public DateTime NewEndDate { get; set; }
    public DateTime RedeemedAtUtc { get; set; }

    public virtual TrialCoupon TrialCoupon { get; set; } = null!;
    public virtual Business Business { get; set; } = null!;
}
