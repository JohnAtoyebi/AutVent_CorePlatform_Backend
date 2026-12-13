using System.ComponentModel.DataAnnotations;
using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class InboundTransferQuery
{
    public InboundTransferStatus? Status { get; init; }
    public long? BusinessId { get; init; }

    /// <summary>"edu" for AutVent Edu payments (plans and courses); anything else lists workspace money only.</summary>
    public string? Kind { get; init; }

    /// <summary>Matches reference, account number, sender or workspace name.</summary>
    [MaxLength(100)]
    public string? Search { get; init; }

    public DateTime? From { get; init; }
    public DateTime? To { get; init; }

    [Range(1, int.MaxValue)]
    public int PageNumber { get; init; } = 1;

    [Range(1, 200)]
    public int PageSize { get; init; } = 25;
}

public sealed class AssignInboundTransferRequest
{
    [Range(1, long.MaxValue)]
    public long BusinessId { get; init; }

    /// <summary>Giving, Dues, Donation or Contribution.</summary>
    public OrgLedgerEntryType EntryType { get; init; }

    [MaxLength(500)]
    public string? Note { get; init; }
}

public sealed class RecordPaystackPaymentRequest
{
    /// <summary>The Paystack transaction reference, as shown on the Paystack dashboard.</summary>
    [Required, MaxLength(100)]
    public string Reference { get; init; } = string.Empty;
}

public sealed class IgnoreInboundTransferRequest
{
    [Required, MaxLength(500)]
    public string Note { get; init; } = string.Empty;
}

public sealed class PayoutQuery
{
    public PayoutStatus? Status { get; init; }
    public long? BusinessId { get; init; }

    [Range(1, int.MaxValue)]
    public int PageNumber { get; init; } = 1;

    [Range(1, 200)]
    public int PageSize { get; init; } = 25;
}

public sealed class ResolvePayoutAccountRequest
{
    [Range(1, long.MaxValue)]
    public long BusinessId { get; init; }

    [Range(1, long.MaxValue)]
    public long BankAccountId { get; init; }

    [Required, MaxLength(20)]
    public string BankCode { get; init; } = string.Empty;
}

public sealed class CreatePayoutRequest
{
    [Range(1, long.MaxValue)]
    public long BusinessId { get; init; }

    [Range(1, long.MaxValue)]
    public long BankAccountId { get; init; }

    [Required, MaxLength(20)]
    public string BankCode { get; init; } = string.Empty;

    [Range(1, 100_000_000)]
    public decimal Amount { get; init; }

    [MaxLength(500)]
    public string? Note { get; init; }
}

/// <summary>An admin approves a workspace's withdrawal request: confirm its bank from Paystack's list, then it's sent.</summary>
public sealed class ApproveWithdrawalRequest
{
    [Required, MaxLength(20)]
    public string BankCode { get; init; } = string.Empty;
}

/// <summary>An admin turns a withdrawal request down. The workspace sees the reason.</summary>
/// <summary>Why an admin called off a payout Paystack never sent. The workspace sees it.</summary>
public sealed class CancelPayoutRequest
{
    [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.MinLength(3), System.ComponentModel.DataAnnotations.MaxLength(500)]
    public string Reason { get; init; } = string.Empty;
}

public sealed class RejectWithdrawalRequest
{
    [Required, MinLength(3), MaxLength(500)]
    public string Reason { get; init; } = string.Empty;
}

/// <summary>The workspace asks AutVent to pay some of its balance to one of its own bank accounts.</summary>
public sealed class RequestWithdrawalRequest
{
    [Range(1, long.MaxValue)]
    public long BankAccountId { get; init; }

    [Range(1, 100_000_000)]
    public decimal Amount { get; init; }

    [MaxLength(500)]
    public string? Note { get; init; }
}

public sealed class FinalizePayoutRequest
{
    [Required, MaxLength(10)]
    public string Otp { get; init; } = string.Empty;
}

/// <summary>A Paystack transfer.* event, forwarded by the merchant app after it checked the signature.</summary>
public sealed class PayoutWebhookRequest
{
    [Required, MaxLength(100)]
    public string Reference { get; init; } = string.Empty;
}

/// <summary>What AutVent charges per workspace withdrawal and the smallest one, in naira.</summary>
public sealed class SaveWithdrawalSettingsRequest
{
    public decimal Fee { get; init; }
    public decimal Minimum { get; init; }
}
