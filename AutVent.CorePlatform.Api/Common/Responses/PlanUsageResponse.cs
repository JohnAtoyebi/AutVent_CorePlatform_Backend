namespace AutVent.CorePlatform.Api.Common.Responses;

/// <summary>Limits are null when unlimited. Staff doesn't count the owner.</summary>
public sealed class PlanUsageResponse
{
    public string Plan { get; init; } = string.Empty;
    public string PlanName { get; init; } = string.Empty;
    public int? MaxStaff { get; init; }
    public int Staff { get; init; }
    public int? MaxPeople { get; init; }
    public int People { get; init; }
    public int? MaxVirtualAccounts { get; init; }
    public int VirtualAccounts { get; init; }
    public int? MaxRecurringDues { get; init; }
    public int RecurringDues { get; init; }
}
