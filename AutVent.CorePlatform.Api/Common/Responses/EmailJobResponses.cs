namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class EmailJobsResponse
{
    /// <summary>Everything is paused, whatever each job says.</summary>
    public EmailPauseResponse? AllPaused { get; init; }
    public IReadOnlyList<EmailJobResponse> Jobs { get; init; } = [];
}

public sealed class EmailPauseResponse
{
    public DateTime PausedAtUtc { get; init; }
    public string PausedBy { get; init; } = string.Empty;
    public string? Reason { get; init; }
}

public sealed class EmailJobResponse
{
    public string Key { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string What { get; init; } = string.Empty;
    public string When { get; init; } = string.Empty;
    public string Who { get; init; } = string.Empty;
    public string Product { get; init; } = string.Empty;
    public IReadOnlyList<string> Kinds { get; init; } = [];

    /// <summary>This job's own pause; everything may also be paused (see EmailJobsResponse.AllPaused).</summary>
    public EmailPauseResponse? Paused { get; init; }

    public int SentLast7Days { get; init; }
    public int FailedLast7Days { get; init; }
    public DateTime? LastSentAtUtc { get; init; }

    /// <summary>Emails waiting for an admin to release or discard.</summary>
    public int Held { get; init; }

    /// <summary>Emails coming up in the next 7 days (see the upcoming list; some items are several emails).</summary>
    public int ComingUp { get; init; }
}

public sealed class UpcomingEmailResponse
{
    /// <summary>What to ask the preview endpoint for, e.g. "announcement:12".</summary>
    public string Ref { get; init; } = string.Empty;
    public string Job { get; init; } = string.Empty;
    public string JobName { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public long? BusinessId { get; init; }
    public string? BusinessName { get; init; }

    /// <summary>When it should go. The schedulers run every few minutes, so a time now or past means the next run.</summary>
    public DateTime SendAtUtc { get; init; }
    public bool Overdue { get; init; }

    /// <summary>How many emails, when known without building them (open the preview for the full list).</summary>
    public int? Recipients { get; init; }

    /// <summary>One line on who and what, e.g. "Ada Obi owes ₦7,500 (3 periods)".</summary>
    public string? Detail { get; init; }

    /// <summary>Why it may not go out, e.g. the workspace turned these emails off.</summary>
    public string? Warning { get; init; }

    /// <summary>Its job (or everything) is paused, so it will be held instead of sent.</summary>
    public bool WillBeHeld { get; init; }

    /// <summary>A send time someone picked, which an admin can cancel (the announcement or event stays).</summary>
    public bool CanCancel { get; init; }
}

public sealed class EmailPreviewResponse
{
    /// <summary>Every email it would send right now.</summary>
    public IReadOnlyList<EmailPreviewRecipient> Recipients { get; init; } = [];
    public int Total { get; init; }

    /// <summary>Only the first emails are listed.</summary>
    public bool Truncated { get; init; }

    /// <summary>The email shown, as the recipient would see it (null when the template couldn't be loaded).</summary>
    public int Shown { get; init; }
    public string? Subject { get; init; }
    public string? ToEmail { get; init; }
    public string? Html { get; init; }

    /// <summary>The values filled into the template, for when the HTML isn't available.</summary>
    public IReadOnlyDictionary<string, string> Variables { get; init; } = new Dictionary<string, string>();

    /// <summary>E.g. "Built from today's data: the numbers may change by Monday."</summary>
    public string? Note { get; init; }
}

public sealed class EmailPreviewRecipient
{
    public string ToEmail { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
}

public sealed class HeldEmailResponse
{
    public long Id { get; init; }
    public string Job { get; init; } = string.Empty;
    public string JobName { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public string ToEmail { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public long? BusinessId { get; init; }
    public string? BusinessName { get; init; }
    public DateTime HeldAtUtc { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTime? DecidedAtUtc { get; init; }
    public string? DecidedBy { get; init; }
}

public sealed class HeldEmailPageResponse
{
    public IReadOnlyList<HeldEmailResponse> Items { get; init; } = [];
    public int TotalCount { get; init; }
    public int PageNumber { get; init; }
    public int PageSize { get; init; }
    public int TotalPages { get; init; }

    /// <summary>Still waiting, per job.</summary>
    public IReadOnlyDictionary<string, int> HeldByJob { get; init; } = new Dictionary<string, int>();
}

public sealed class HeldEmailDecisionResponse
{
    public int Count { get; init; }
}
