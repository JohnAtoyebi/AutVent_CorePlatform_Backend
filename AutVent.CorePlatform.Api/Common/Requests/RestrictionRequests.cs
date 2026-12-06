namespace AutVent.CorePlatform.Api.Common.Requests;

/// <summary>Suspending a whole workspace: nobody in it can use it until it lifts.</summary>
public sealed class SuspendBusinessRequest
{
    /// <summary>Why, shown to the owner (not to staff).</summary>
    public string? Reason { get; init; }

    /// <summary>When it lifts by itself (UTC); null means until an admin lifts it.</summary>
    public DateTime? Until { get; init; }
}

/// <summary>Restricting one or more people in a workspace.</summary>
public sealed class RestrictStaffRequest
{
    public IReadOnlyList<long> StaffIds { get; init; } = [];

    /// <summary>ViewOnly (can look, can't change) or Blocked (can't open the workspace).</summary>
    public string Mode { get; init; } = string.Empty;

    /// <summary>Why, shown to the person and the owner.</summary>
    public string? Reason { get; init; }

    /// <summary>When it lifts by itself (UTC); null means until an admin lifts it.</summary>
    public DateTime? Until { get; init; }
}
