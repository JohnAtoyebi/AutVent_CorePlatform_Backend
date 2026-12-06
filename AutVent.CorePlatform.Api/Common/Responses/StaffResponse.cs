namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class StaffResponse
{
    /// <summary>Set by AutVent: "ViewOnly" or "Blocked"; null when unrestricted or the end date has passed.
    /// Only the workspace owner gets this list, so the reason is theirs to see.</summary>
    public string? RestrictionMode { get; init; }
    public string? RestrictionReason { get; init; }
    public DateTime? RestrictedUntil { get; init; }
    public long StaffId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string EmailAddress { get; init; } = string.Empty;
    public string? PhoneNumber { get; init; }
    public long RoleId { get; init; }
    public string RoleName { get; init; } = string.Empty;
    public bool HasAccessToAllStores { get; init; }
    public List<StaffStoreAccessResponse> StoreAccess { get; init; } = [];
    public string? Notes { get; init; }
    public string InviteStatus { get; init; } = "Pending";
    public bool IsActive { get; init; }
    public DateTime CreatedAt { get; init; }
    public string? JobTitle { get; init; }
    public long? DepartmentId { get; init; }
    public string? DepartmentName { get; init; }
    public long? ManagerId { get; init; }
    public string? ManagerName { get; init; }
    /// <summary>True when they're the head of their department.</summary>
    public bool IsDepartmentHead { get; init; }
}

public sealed class StaffStoreAccessResponse
{
    public long StoreId { get; init; }
    public string StoreName { get; init; } = string.Empty;
}

public sealed class RoleResponse
{
    public long RoleId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsDefault { get; init; }
    /// <summary>True for Owner, which every workspace shares and nobody can change.</summary>
    public bool IsSystem { get; init; }
    public int MemberCount { get; init; }
    /// <summary>Module keys this role can open; null means every module.</summary>
    public List<string>? AllowedModules { get; init; }
    public List<PermissionResponse> Permissions { get; init; } = [];
}

public sealed class RoleDetailResponse
{
    public long RoleId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsDefault { get; init; }
    public bool IsSystem { get; init; }
    /// <summary>Module keys this role can open; null means every module.</summary>
    public List<string>? AllowedModules { get; init; }
    public List<PermissionResponse> Permissions { get; init; } = [];
    public List<RoleMemberResponse> Members { get; init; } = [];
}

/// <summary>What one staff member can do: their role's permissions, less any taken away from them.</summary>
public sealed class StaffPermissionsResponse
{
    public long StaffId { get; init; }
    public long RoleId { get; init; }
    public string RoleName { get; init; } = string.Empty;
    /// <summary>The workspace owner: has everything and can't be restricted.</summary>
    public bool IsOwner { get; init; }
    /// <summary>Permissions the role gives. IsActive is false where this person is restricted.</summary>
    public List<PermissionResponse> Permissions { get; init; } = [];
    public List<long> RestrictedPermissionIds { get; init; } = [];
}

public sealed class RoleMemberResponse
{
    public long StaffId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string EmailAddress { get; init; } = string.Empty;
    public string? PhoneNumber { get; init; }
    public bool IsActive { get; init; }
}

public sealed class PermissionResponse
{
    public long PermissionId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string Group { get; init; } = string.Empty;
    public bool IsActive { get; init; }
}
