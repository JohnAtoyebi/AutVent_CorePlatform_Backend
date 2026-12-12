using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>
/// Money AutVent sent from its Paystack balance to a workspace's own bank account
/// (the outflow side of reconciliation). The destination is copied in, so later edits
/// to the workspace's bank details don't rewrite history.
/// </summary>
public class OrgPayout : BaseEntity
{
    public long BusinessId { get; set; }
    public virtual Business Business { get; set; } = null!;

    public long? BankAccountId { get; set; }
    public virtual BusinessBankAccount? BankAccount { get; set; }

    public string BankName { get; set; } = string.Empty;
    public string BankCode { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;

    /// <summary>The name the bank returned when we checked the account, not what the workspace typed.</summary>
    public string AccountName { get; set; } = string.Empty;

    /// <summary>What leaves the workspace's balance. The bank account receives Amount − Fee.</summary>
    public decimal Amount { get; set; }

    /// <summary>AutVent's charge for a withdrawal the workspace asked for, taken out of Amount. 0 for payouts an admin started.</summary>
    public decimal Fee { get; set; }
    public string Currency { get; set; } = "NGN";

    /// <summary>Our reference, sent to Paystack. Unique; Paystack refuses a reused one.</summary>
    public string Reference { get; set; } = string.Empty;

    public string? RecipientCode { get; set; }
    public string? TransferCode { get; set; }

    public PayoutStatus Status { get; set; }
    public string? FailureReason { get; set; }
    public string? Note { get; set; }

    public long RequestedByUserId { get; set; }

    /// <summary>True when the workspace asked for it (a withdrawal request), false when an admin sent it directly.</summary>
    public bool RequestedByWorkspace { get; set; }

    /// <summary>The admin who approved or rejected a withdrawal request, and when.</summary>
    public long? DecidedByUserId { get; set; }
    public DateTime? DateDecided { get; set; }

    public DateTime? DateCompleted { get; set; }
}
