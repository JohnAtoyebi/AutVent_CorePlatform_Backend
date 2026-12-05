using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>One person using a join link, from the form through payment to their first sign-in.</summary>
public class WorkspaceJoinRequest : BaseEntity
{
    public long LinkId { get; set; }
    public long BusinessId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string EmailAddress { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }

    /// <summary>The joiner's answers to the link's extra questions, as JSON.</summary>
    public string? AnswersJson { get; set; }
    public JoinRequestStatus Status { get; set; } = JoinRequestStatus.Invited;

    /// <summary>Paystack reference (avjoin_…) for a paid link.</summary>
    public string? PaymentReference { get; set; }
    public decimal? AmountPaid { get; set; }
    public DateTime? PaidAtUtc { get; set; }
    public long? LedgerEntryId { get; set; }

    public long? PersonId { get; set; }
    public long? StaffId { get; set; }
    public DateTime? JoinedAtUtc { get; set; }

    public virtual WorkspaceInviteLink Link { get; set; } = null!;
    public virtual Business Business { get; set; } = null!;
    public virtual OrgPerson? Person { get; set; }
}
