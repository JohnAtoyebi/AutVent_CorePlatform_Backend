using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>One gift through a donation link: a Paystack checkout, then a donation in the ledger once paid.</summary>
public class OrgDonation : BaseEntity
{
    public long BusinessId { get; set; }
    public long LinkId { get; set; }
    public string DonorName { get; set; } = string.Empty;
    public string DonorEmail { get; set; } = string.Empty;
    public string? DonorPhone { get; set; }
    public string? Message { get; set; }

    /// <summary>Hide the donor's name on the organization's lists and the public page.</summary>
    public bool Anonymous { get; set; }

    public decimal Amount { get; set; }
    public string Currency { get; set; } = "NGN";
    public string PaymentReference { get; set; } = string.Empty;
    public OrgDonationStatus Status { get; set; } = OrgDonationStatus.AwaitingPayment;
    public DateTime? PaidAtUtc { get; set; }
    public long? LedgerEntryId { get; set; }

    /// <summary>Set when the donor's email matches someone already on the organization's people list.</summary>
    public long? PersonId { get; set; }

    public virtual Business Business { get; set; } = null!;
    public virtual OrgDonationLink Link { get; set; } = null!;
}
