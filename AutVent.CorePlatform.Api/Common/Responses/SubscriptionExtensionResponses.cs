namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class SubscriptionExtensionResponse
{
    public long BusinessId { get; init; }
    public string Status { get; init; } = string.Empty;
    public string PlanName { get; init; } = string.Empty;

    /// <summary>"trial" or "plan": which end date moved.</summary>
    public string Extended { get; init; } = string.Empty;

    public DateTime PreviousEndDate { get; init; }
    public DateTime NewEndDate { get; init; }
    public int DaysAdded { get; init; }
    public bool CustomerNotified { get; init; }
}

public sealed class TrialCouponResponse
{
    public long Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string? Description { get; init; }
    public int ExtraDays { get; init; }
    public int? MaxRedemptions { get; init; }
    public int RedemptionCount { get; init; }
    public DateTime? ExpiresAtUtc { get; init; }
    public bool IsActive { get; init; }

    /// <summary>"active", "paused", "expired" or "used up".</summary>
    public string State { get; init; } = string.Empty;

    public DateTime DateCreated { get; init; }
}
