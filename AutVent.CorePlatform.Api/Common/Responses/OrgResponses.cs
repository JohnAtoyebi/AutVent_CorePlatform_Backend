using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class OrgPersonResponse
{
    public long Id { get; init; }
    public long BusinessId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public OrgPersonRole Role { get; init; }
    public OrgRecordStatus Status { get; init; }
    public OrgMembershipStatus? MembershipStatus { get; init; }
    public string? Tags { get; init; }
    public string? Notes { get; init; }
    public string? Title { get; init; }
    public string? Occupation { get; init; }
    public string? Address { get; init; }
    public DateTime? DateOfBirth { get; init; }
    public Dictionary<string, string> CustomFields { get; init; } = [];
    public DateTime DateCreated { get; init; }

    /// <summary>Groups, departments and programmes the person is in. Filled on the people list; a person can be in any number.</summary>
    public IReadOnlyList<OrgPersonUnitResponse> Units { get; set; } = [];
}

public sealed class OrgPersonUnitResponse
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public OrgUnitKind Kind { get; init; }
}

/// <summary>What happened to each row of an uploaded people spreadsheet.</summary>
public sealed class OrgPeopleImportResponse
{
    public int Added { get; init; }

    /// <summary>Rows whose email was already on the list (or earlier in the same file).</summary>
    public int Skipped { get; init; }

    /// <summary>Rows that weren't added, with the spreadsheet row number and why.</summary>
    public IReadOnlyList<OrgPeopleImportProblem> Problems { get; init; } = [];
}

