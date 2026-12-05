using System.ComponentModel.DataAnnotations;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class SaveJoinLinkRequest
{
    [Required, MaxLength(150)]
    public string Title { get; init; } = string.Empty;

    [MaxLength(1000)]
    public string? Description { get; init; }

    /// <summary>What joiners become in the people list. Member by default.</summary>
    public OrgPersonRole PersonRole { get; init; } = OrgPersonRole.Member;

    /// <summary>True gives joiners an AutVent login; false only adds them to the people list.</summary>
    public bool GrantsLogin { get; init; } = true;

    /// <summary>When the link stops working (UTC). Up to a year ahead.</summary>
    [Required]
    public DateTime ExpiresAtUtc { get; init; }

    /// <summary>Most people who can join with it. Empty means no limit.</summary>
    [Range(1, 100000)]
    public int? MaxJoins { get; init; }

    /// <summary>Fee in naira paid before joining. Empty or 0 means free.</summary>
    [Range(0, 10000000)]
    public decimal? FeeAmount { get; init; }

    /// <summary>How the fee shows in the ledger: Dues, Contribution or Donation.</summary>
    public OrgLedgerEntryType FeeEntryType { get; init; } = OrgLedgerEntryType.Dues;

    /// <summary>On update: false turns the link off.</summary>
    public bool IsActive { get; init; } = true;

    /// <summary>Extra questions for joiners. Null on update keeps the current ones; [] removes them.</summary>
    [MaxLength(JoinLinkFields.MaxFields)]
    public List<JoinLinkField>? CustomFields { get; init; }

    /// <summary>Workspace role for joiners who get a login. Empty means the limited Member role.</summary>
    public long? RoleId { get; init; }

    /// <summary>The group joiners are added to. Empty means the workspace only.</summary>
    public long? UnitId { get; init; }
}

public sealed class JoinWithLinkRequest
{
    [Required, MaxLength(200)]
    public string FullName { get; init; } = string.Empty;

    [Required, EmailAddress, MaxLength(200)]
    public string EmailAddress { get; init; } = string.Empty;

    [MaxLength(20)]
    public string? PhoneNumber { get; init; }

    /// <summary>Answers to the link's extra questions, by question key.</summary>
    public Dictionary<string, string?>? Answers { get; init; }
}

public sealed class JoinPaymentWebhookRequest
{
    public string Reference { get; set; } = string.Empty;
}
