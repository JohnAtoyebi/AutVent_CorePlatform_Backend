namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class UpdateBusinessAccessRequest
{
    /// <summary>Optional org-type override label (business, church, …). Null clears.</summary>
    public string? OrganizationTypeOverride { get; init; }

    /// <summary>inherit | trial | active | locked</summary>
    public string AccessForce { get; init; } = "inherit";

    public string? OperatorNote { get; init; }
}
