using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>
/// A shareable donation page (link and QR code) with its own title, e.g. "School feeding drive".
/// Gifts made through it are paid on Paystack and recorded as donations, against a programme if one is set.
/// </summary>
public class OrgDonationLink : BaseEntity
{
    public long BusinessId { get; set; }
    public long CreatedByUserId { get; set; }
    public string Token { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>Gifts go to this programme (or group). Null: the organization in general.</summary>
    public long? UnitId { get; set; }

    /// <summary>Everyone gives this amount. Null: the donor chooses.</summary>
    public decimal? FixedAmount { get; set; }

    /// <summary>Comma-separated amounts offered as quick picks when the donor chooses, e.g. "1000,5000,10000".</summary>
    public string? SuggestedAmounts { get; set; }

    /// <summary>A target shown as a progress bar on the page.</summary>
    public decimal? GoalAmount { get; set; }

    public string Currency { get; set; } = "NGN";

    /// <summary>What payments through it are recorded as: Donation (default), Dues or Contribution.</summary>
    public OrgLedgerEntryType EntryType { get; set; } = OrgLedgerEntryType.Donation;
    public DateTime? ExpiresAtUtc { get; set; }

    public virtual Business Business { get; set; } = null!;
    public virtual OrgUnit? Unit { get; set; }
    public virtual ICollection<OrgDonation> Donations { get; set; } = new List<OrgDonation>();
}
