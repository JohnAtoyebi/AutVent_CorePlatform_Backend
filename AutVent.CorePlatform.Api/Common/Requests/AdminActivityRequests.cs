using System.ComponentModel.DataAnnotations;
using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class EmailDeliveryQuery
{
    public EmailDeliveryStatus? Status { get; init; }

    /// <summary>e.g. "sign-in-code", "event-reminder".</summary>
    [MaxLength(60)]
    public string? Kind { get; init; }

    public long? BusinessId { get; init; }

    /// <summary>Matches recipient, subject or workspace name.</summary>
    [MaxLength(100)]
    public string? Search { get; init; }

    public DateTime? From { get; init; }
    public DateTime? To { get; init; }

    [Range(1, int.MaxValue)]
    public int PageNumber { get; init; } = 1;

    [Range(1, 200)]
    public int PageSize { get; init; } = 25;
}

public sealed class NewAccountQuery
{
    /// <summary>"unverified", "verified" or "suspended". Empty for all.</summary>
    [MaxLength(20)]
    public string? State { get; init; }

    /// <summary>Matches name, email or phone.</summary>
    [MaxLength(100)]
    public string? Search { get; init; }

    public DateTime? From { get; init; }
    public DateTime? To { get; init; }

    [Range(1, int.MaxValue)]
    public int PageNumber { get; init; } = 1;

    [Range(1, 200)]
    public int PageSize { get; init; } = 25;
}

public sealed class ActivityFeedQuery
{
    public AuditAction? Action { get; init; }
    public long? BusinessId { get; init; }

    /// <summary>Matches description, person or workspace name.</summary>
    [MaxLength(100)]
    public string? Search { get; init; }

    public DateTime? From { get; init; }
    public DateTime? To { get; init; }

    [Range(1, int.MaxValue)]
    public int PageNumber { get; init; } = 1;

    [Range(1, 200)]
    public int PageSize { get; init; } = 25;
}
