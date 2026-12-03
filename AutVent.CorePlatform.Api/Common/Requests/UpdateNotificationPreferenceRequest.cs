namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class UpdateNotificationPreferenceRequest
{
    public bool EmailEnabled { get; init; } = true;
    public bool SmsEnabled { get; init; }
    public bool InAppEnabled { get; init; } = true;
    public bool LowStockEnabled { get; init; } = true;
    public bool WeeklySummaryEnabled { get; init; } = true;
    public bool OrgActivityEnabled { get; init; } = true;
}
