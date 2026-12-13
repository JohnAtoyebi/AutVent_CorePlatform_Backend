namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class InboundTransferResponse
{
    public long Id { get; init; }
    public string Reference { get; init; } = string.Empty;
    public string AccountNumber { get; init; } = string.Empty;
    public long? BusinessId { get; init; }
    public string? BusinessName { get; init; }
    public string? AccountName { get; init; }
    public long? LedgerEntryId { get; init; }
    public string? LedgerType { get; init; }
    public decimal Amount { get; init; }
    public decimal Fee { get; init; }
    public decimal NetAmount { get; init; }
    public string Currency { get; init; } = "NGN";
    public DateTime ReceivedAtUtc { get; init; }
    public string? Channel { get; init; }
    public string? SenderName { get; init; }
    public string? SenderBank { get; init; }
    public string? SenderAccountNumber { get; init; }
    public string Status { get; init; } = string.Empty;
    public string? Note { get; init; }
    public DateTime? DateResolved { get; init; }
    /// <summary>True for an AutVent Edu payment (reference avedu_…): AutVent's own revenue, never a workspace's money.</summary>
    public bool IsEdu { get; init; }
    /// <summary>Edu payments: the plan or course bought, who it's for, and the Edu payment's own status.</summary>
    public string? EduItem { get; set; }
    public string? EduStudent { get; set; }
    public string? EduPaymentStatus { get; set; }
}

public sealed class InboundTransferListResponse
{
    public int PageNumber { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
    public IReadOnlyCollection<InboundTransferResponse> Items { get; init; } = [];

    /// <summary>Totals over every row the filter matches, not just this page.</summary>
    public decimal TotalAmount { get; init; }
    public decimal TotalFees { get; init; }
    public decimal TotalNet { get; init; }

    /// <summary>All unmatched transfers, whatever the filter: the review queue.</summary>
    public int UnmatchedCount { get; init; }
    public decimal UnmatchedAmount { get; init; }
}

public sealed class PayoutAccountOption
{
    public long Id { get; init; }
    public string BankName { get; init; } = string.Empty;
    public string AccountNumber { get; init; } = string.Empty;
    public string AccountName { get; init; } = string.Empty;
    public bool IsDefault { get; init; }
}

public sealed class WorkspaceBalanceResponse
{
    public long BusinessId { get; init; }
    public string BusinessName { get; init; } = string.Empty;
    public string OrganizationType { get; init; } = string.Empty;
    public string Currency { get; init; } = "NGN";
    public decimal InflowGross { get; init; }
    public decimal Fees { get; init; }
    public decimal InflowNet { get; init; }
    public decimal PaidOut { get; init; }

    /// <summary>Sent to Paystack but not confirmed yet (processing or waiting for an OTP).</summary>
    public decimal InFlight { get; init; }

    /// <summary>Withdrawals the workspace asked for that wait for an admin. Held, so it can't be paid twice.</summary>
    public decimal PendingApproval { get; init; }
    public int PendingApprovalCount { get; init; }

    /// <summary>InflowNet − PaidOut − InFlight − PendingApproval: what can still be paid out.</summary>
    public decimal Available { get; init; }

    public int InflowCount { get; init; }
    public DateTime? LastInflowAtUtc { get; init; }
    public DateTime? LastPayoutAtUtc { get; init; }

    /// <summary>The workspace's own bank accounts (not its virtual accounts).</summary>
    public IReadOnlyCollection<PayoutAccountOption> PayoutAccounts { get; init; } = [];
}

public sealed class WorkspaceBalanceListResponse
{
    public IReadOnlyCollection<WorkspaceBalanceResponse> Items { get; init; } = [];
    public decimal TotalHeld { get; init; }
    public decimal TotalAvailable { get; init; }
    public decimal TotalInFlight { get; init; }
    public decimal TotalPendingApproval { get; init; }
    public int TotalPendingApprovalCount { get; init; }
    public decimal TotalPaidOut { get; init; }

    /// <summary>The Paystack key is sk_live_: payouts move real money.</summary>
    public bool LiveMode { get; init; }

    /// <summary>False while the key is live and Payouts:AllowLive is off, or Paystack isn't set up.</summary>
    public bool PayoutsEnabled { get; init; }
    public string? PayoutsDisabledReason { get; init; }
}

public sealed class PayoutResponse
{
    public long Id { get; init; }
    public long BusinessId { get; init; }
    public string BusinessName { get; init; } = string.Empty;
    public string BankName { get; init; } = string.Empty;
    public string BankCode { get; init; } = string.Empty;
    public string AccountNumber { get; init; } = string.Empty;
    public string AccountName { get; init; } = string.Empty;
    /// <summary>What leaves the workspace's balance.</summary>
    public decimal Amount { get; init; }

    /// <summary>AutVent's withdrawal charge, taken out of Amount.</summary>
    public decimal Fee { get; init; }

    /// <summary>Amount − Fee: what the bank account receives.</summary>
    public decimal AmountToSend { get; init; }
    public string Currency { get; init; } = "NGN";
    public string Reference { get; init; } = string.Empty;
    public string? TransferCode { get; init; }
    public string Status { get; init; } = string.Empty;

    /// <summary>Why it failed or was reversed, or the admin's reason for rejecting a request.</summary>
    public string? FailureReason { get; init; }
    public string? Note { get; init; }
    public long? BankAccountId { get; init; }
    public long RequestedByUserId { get; init; }
    public string? RequestedByEmail { get; init; }
    public bool RequestedByWorkspace { get; init; }
    public string? DecidedByEmail { get; init; }
    public DateTime? DateDecided { get; init; }
    public DateTime DateCreated { get; init; }
    public DateTime? DateCompleted { get; init; }
}

public sealed class BankOptionResponse
{
    public string Name { get; init; } = string.Empty;
    public string Code { get; init; } = string.Empty;
}

public sealed class ResolvedPayoutAccountResponse
{
    public string BankName { get; init; } = string.Empty;
    public string BankCode { get; init; } = string.Empty;
    public string AccountNumber { get; init; } = string.Empty;

    /// <summary>The name the bank holds. Compare it with the workspace before sending.</summary>
    public string AccountName { get; init; } = string.Empty;

    /// <summary>The name the workspace typed in its settings.</summary>
    public string SavedAccountName { get; init; } = string.Empty;
}

public sealed class WithdrawalSettingsResponse
{
    public decimal Fee { get; init; }
    public decimal Minimum { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public string? UpdatedBy { get; init; }
}
