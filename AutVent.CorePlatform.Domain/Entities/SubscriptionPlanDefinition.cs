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
    /// <summary>Cap on people records (members, beneficiaries, volunteers) for church, NGO and association workspaces. Null = unlimited.</summary>
    public int? MaxPeople { get; set; }
    /// <summary>Cap on Paystack virtual accounts (giving, dues, donations, contributions). Null = unlimited.</summary>
    public int? MaxVirtualAccounts { get; set; }
    /// <summary>Cap on switched-on recurring dues schedules per workspace. Null = unlimited.</summary>
    public int? MaxRecurringDues { get; set; }
}
