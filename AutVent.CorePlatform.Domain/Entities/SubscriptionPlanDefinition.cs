namespace AutVent.CorePlatform.Domain.Entities;

public class SubscriptionPlanDefinition : BaseEntity
{
    /// <summary>Stable catalogue key (e.g. Starter, Growth, or a slug for custom plans).</summary>
    public string Plan { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal MonthlyPrice { get; set; }
    public decimal AnnualPrice { get; set; }
    public int? MaxStores { get; set; }
    public int? MaxStaff { get; set; }
    public int? MaxProducts { get; set; }
}
