namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class UpdateBusinessAccessRequest
{
    /// <summary>Optional org-type override label (business, church, …). Null clears.</summary>
    public string? OrganizationTypeOverride { get; init; }

    /// <summary>inherit | trial | active | locked</summary>
    public string AccessForce { get; init; } = "inherit";

    public string? OperatorNote { get; init; }

    /// <summary>Required when locking (view-only): why, shown to the owner.</summary>
    public string? Reason { get; init; }

    /// <summary>When the lock lifts by itself (UTC); null means until an admin lifts it.</summary>
    public DateTime? Until { get; init; }
}
