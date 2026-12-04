namespace AutVent.CorePlatform.Api.Common.Responses;

/// <summary>Platform growth series for the admin overview.</summary>
public sealed class GrowthAnalyticsDashboardResponse
{
    public DateTime FromDate { get; init; }
    public DateTime ToDate { get; init; }
    public long NewBusinessesInPeriod { get; init; }
    public long NewUsersInPeriod { get; init; }
    public long WaitlistJoinsInPeriod { get; init; }
    public long OpenSupportRequests { get; init; }
    public List<GrowthDayPoint> Days { get; init; } = [];
    public List<OrgTypeCountPoint> BusinessesByOrganizationType { get; init; } = [];
}

public sealed class GrowthDayPoint
{
    public DateOnly Date { get; init; }
    public long NewBusinesses { get; init; }
    public long NewUsers { get; init; }
    public long WaitlistJoins { get; init; }
}

public sealed class OrgTypeCountPoint
{
    public string OrganizationType { get; init; } = string.Empty;
    public long Count { get; init; }
}
