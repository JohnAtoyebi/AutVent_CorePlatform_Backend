using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>
/// A shareable link anyone can use to ask to join a workspace. The owner sets who joiners
/// become (member, volunteer…), when the link stops working, how many people it can take,
/// and optionally a fee paid through AutVent's Paystack before the invite email goes out.
/// Joiners confirm by email and get an AutVent login with the limited Member role.
/// </summary>
public class WorkspaceInviteLink : BaseEntity
{
    public long BusinessId { get; set; }
    public long CreatedByUserId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Token { get; set; } = string.Empty;

    /// <summary>What joiners are recorded as in the workspace's people list.</summary>
    public OrgPersonRole PersonRole { get; set; } = OrgPersonRole.Member;

    /// <summary>
    /// True: joiners confirm their email and get an AutVent login (Member role).
    /// False: they're only added to the people list, no account needed.
    /// </summary>
    public bool GrantsLogin { get; set; } = true;

    public DateTime ExpiresAtUtc { get; set; }

    /// <summary>Null means no limit. Counted when someone finishes joining.</summary>
    public int? MaxJoins { get; set; }
    public int JoinedCount { get; set; }

    /// <summary>Null or 0 means free.</summary>
    public decimal? FeeAmount { get; set; }
    public string Currency { get; set; } = "NGN";

    /// <summary>How a paid join is recorded in the workspace ledger (Dues by default).</summary>
    public OrgLedgerEntryType FeeEntryType { get; set; } = OrgLedgerEntryType.Dues;

    /// <summary>Extra questions the owner asks joiners, as JSON. Null when there are none.</summary>
    public string? CustomFieldsJson { get; set; }

    /// <summary>
    /// The workspace role joiners get when the link gives a login. Null means the limited
    /// Member role (dashboard only), which the owner can change under staff roles.
    /// </summary>
    public long? RoleId { get; set; }
    public virtual Role? Role { get; set; }

    /// <summary>
    /// The group (unit) joiners are added to. Null means the workspace only.
    /// The link closes when the group reaches its member limit.
    /// </summary>
    public long? UnitId { get; set; }
    public virtual OrgUnit? Unit { get; set; }

    public virtual Business Business { get; set; } = null!;
    public virtual ICollection<WorkspaceJoinRequest> Requests { get; set; } = new List<WorkspaceJoinRequest>();
}
