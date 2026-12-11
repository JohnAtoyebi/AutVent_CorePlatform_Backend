using System.ComponentModel.DataAnnotations;
using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class CreateOrgPersonRequest
{
    [Required, MaxLength(200)]
    public string FullName { get; init; } = string.Empty;

    [EmailAddress, MaxLength(200)]
    public string? Email { get; init; }

    [MaxLength(40)]
    public string? Phone { get; init; }

    public OrgPersonRole Role { get; init; } = OrgPersonRole.Member;

    public OrgRecordStatus Status { get; init; } = OrgRecordStatus.Active;

    public OrgMembershipStatus? MembershipStatus { get; init; }

    [MaxLength(500)]
    public string? Tags { get; init; }

    [MaxLength(2000)]
    public string? Notes { get; init; }

    /// <summary>Their title or position, e.g. "Programme Coordinator" or "Dr.".</summary>
    [MaxLength(100)]
    public string? Title { get; init; }

    [MaxLength(150)]
    public string? Occupation { get; init; }

    [MaxLength(500)]
    public string? Address { get; init; }

    public DateTime? DateOfBirth { get; init; }

    /// <summary>Answers to the organization's custom fields, keyed by field id. Leave out to keep what's there.</summary>
    public Dictionary<string, string?>? CustomFields { get; init; }
}

public sealed class UpdateOrgPersonRequest
{
    [Required, MaxLength(200)]
    public string FullName { get; init; } = string.Empty;

    [EmailAddress, MaxLength(200)]
    public string? Email { get; init; }

    [MaxLength(40)]
    public string? Phone { get; init; }

    public OrgPersonRole Role { get; init; } = OrgPersonRole.Member;

    public OrgRecordStatus Status { get; init; } = OrgRecordStatus.Active;

    public OrgMembershipStatus? MembershipStatus { get; init; }

    [MaxLength(500)]
    public string? Tags { get; init; }

    [MaxLength(2000)]
    public string? Notes { get; init; }

    /// <summary>Their title or position, e.g. "Programme Coordinator" or "Dr.".</summary>
    [MaxLength(100)]
    public string? Title { get; init; }

    [MaxLength(150)]
    public string? Occupation { get; init; }

    [MaxLength(500)]
    public string? Address { get; init; }

    public DateTime? DateOfBirth { get; init; }

    /// <summary>Answers to the organization's custom fields, keyed by field id. Leave out to keep what's there.</summary>
    public Dictionary<string, string?>? CustomFields { get; init; }
}

public sealed class CreateOrgUnitRequest
{
    [Required, MaxLength(200)]
    public string Name { get; init; } = string.Empty;

    public OrgUnitKind Kind { get; init; } = OrgUnitKind.Department;

    [MaxLength(1000)]
    public string? Description { get; init; }

    public OrgRecordStatus Status { get; init; } = OrgRecordStatus.Active;

    /// <summary>Most people the group can hold. Empty means no limit.</summary>
    [Range(1, 100000)]
    public int? MaxMembers { get; init; }

    /// <summary>Departments: the staff member who leads it.</summary>
    public long? HeadStaffId { get; init; }
}

public sealed class UpdateOrgUnitRequest
{
    [Required, MaxLength(200)]
    public string Name { get; init; } = string.Empty;

    public OrgUnitKind Kind { get; init; } = OrgUnitKind.Department;

    [MaxLength(1000)]
    public string? Description { get; init; }

    public OrgRecordStatus Status { get; init; } = OrgRecordStatus.Active;

    /// <summary>Most people the group can hold. Empty means no limit.</summary>
    [Range(1, 100000)]
    public int? MaxMembers { get; init; }

    /// <summary>Departments: leave out to keep the head; 0 removes it.</summary>
    public long? HeadStaffId { get; init; }
}

public sealed class CreateOrgEventRequest
{
    [Required, MaxLength(200)]
    public string Title { get; init; } = string.Empty;

    public OrgEventKind Kind { get; init; } = OrgEventKind.Event;

    [Required]
    public DateTime StartsAtUtc { get; init; }

    public DateTime? EndsAtUtc { get; init; }

    [MaxLength(300)]
    public string? Location { get; init; }

    public OrgEventStatus Status { get; init; } = OrgEventStatus.Scheduled;

    [MaxLength(2000)]
    public string? Notes { get; init; }

    /// <summary>Zoom, Google Meet or other https link. The meeting runs there, not in AutVent.</summary>
    [MaxLength(500)]
    public string? MeetingUrl { get; init; }

    /// <summary>People to email. Empty means everyone who usually hears about events.</summary>
    [MaxLength(2000)]
    public List<long>? RecipientPersonIds { get; init; }

