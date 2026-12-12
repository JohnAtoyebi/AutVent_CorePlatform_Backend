namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class UserOverviewResponse
{
    public long TotalUsers { get; init; }
    public long ActiveUsers { get; init; }
    public long SuspendedUsers { get; init; }
    /// <summary>Signed up but haven't verified their email yet.</summary>
    public long UnverifiedUsers { get; init; }
    /// <summary>People on workspaces' people lists without an AutVent login (e.g. joined with a "people list only" link).</summary>
    public long MembersWithoutLogin { get; init; }
}
