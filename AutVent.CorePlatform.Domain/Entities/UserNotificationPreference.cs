namespace AutVent.CorePlatform.Domain.Entities;

public class UserNotificationPreference : BaseEntity
{
    public long UserId { get; set; }
    public bool EmailEnabled { get; set; } = true;
    public bool SmsEnabled { get; set; }
    public bool InAppEnabled { get; set; } = true;
    public bool LowStockEnabled { get; set; } = true;
    public bool WeeklySummaryEnabled { get; set; } = true;
    public bool OrgActivityEnabled { get; set; } = true;

    public virtual User User { get; set; } = null!;
}
