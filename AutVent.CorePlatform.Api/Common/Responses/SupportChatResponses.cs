namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class SupportMessageResponse
{
    public long Id { get; init; }
    public long BusinessId { get; init; }
    public bool FromAutVent { get; init; }
    public string SenderName { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public DateTime SentAt { get; init; }
}

public sealed class SupportThreadResponse
{
    public long BusinessId { get; init; }
    public string BusinessName { get; init; } = string.Empty;
    public string OwnerName { get; init; } = string.Empty;
    public string? OwnerEmail { get; init; }
    public int OwnerUnread { get; init; }
    public int AdminUnread { get; init; }
    public IReadOnlyList<SupportMessageResponse> Messages { get; init; } = [];
}

public sealed class SupportConversationSummaryResponse
{
    public long BusinessId { get; init; }
    public string BusinessName { get; init; } = string.Empty;
    public string OwnerName { get; init; } = string.Empty;
    public DateTime? LastMessageAt { get; init; }
    public string? LastMessagePreview { get; init; }
    public bool LastFromAutVent { get; init; }
    public int AdminUnread { get; init; }
}

public sealed class RealtimeTicketResponse
{
    public string Token { get; init; } = string.Empty;
    public DateTime ExpiresAt { get; init; }
}
