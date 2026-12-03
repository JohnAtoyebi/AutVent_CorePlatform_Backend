namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class StaffInviteDetailsResponse
{
    public string? FullName { get; init; }
    public string? EmailAddress { get; init; }
    public string? InvitedBy { get; init; }
    public string? RoleName { get; init; }
    public DateTime? ExpiresAt { get; init; }
}