public sealed class OrgPeopleImportProblem
{
    public int Row { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class OrgUnitResponse
{
    public long Id { get; init; }
    public long BusinessId { get; init; }
    public string Name { get; init; } = string.Empty;
    public OrgUnitKind Kind { get; init; }
    public string? Description { get; init; }
    public OrgRecordStatus Status { get; init; }
    public int MemberCount { get; init; }

    /// <summary>Null means no limit.</summary>
    public int? MaxMembers { get; init; }
    public DateTime DateCreated { get; init; }

    /// <summary>Departments: who leads it, and how many staff work in it.</summary>
    public long? HeadStaffId { get; init; }
    public string? HeadName { get; init; }
    public string? HeadJobTitle { get; init; }
    public int StaffCount { get; init; }
}

public sealed class OrgEventResponse
{
    public long Id { get; init; }
    public long BusinessId { get; init; }
    public string Title { get; init; } = string.Empty;
    public OrgEventKind Kind { get; init; }
    public DateTime StartsAtUtc { get; init; }
    public DateTime? EndsAtUtc { get; init; }
    public string? Location { get; init; }
    public OrgEventStatus Status { get; init; }
    public string? Notes { get; init; }
    public string? MeetingUrl { get; init; }
    public IReadOnlyList<long> RecipientPersonIds { get; init; } = [];
    public IReadOnlyList<long> RecipientStaffIds { get; init; } = [];

    /// <summary>When the "new event" email is due, if it hasn't gone yet.</summary>
    public DateTime? NoticeAtUtc { get; init; }
    public int AttendanceCount { get; init; }
    public int AssignmentCount { get; init; }
    public DateTime DateCreated { get; init; }
}

public sealed class OrgAttendanceResponse
{
    public long Id { get; init; }
    public long EventId { get; init; }
    public long PersonId { get; init; }
    public string PersonName { get; init; } = string.Empty;
    public bool Present { get; init; }
    public string? Notes { get; init; }
    public DateTime DateCreated { get; init; }
}

public sealed class OrgEventAssignmentResponse
{
    public long Id { get; init; }
    public long EventId { get; init; }
    public string EventTitle { get; init; } = string.Empty;
    public long PersonId { get; init; }
    public string PersonName { get; init; } = string.Empty;
    public string? Duty { get; init; }
    public string? Notes { get; init; }
    public DateTime DateCreated { get; init; }
}

public sealed class OrgUnitMembershipResponse
{
    public long Id { get; init; }
    public long UnitId { get; init; }
    public string UnitName { get; init; } = string.Empty;
    public long PersonId { get; init; }
    public string PersonName { get; init; } = string.Empty;
    public string? PersonEmail { get; init; }
    public string? PersonPhone { get; init; }
    public string? RoleLabel { get; init; }
    public string? Notes { get; init; }
    public DateTime DateCreated { get; init; }
}

public sealed class OrgLedgerEntryResponse
{
    public long Id { get; init; }
    public long BusinessId { get; init; }
    public OrgLedgerEntryType EntryType { get; init; }
    public decimal Amount { get; init; }
    public string Currency { get; init; } = string.Empty;
    public DateTime OccurredAtUtc { get; init; }
    public long? PersonId { get; init; }
    public string? PersonName { get; init; }
    public long? EventId { get; init; }
    public string? EventTitle { get; init; }
    public long? UnitId { get; init; }
    public string? UnitName { get; init; }
    public string? Reference { get; init; }
    public string? Notes { get; init; }
    public OrgLedgerEntryStatus Status { get; init; }
    public DateTime DateCreated { get; init; }

    /// <summary>Paystack confirmed this payment, so it can't be edited or deleted.</summary>
    public bool IsPaystackPayment { get; init; }
}

public sealed class OrgProjectResponse
{
    public long Id { get; init; }
    public long BusinessId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public OrgProjectStatus Status { get; init; }
    public long? UnitId { get; init; }
    public string? UnitName { get; init; }
    public DateTime? StartDateUtc { get; init; }
    public DateTime? EndDateUtc { get; init; }
    public DateTime? CompletedAtUtc { get; init; }
    public DateTime DateCreated { get; init; }
}

public sealed class OrgAnnouncementResponse
{
    public long Id { get; init; }
    public long BusinessId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public DateTime PublishedAtUtc { get; init; }
    public OrgAnnouncementStatus Status { get; init; }

    /// <summary>When the email to members is due, if it hasn't gone yet.</summary>
    public DateTime? EmailAtUtc { get; init; }
    public OrgAnnouncementCategory Category { get; init; }
    public long? RecipientUnitId { get; init; }
    public IReadOnlyList<long> RecipientPersonIds { get; init; } = [];
    public DateTime DateCreated { get; init; }
}

public sealed class OrgMetricsResponse
{
    public string OrganizationType { get; init; } = string.Empty;
    public int PeopleCount { get; init; }
    public int MembersCount { get; init; }
    public int VolunteersCount { get; init; }
    public int BeneficiariesCount { get; init; }
    public int ClientsCount { get; init; }
    public int StudentsCount { get; init; }
    public int StaffCount { get; init; }
    public int UnitsCount { get; init; }
    public int EventsCount { get; init; }
    public int ProjectsCount { get; init; }
    public int AnnouncementsCount { get; init; }
    public decimal IncomeTotal { get; init; }
    public decimal ExpenseTotal { get; init; }
    public decimal NetTotal { get; init; }
    public string Currency { get; init; } = "NGN";
}

public sealed class OrgCustomFieldResponse
{
    public long Id { get; init; }
    public OrgPersonRole AppliesTo { get; init; }
    public string Label { get; init; } = string.Empty;
    public OrgCustomFieldKind Kind { get; init; }
    public IReadOnlyList<string> Options { get; init; } = [];
    public bool Required { get; init; }
    public int SortOrder { get; init; }
}

/// <summary>Money AutVent holds for the workspace: what came in through Paystack and what was paid out.</summary>
public sealed class OrgTransactionsResponse
{
    public OrgTransactionSummaryResponse Summary { get; init; } = new();
    public PagedResponse<OrgTransactionResponse> Transactions { get; init; } = new();
}

public sealed class OrgTransactionSummaryResponse
{
    /// <summary>Everything paid in through Paystack, before fees.</summary>
    public decimal Received { get; init; }
    public decimal Fees { get; init; }
    /// <summary>Received minus Paystack's fees.</summary>
    public decimal Net { get; init; }
    public decimal PaidOut { get; init; }
    /// <summary>Payouts sent and not yet confirmed by the bank.</summary>
    public decimal InFlight { get; init; }
    /// <summary>Withdrawals the workspace asked for that wait for AutVent's approval. Held until then.</summary>
    public decimal PendingApproval { get; init; }
    /// <summary>Net minus payouts paid, on their way or waiting for approval: what can be withdrawn now.</summary>
    public decimal Available { get; init; }
    public string Currency { get; init; } = "NGN";

    /// <summary>AutVent's charge per withdrawal, taken out of the amount asked for.</summary>
    public decimal WithdrawalFee { get; init; }
    /// <summary>The smallest withdrawal the workspace can ask for.</summary>
    public decimal WithdrawalMinimum { get; init; }
    /// <summary>Only the workspace owner can ask for a withdrawal.</summary>
    public bool CanWithdraw { get; init; }
    /// <summary>The workspace's own bank accounts (not its AutVent account numbers), for the withdrawal form.</summary>
    public IReadOnlyCollection<WithdrawalAccountResponse> WithdrawalAccounts { get; init; } = [];
}

/// <summary>A withdrawal as the workspace sees it: no Paystack codes, staff details or technical failure text.</summary>
public sealed class WorkspaceWithdrawalResponse
{
    public long Id { get; init; }
    public string Reference { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public decimal Fee { get; init; }
    public decimal AmountToSend { get; init; }
    /// <summary>The workspace's wording, e.g. "Awaiting approval".</summary>
    public string Status { get; init; } = string.Empty;
    public string BankName { get; init; } = string.Empty;
    /// <summary>Last four digits only.</summary>
    public string AccountNumber { get; init; } = string.Empty;
    public string AccountName { get; init; } = string.Empty;
    public DateTime DateCreated { get; init; }
}

public sealed class WithdrawalAccountResponse
{
    public long Id { get; init; }
    public string BankName { get; init; } = string.Empty;
    /// <summary>Last four digits only.</summary>
    public string AccountNumber { get; init; } = string.Empty;
    public string AccountName { get; init; } = string.Empty;
    public bool IsDefault { get; init; }
}

public sealed class OrgTransactionResponse
{
    /// <summary>"in-{id}" for a payment, "out-{id}" for a payout.</summary>
    public string Id { get; init; } = string.Empty;
    /// <summary>"in" or "out".</summary>
    public string Direction { get; init; } = "in";
    /// <summary>Donation link, Join fee, Bank transfer, Paystack payment or Payout.</summary>
    public string Source { get; init; } = string.Empty;
    public string? Description { get; init; }
    /// <summary>Who paid, or the bank account a payout went to.</summary>
    public string? Counterparty { get; init; }
    public string? Channel { get; init; }
    public string Reference { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public decimal Fee { get; init; }
    public decimal Net { get; init; }
    public string Currency { get; init; } = "NGN";
    public string Status { get; init; } = string.Empty;
    public DateTime OccurredAtUtc { get; init; }
}
