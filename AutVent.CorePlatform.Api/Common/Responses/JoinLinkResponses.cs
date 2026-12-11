using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Common.Responses;

/// <summary>A join link, for the workspace owner.</summary>
public sealed class JoinLinkResponse
{
    public long Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string Token { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public OrgPersonRole PersonRole { get; init; }
    public bool GrantsLogin { get; init; }
    public DateTime ExpiresAtUtc { get; init; }
    public int? MaxJoins { get; init; }
    public int JoinedCount { get; init; }
    public int PendingCount { get; init; }
    public decimal? FeeAmount { get; init; }
    public string Currency { get; init; } = "NGN";
    public OrgLedgerEntryType FeeEntryType { get; init; }
    public bool IsActive { get; init; }

    /// <summary>Active, not expired and not full.</summary>
    public bool IsOpen { get; init; }
    public DateTime DateCreated { get; init; }
    public IReadOnlyList<JoinLinkField> CustomFields { get; init; } = [];

    /// <summary>Role joiners get. Null means the limited Member role.</summary>
    public long? RoleId { get; init; }
    public string RoleName { get; init; } = "Member";

    /// <summary>The group joiners are added to, if any.</summary>
    public long? UnitId { get; init; }
    public string? UnitName { get; init; }
}

public sealed class JoinRequestResponse
{
    public long Id { get; init; }
    public long LinkId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string EmailAddress { get; init; } = string.Empty;
    public string? PhoneNumber { get; init; }
    public JoinRequestStatus Status { get; init; }
    public decimal? AmountPaid { get; init; }
    public string? PaymentReference { get; init; }
    public DateTime? PaidAtUtc { get; init; }
    public DateTime? JoinedAtUtc { get; init; }
    public long? PersonId { get; init; }
    public DateTime DateCreated { get; init; }
    public IReadOnlyList<JoinLinkAnswer> Answers { get; init; } = [];
}

/// <summary>What someone opening a shared link sees before joining.</summary>
public sealed class PublicJoinLinkResponse
{
    public string Title { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string WorkspaceName { get; init; } = string.Empty;
    public string? OrganizationType { get; init; }
    public OrgPersonRole PersonRole { get; init; }
    public bool GrantsLogin { get; init; }
    public DateTime ExpiresAtUtc { get; init; }
    public decimal? FeeAmount { get; init; }
    public string Currency { get; init; } = "NGN";

    /// <summary>Null when there's no limit. Takes the group's member limit into account.</summary>
    public int? SpotsLeft { get; init; }

    /// <summary>The group joiners are added to, if any.</summary>
    public string? GroupName { get; init; }

    /// <summary>Extra questions to show on the form, after name, email and phone.</summary>
    public IReadOnlyList<JoinLinkField> CustomFields { get; init; } = [];
}

public sealed class JoinWithLinkResponse
{
    /// <summary>"invited" (check your email), "joined" (added, no account) or "payment" (go to PaymentUrl).</summary>
    public string Next { get; init; } = "invited";
    public string? PaymentUrl { get; init; }
    public string? Reference { get; init; }
}

public sealed class JoinPaymentStatusResponse
{
    /// <summary>"paid", "pending" or "failed".</summary>
    public string Status { get; init; } = "pending";
    public bool GrantsLogin { get; init; }
    public string WorkspaceName { get; init; } = string.Empty;
    public string EmailAddress { get; init; } = string.Empty;
    public decimal? AmountPaid { get; init; }
    public string Currency { get; init; } = "NGN";
}
