using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>
/// One bank transfer into a Paystack dedicated virtual account, kept whether or not it matched a
/// workspace. AutVent holds the money until it is paid out, so this is the inflow side of reconciliation.
/// </summary>
public class InboundTransfer : BaseEntity
{
    /// <summary>Paystack's transaction reference. Unique: the same webhook twice is one transfer.</summary>
    public string Reference { get; set; } = string.Empty;

    /// <summary>The virtual account (NUBAN) the money was sent to.</summary>
    public string AccountNumber { get; set; } = string.Empty;

    public long? BusinessId { get; set; }
    public virtual Business? Business { get; set; }

    public long? BankAccountId { get; set; }
    public virtual BusinessBankAccount? BankAccount { get; set; }

    public long? LedgerEntryId { get; set; }
    public virtual OrgLedgerEntry? LedgerEntry { get; set; }

    /// <summary>What the sender paid.</summary>
    public decimal Amount { get; set; }

    /// <summary>Paystack's fee for this transfer.</summary>
    public decimal Fee { get; set; }

    /// <summary>Amount minus fee: what AutVent actually holds for the workspace.</summary>
    public decimal NetAmount { get; set; }

    public string Currency { get; set; } = "NGN";
    public DateTime ReceivedAtUtc { get; set; }

    public string? Channel { get; set; }
    public string? SenderName { get; set; }
    public string? SenderBank { get; set; }
    public string? SenderAccountNumber { get; set; }

    public InboundTransferStatus Status { get; set; }

    /// <summary>Why it is unmatched, or the admin's note when they assigned or ignored it.</summary>
    public string? Note { get; set; }

    public long? ResolvedByUserId { get; set; }
    public DateTime? DateResolved { get; set; }
}
