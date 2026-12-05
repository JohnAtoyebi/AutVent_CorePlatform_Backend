namespace AutVent.CorePlatform.Api.Common.Responses;

/// <summary>What happened on the platform over the last day and week.</summary>
public sealed class ActivitySummaryResponse
{
    public ActivityWindowResponse Last24Hours { get; init; } = new();
    public ActivityWindowResponse Last7Days { get; init; } = new();

    /// <summary>Event notices and announcement emails waiting for their send time.</summary>
    public int ScheduledEmails { get; init; }

    /// <summary>The next scheduled send, if any.</summary>
    public DateTime? NextScheduledAtUtc { get; init; }

    /// <summary>Organization emails accepted but not yet handed to the provider (held in memory).</summary>
    public int QueuedEmails { get; init; }

    public DateTime? LastEmailSentAtUtc { get; init; }
    public DateTime? LastEmailFailedAtUtc { get; init; }

    /// <summary>The kinds that failed most in the last 7 days.</summary>
    public IReadOnlyCollection<EmailKindCountResponse> TopFailures { get; init; } = [];
}

public sealed class ActivityWindowResponse
{
    public int AccountsCreated { get; init; }
    public int AccountsVerified { get; init; }
    public int WorkspacesCreated { get; init; }
    public int EmailsSent { get; init; }
    public int EmailsFailed { get; init; }
    public int EmailsSkipped { get; init; }
    public int SignIns { get; init; }
}

public sealed class EmailKindCountResponse
{
    public string Kind { get; init; } = string.Empty;
    public int Count { get; init; }
}

public sealed class EmailDeliveryResponse
{
    public long Id { get; init; }
    public string Kind { get; init; } = string.Empty;
    public string ToEmail { get; init; } = string.Empty;
    public string? DeliveredTo { get; init; }
    public string Subject { get; init; } = string.Empty;
    public long? BusinessId { get; init; }
    public string? BusinessName { get; init; }
    public string Status { get; init; } = string.Empty;
    public string? Error { get; init; }
    public string? ProviderMessageId { get; init; }
    public DateTime AttemptedAtUtc { get; init; }
}

public sealed class EmailDeliveryPageResponse
{
    public int PageNumber { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
    public IReadOnlyCollection<EmailDeliveryResponse> Items { get; init; } = [];

    /// <summary>Every kind seen so far, for the filter.</summary>
    public IReadOnlyCollection<string> Kinds { get; init; } = [];
}

/// <summary>An email that will go out later, set by a workspace or by the platform's own schedule.</summary>
public sealed class ScheduledEmailResponse
{
    /// <summary>"event-notice", "announcement" or "event-reminder".</summary>
    public string Kind { get; init; } = string.Empty;

    /// <summary>True for reminders the platform sends on its own; false when someone picked the time.</summary>
    public bool Automatic { get; init; }

    public long RecordId { get; init; }
    public string Title { get; init; } = string.Empty;
    public long BusinessId { get; init; }
    public string BusinessName { get; init; } = string.Empty;
    public DateTime SendAtUtc { get; init; }

    /// <summary>For events: when it starts.</summary>
    public DateTime? EventStartsAtUtc { get; init; }

    /// <summary>A send time already passed that the scheduler hasn't picked up: worth a look.</summary>
    public bool Overdue { get; init; }

    /// <summary>Why it may not go out, e.g. the workspace is suspended.</summary>
    public string? Warning { get; init; }
}

public sealed class NewAccountResponse
{
    public long UserId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string EmailAddress { get; init; } = string.Empty;
    public string? PhoneNumber { get; init; }
    public DateTime CreatedAtUtc { get; init; }

    /// <summary>"Unverified", "Active" or "Suspended".</summary>
    public string State { get; init; } = string.Empty;

    public IReadOnlyCollection<AccountWorkspaceResponse> Workspaces { get; init; } = [];
    public DateTime? LastSignInAtUtc { get; init; }

    /// <summary>The last email sent to this address, to see whether their code arrived.</summary>
    public AccountLastEmailResponse? LastEmail { get; init; }
}

public sealed class AccountWorkspaceResponse
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string OrganizationType { get; init; } = string.Empty;
}

public sealed class AccountLastEmailResponse
{
    public string Kind { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string? Error { get; init; }
    public DateTime AttemptedAtUtc { get; init; }
}

public sealed class ActivityEventResponse
{
    public long Id { get; init; }
    public string Action { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string EntityType { get; init; } = string.Empty;
    public long? EntityId { get; init; }
    public long UserId { get; init; }
    public string? UserName { get; init; }
    public string? UserEmail { get; init; }
    public long? BusinessId { get; init; }
    public string? BusinessName { get; init; }
    public DateTime TimestampUtc { get; init; }
}