    /// <summary>Staff to email as well (company meetings). Empty with no people picked means everyone.</summary>
    [MaxLength(2000)]
    public List<long>? RecipientStaffIds { get; init; }

    /// <summary>Send the email about it at this time instead of now. Empty sends it straight away.</summary>
    public DateTime? NotifyAtUtc { get; init; }
}

public sealed class UpdateOrgEventRequest
{
    [Required, MaxLength(200)]
    public string Title { get; init; } = string.Empty;

    public OrgEventKind Kind { get; init; } = OrgEventKind.Event;

    [Required]
    public DateTime StartsAtUtc { get; init; }

    public DateTime? EndsAtUtc { get; init; }

    [MaxLength(300)]
    public string? Location { get; init; }

    public OrgEventStatus Status { get; init; } = OrgEventStatus.Scheduled;

    [MaxLength(2000)]
    public string? Notes { get; init; }

    /// <summary>Zoom, Google Meet or other https link. The meeting runs there, not in AutVent.</summary>
    [MaxLength(500)]
    public string? MeetingUrl { get; init; }

    /// <summary>People to email. Empty means everyone who usually hears about events.</summary>
    [MaxLength(2000)]
    public List<long>? RecipientPersonIds { get; init; }

    /// <summary>Staff to email as well (company meetings). Empty with no people picked means everyone.</summary>
    [MaxLength(2000)]
    public List<long>? RecipientStaffIds { get; init; }

    /// <summary>Send the email about it at this time instead of now. Empty sends it straight away.</summary>
    public DateTime? NotifyAtUtc { get; init; }

    /// <summary>Email the people on the list again, e.g. after changing the time or link.</summary>
    public bool NotifyAgain { get; init; }
}

public sealed class CreateOrgAttendanceRequest
{
    [Required]
    public long PersonId { get; init; }

    public bool Present { get; init; } = true;

    [MaxLength(500)]
    public string? Notes { get; init; }
}

public sealed class CreateOrgEventAssignmentRequest
{
    [Required]
    public long PersonId { get; init; }

    [MaxLength(120)]
    public string? Duty { get; init; }

    [MaxLength(500)]
    public string? Notes { get; init; }
}

public sealed class CreateOrgUnitMembershipRequest
{
    [Required]
    public long PersonId { get; init; }

    [MaxLength(120)]
    public string? RoleLabel { get; init; }

    [MaxLength(500)]
    public string? Notes { get; init; }
}

public sealed class CreateOrgLedgerEntryRequest
{
    public OrgLedgerEntryType EntryType { get; init; }

    [Range(0.01, double.MaxValue)]
    public decimal Amount { get; init; }

    [MaxLength(10)]
    public string Currency { get; init; } = "NGN";

    public DateTime OccurredAtUtc { get; init; } = DateTime.UtcNow;

    public long? PersonId { get; init; }

    public long? EventId { get; init; }

    public long? UnitId { get; init; }

    [MaxLength(100)]
    public string? Reference { get; init; }

    [MaxLength(2000)]
    public string? Notes { get; init; }

    public OrgLedgerEntryStatus Status { get; init; } = OrgLedgerEntryStatus.Recorded;
}

/// <summary>
/// Inbound bank transfer (e.g. Paystack dedicated virtual account) matched by account number.
/// </summary>
public sealed class InboundGivingRequest
{
    [Required, MaxLength(30)]
    public string AccountNumber { get; init; } = string.Empty;

    [Range(0.01, double.MaxValue)]
    public decimal Amount { get; init; }

    [MaxLength(10)]
    public string Currency { get; init; } = "NGN";

    [MaxLength(100)]
    public string? Reference { get; init; }

    [MaxLength(2000)]
    public string? Notes { get; init; }

    public DateTime? OccurredAtUtc { get; init; }

    /// <summary>Paystack's fee for this transfer (naira, not kobo). Zero when not sent.</summary>
    [Range(0, double.MaxValue)]
    public decimal Fee { get; init; }

    [MaxLength(50)]
    public string? Channel { get; init; }

    [MaxLength(200)]
    public string? SenderName { get; init; }

    [MaxLength(200)]
    public string? SenderBank { get; init; }

    [MaxLength(30)]
    public string? SenderAccountNumber { get; init; }
}

public sealed class UpdateOrgLedgerEntryRequest
{
    public OrgLedgerEntryType EntryType { get; init; }

    [Range(0.01, double.MaxValue)]
    public decimal Amount { get; init; }

    [MaxLength(10)]
    public string Currency { get; init; } = "NGN";

    public DateTime OccurredAtUtc { get; init; } = DateTime.UtcNow;

