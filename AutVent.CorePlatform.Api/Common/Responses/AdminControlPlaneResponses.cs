namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class AdminWorkspaceStaffResponse
{
    public long Id { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string RoleName { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public string InviteStatus { get; init; } = string.Empty;
}

public sealed class AdminOperatorResponse
{
    public long Id { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string EmailAddress { get; init; } = string.Empty;
    public string PhoneNumber { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed class ProvisionMerchantResponse
{
    public long UserId { get; init; }
    public long BusinessId { get; init; }
    public string BusinessName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
}