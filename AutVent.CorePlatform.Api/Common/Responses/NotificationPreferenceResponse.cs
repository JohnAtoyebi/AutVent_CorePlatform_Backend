namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class NotificationPreferenceResponse
{
    public bool EmailEnabled { get; init; }
    public bool SmsEnabled { get; init; }
    public bool InAppEnabled { get; init; }
    public bool LowStockEnabled { get; init; }
    public bool WeeklySummaryEnabled { get; init; }
    public bool OrgActivityEnabled { get; init; }
}
