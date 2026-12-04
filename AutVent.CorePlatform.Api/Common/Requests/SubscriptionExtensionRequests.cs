namespace AutVent.CorePlatform.Api.Common.Requests;

/// <summary>
/// Admin: give a workspace more time. Send either <see cref="Days"/> (added to the current end date,
/// or to today if it has already passed) or <see cref="NewEndDate"/> (an exact date).
/// </summary>
public sealed class ExtendSubscriptionRequest
{
    public int? Days { get; init; }
    public DateTime? NewEndDate { get; init; }

    /// <summary>Optional line for the customer email and the audit trail.</summary>
    public string? Note { get; init; }

    public bool NotifyCustomer { get; init; } = true;
}

public sealed class CreateTrialCouponRequest
{
    public string Code { get; init; } = string.Empty;
    public string? Description { get; init; }
    public int ExtraDays { get; init; }
    public int? MaxRedemptions { get; init; }
    public DateTime? ExpiresAtUtc { get; init; }
}

public sealed class UpdateTrialCouponRequest
{
    public string? Description { get; init; }
    public int? MaxRedemptions { get; init; }
    public bool ClearMaxRedemptions { get; init; }
    public DateTime? ExpiresAtUtc { get; init; }
    public bool ClearExpiry { get; init; }
    public bool? IsActive { get; init; }
}

public sealed class RedeemTrialCouponRequest
{
    public string Code { get; init; } = string.Empty;
}
