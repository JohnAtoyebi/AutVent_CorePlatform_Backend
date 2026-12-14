using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class DonationLinkResponse
{
    public long Id { get; init; }
    public string Token { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string? Description { get; init; }
    public long? UnitId { get; init; }
    public string? UnitName { get; init; }
    public decimal? FixedAmount { get; init; }
    public IReadOnlyList<decimal> SuggestedAmounts { get; init; } = [];
    public decimal? GoalAmount { get; init; }
    public string Currency { get; init; } = "NGN";
    public DateTime? ExpiresAtUtc { get; init; }
    public bool IsActive { get; init; }
    public decimal Raised { get; init; }
    public int DonationCount { get; init; }
    public DateTime DateCreated { get; init; }
    public OrgLedgerEntryType EntryType { get; init; }
}

public sealed class DonationResponse
{
    public long Id { get; init; }
    public string DonorName { get; init; } = string.Empty;
    public string DonorEmail { get; init; } = string.Empty;
    public string? Message { get; init; }
    public bool Anonymous { get; init; }
    public decimal Amount { get; init; }
    public string Currency { get; init; } = "NGN";
    public DateTime? PaidAtUtc { get; init; }
}

public sealed class PublicDonationLinkResponse
{
    public string Title { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string WorkspaceName { get; init; } = string.Empty;
    public string? ProgrammeName { get; init; }
    public decimal? FixedAmount { get; init; }
    public IReadOnlyList<decimal> SuggestedAmounts { get; init; } = [];
    public decimal? GoalAmount { get; init; }

    /// <summary>Only shown with a goal, so the progress bar has something to fill.</summary>
    public decimal? Raised { get; init; }
    public int? DonationCount { get; init; }
    public string Currency { get; init; } = "NGN";
    public DateTime? ExpiresAtUtc { get; init; }

    /// <summary>Donation or Dues: the page says "Give" or "Pay dues".</summary>
    public OrgLedgerEntryType EntryType { get; init; }

    /// <summary>Opened from a member's reminder: the dues being paid, and who they're for.</summary>
    public PublicDueResponse? Due { get; init; }
}

public sealed class PublicDueResponse
{
    /// <summary>Everything they owe, oldest first.</summary>
    public IReadOnlyList<PublicDueItem> Items { get; init; } = [];
    public decimal Total { get; init; }

    /// <summary>The least they may pay: their oldest period in full. Equal to Total when only one is owed.</summary>
    public decimal Minimum { get; init; }
    public string Currency { get; init; } = "NGN";
    public string FullName { get; init; } = string.Empty;
    public string? EmailAddress { get; init; }

    /// <summary>Nothing owed any more: the page says so instead of taking a payment.</summary>
    public bool Settled { get; init; }
}

public sealed class PublicDueItem
{
    public string Label { get; init; } = string.Empty;
    public decimal Amount { get; init; }
}

public sealed class DonateResponse
{
    public string PaymentUrl { get; init; } = string.Empty;
    public string Reference { get; init; } = string.Empty;
}

public sealed class DonationPaymentStatusResponse
{
    /// <summary>"paid", "pending" or "failed".</summary>
    public string Status { get; init; } = "pending";
    public string WorkspaceName { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string DonorName { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public string Currency { get; init; } = "NGN";
    public OrgLedgerEntryType EntryType { get; init; }
}
