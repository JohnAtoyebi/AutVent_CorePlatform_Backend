namespace AutVent.CorePlatform.Api.Common.Responses;

/// <summary>What AutVent has restricted for the signed-in person, so the app can explain it.</summary>
public sealed class MyRestrictionResponse
{
    public long? BusinessId { get; init; }
    public string? BusinessName { get; init; }
    public bool IsOwner { get; init; }
    /// <summary>Who to ask when you aren't the owner.</summary>
    public string? OwnerName { get; init; }
    public WorkspaceRestrictionResponse? Workspace { get; init; }
    public MemberRestrictionResponse? Member { get; init; }
    /// <summary>Owner only: AutVent messages they haven't read yet.</summary>
    public int ChatUnread { get; init; }
}

public sealed class WorkspaceRestrictionResponse
{
    /// <summary>Suspended (nobody can use it) or ViewOnly (locked by AutVent).</summary>
    public string State { get; init; } = string.Empty;
    /// <summary>Only sent to the owner.</summary>
    public string? Reason { get; init; }
    public DateTime? Until { get; init; }
}

public sealed class MemberRestrictionResponse
{
    /// <summary>ViewOnly or Blocked.</summary>
    public string Mode { get; init; } = string.Empty;
    public string? Reason { get; init; }
    public DateTime? Until { get; init; }
}

/// <summary>A workspace's restriction as the admin portal sees it.</summary>
public sealed class AdminWorkspaceRestrictionResponse
{
    public bool Suspended { get; init; }
    public bool Locked { get; init; }
    public string? Reason { get; init; }
    public DateTime? Until { get; init; }
}
