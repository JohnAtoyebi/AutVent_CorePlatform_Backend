using System.ComponentModel.DataAnnotations;
using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Common.Requests;

/// <summary>Filters for the admin list of subscription payments.</summary>
public sealed class SubscriptionPaymentQuery
{
    public TransactionVerificationStatus? Status { get; init; }
    public long? BusinessId { get; init; }

    /// <summary>Matches the reference, workspace name, owner name or owner email.</summary>
    [MaxLength(100)]
    public string? Search { get; init; }

    /// <summary>Checkout started on or after this time (UTC).</summary>
    public DateTime? From { get; init; }

    /// <summary>Checkout started before this time (UTC).</summary>
    public DateTime? To { get; init; }

    [Range(1, int.MaxValue)]
    public int PageNumber { get; init; } = 1;

    [Range(1, 200)]
    public int PageSize { get; init; } = 25;
}