    public long? PersonId { get; init; }

    public long? EventId { get; init; }

    public long? UnitId { get; init; }

    [MaxLength(100)]
    public string? Reference { get; init; }

    [MaxLength(2000)]
    public string? Notes { get; init; }

    public OrgLedgerEntryStatus Status { get; init; } = OrgLedgerEntryStatus.Recorded;
}

public sealed class CreateOrgProjectRequest
{
    [Required, MaxLength(200)]
    public string Name { get; init; } = string.Empty;

    [MaxLength(2000)]
    public string? Description { get; init; }

    public OrgProjectStatus Status { get; init; } = OrgProjectStatus.Planned;

    public long? UnitId { get; init; }

    public DateTime? StartDateUtc { get; init; }

    public DateTime? EndDateUtc { get; init; }

    /// <summary>When it was finished. Only used with status Completed; defaults to now.</summary>
    public DateTime? CompletedAtUtc { get; init; }
}

public sealed class UpdateOrgProjectRequest
{
    [Required, MaxLength(200)]
    public string Name { get; init; } = string.Empty;

    [MaxLength(2000)]
    public string? Description { get; init; }

    public OrgProjectStatus Status { get; init; } = OrgProjectStatus.Planned;

    public long? UnitId { get; init; }

    public DateTime? StartDateUtc { get; init; }

    public DateTime? EndDateUtc { get; init; }

    /// <summary>When it was finished. Only used with status Completed; defaults to now.</summary>
    public DateTime? CompletedAtUtc { get; init; }
}

public sealed class CreateOrgAnnouncementRequest
{
    [Required, MaxLength(200)]
    public string Title { get; init; } = string.Empty;

    [Required, MaxLength(4000)]
    public string Body { get; init; } = string.Empty;

    public DateTime? PublishedAtUtc { get; init; }

    public OrgAnnouncementStatus Status { get; init; } = OrgAnnouncementStatus.Published;

    /// <summary>Also email this announcement to members who have an email address.</summary>
    public bool EmailMembers { get; init; }

    /// <summary>With EmailMembers: send the email at this time instead of now.</summary>
    public DateTime? EmailAtUtc { get; init; }

    public OrgAnnouncementCategory Category { get; init; } = OrgAnnouncementCategory.General;

    /// <summary>Email only the people in this unit (e.g. one programme). Null = everyone.</summary>
    public long? RecipientUnitId { get; init; }

    /// <summary>Email only these people. Empty = everyone (or the unit above).</summary>
    public IReadOnlyCollection<long>? RecipientPersonIds { get; init; }
}

public sealed class UpdateOrgAnnouncementRequest
{
    [Required, MaxLength(200)]
    public string Title { get; init; } = string.Empty;

    [Required, MaxLength(4000)]
    public string Body { get; init; } = string.Empty;

    public DateTime? PublishedAtUtc { get; init; }

    public OrgAnnouncementStatus Status { get; init; } = OrgAnnouncementStatus.Published;

    /// <summary>Also email this announcement to members who have an email address.</summary>
    public bool EmailMembers { get; init; }

    /// <summary>With EmailMembers: send the email at this time instead of now.</summary>
    public DateTime? EmailAtUtc { get; init; }

    public OrgAnnouncementCategory Category { get; init; } = OrgAnnouncementCategory.General;

    /// <summary>Email only the people in this unit (e.g. one programme). Null = everyone.</summary>
    public long? RecipientUnitId { get; init; }

    /// <summary>Email only these people. Empty = everyone (or the unit above).</summary>
    public IReadOnlyCollection<long>? RecipientPersonIds { get; init; }
}

public sealed class SaveOrgCustomFieldRequest
{
    public OrgPersonRole AppliesTo { get; init; } = OrgPersonRole.Member;

    [Required, MaxLength(100)]
    public string Label { get; init; } = string.Empty;

    public OrgCustomFieldKind Kind { get; init; } = OrgCustomFieldKind.Text;

    /// <summary>For a Select field: the choices.</summary>
    public List<string>? Options { get; init; }

    public bool Required { get; init; }

    public int SortOrder { get; init; }
}

public sealed class OrgTransactionQuery
{
    /// <summary>"all" (default), "in" for payments received, "out" for payouts.</summary>
    [MaxLength(10)]
    public string? Kind { get; init; }

    /// <summary>Matches reference, payer, note or the payout's bank.</summary>
    [MaxLength(100)]
    public string? Search { get; init; }

    public DateTime? From { get; init; }
    public DateTime? To { get; init; }

    [Range(1, int.MaxValue)]
    public int PageNumber { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;
}
