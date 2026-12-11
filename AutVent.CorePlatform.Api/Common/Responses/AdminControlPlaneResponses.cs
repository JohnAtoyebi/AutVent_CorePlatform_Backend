namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class AdminWorkspaceStaffResponse
{
    public long Id { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string RoleName { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public string InviteStatus { get; init; } = string.Empty;
    /// <summary>The workspace owner, who can't be restricted on their own (restrict the workspace instead).</summary>
    public bool IsOwner { get; init; }
    /// <summary>ViewOnly or Blocked when AutVent has restricted this person; null otherwise.</summary>
    public string? RestrictionMode { get; init; }
    public string? RestrictionReason { get; init; }
    public DateTime? RestrictedUntil { get; init; }
}

public sealed class AdminOperatorResponse
{
    public long Id { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string EmailAddress { get; init; } = string.Empty;
    public string PhoneNumber { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public DateTime CreatedAt { get; init; }
    public long? RoleId { get; init; }
    public string RoleName { get; init; } = string.Empty;
    public IReadOnlyList<string> Permissions { get; init; } = [];
    public string? TemporaryPassword { get; init; }
}

public sealed class AdminRoleOptionResponse
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public IReadOnlyList<string> DefaultPermissions { get; init; } = [];
}

public sealed class AdminPermissionOptionResponse
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string Group { get; init; } = string.Empty;
}

public sealed class AdminOperatorAccessCatalogResponse
{
    public IReadOnlyList<AdminRoleOptionResponse> Roles { get; init; } = [];
    public IReadOnlyList<AdminPermissionOptionResponse> Permissions { get; init; } = [];
}

public sealed class ProvisionMerchantResponse
{
    public long UserId { get; init; }
    public long BusinessId { get; init; }
    public string BusinessName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    /// <summary>Only set when Core generated the password for a new owner.</summary>
    public string? TemporaryPassword { get; init; }
}