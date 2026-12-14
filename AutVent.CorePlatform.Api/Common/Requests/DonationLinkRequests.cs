using AutVent.CorePlatform.Domain.Enums;
using System.ComponentModel.DataAnnotations;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class SaveDonationLinkRequest
{
    [Required, MaxLength(150)]
    public string Title { get; init; } = string.Empty;

    [MaxLength(2000)]
    public string? Description { get; init; }

    /// <summary>Gifts go to this programme or group. Null: the organization in general.</summary>
    public long? UnitId { get; init; }

    /// <summary>Everyone gives this amount. Null: the donor chooses.</summary>
    public decimal? FixedAmount { get; init; }

    /// <summary>Quick-pick amounts when the donor chooses, e.g. [1000, 5000, 10000].</summary>
    public IReadOnlyCollection<decimal>? SuggestedAmounts { get; init; }

    public decimal? GoalAmount { get; init; }

    /// <summary>Null: open until turned off.</summary>
    public DateTime? ExpiresAtUtc { get; init; }

    /// <summary>Donation (default) or Dues. Kept as it is when a link is edited without it.</summary>
    public OrgLedgerEntryType? EntryType { get; init; }
}

public sealed class DonateRequest
{
    [Required, MaxLength(200)]
    public string FullName { get; init; } = string.Empty;

    [Required, EmailAddress, MaxLength(200)]
    public string EmailAddress { get; init; } = string.Empty;

    [MaxLength(40)]
    public string? PhoneNumber { get; init; }

    /// <summary>Ignored when the link has a fixed amount.</summary>
    public decimal? Amount { get; init; }

    [MaxLength(500)]
    public string? Message { get; init; }

    public bool Anonymous { get; init; }

    /// <summary>From a dues reminder's pay link: pays that member's pending entry, at its amount.</summary>
    [MaxLength(80)]
    public string? Due { get; init; }
}
