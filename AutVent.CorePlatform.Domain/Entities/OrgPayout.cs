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

    public decimal Amount { get; set; }
    public string Currency { get; set; } = "NGN";

    /// <summary>Our reference, sent to Paystack. Unique; Paystack refuses a reused one.</summary>
    public string Reference { get; set; } = string.Empty;

    public string? RecipientCode { get; set; }
    public string? TransferCode { get; set; }

    public PayoutStatus Status { get; set; }
    public string? FailureReason { get; set; }
    public string? Note { get; set; }

    public long RequestedByUserId { get; set; }
    public DateTime? DateCompleted { get; set; }
}
