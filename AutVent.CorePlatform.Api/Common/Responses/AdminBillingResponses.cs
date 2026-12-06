namespace AutVent.CorePlatform.Api.Common.Responses;

/// <summary>One plan checkout, as the admin portal lists it.</summary>
public sealed class SubscriptionPaymentResponse
{
    public long Id { get; init; }
    public string Reference { get; init; } = string.Empty;
    public string? ProviderReference { get; init; }
    public long BusinessId { get; init; }
    public string BusinessName { get; init; } = string.Empty;
    public string OrganizationType { get; init; } = string.Empty;
    public string? OwnerName { get; init; }
    public string? OwnerEmail { get; init; }
    public string PlanName { get; init; } = string.Empty;
    public string BillingCycle { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public string Currency { get; init; } = "NGN";
    public string Status { get; init; } = string.Empty;
    public string? FailureReason { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? PaidAt { get; init; }
}

public sealed class SubscriptionPaymentListResponse
{
    public int PageNumber { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
    public IReadOnlyCollection<SubscriptionPaymentResponse> Items { get; init; } = [];

    /// <summary>
    /// Figures over every payment the search and dates match, whatever the status filter,
    /// so the status tabs can show their counts.
    /// </summary>
    public decimal PaidAmount { get; init; }
    public int PaidCount { get; init; }
    public int PendingCount { get; init; }
    public int FailedCount { get; init; }
    public int AbandonedCount { get; init; }
    public int PayingWorkspaces { get; init; }
}
