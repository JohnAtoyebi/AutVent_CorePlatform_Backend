using System.ComponentModel.DataAnnotations;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class CreateStaffRequest
{
    [Required]
    [MaxLength(200)]
    public string FullName { get; init; } = string.Empty;

    [Required]
    [EmailAddress]
    [MaxLength(200)]
    public string EmailAddress { get; init; } = string.Empty;

    [MaxLength(20)]
    public string? PhoneNumber { get; init; }

    [Required]
    public long RoleId { get; init; }

    [MaxLength(500)]
    public string? Notes { get; init; }

    public bool HasAccessToAllStores { get; init; } = false;

    public List<long>? StoreIds { get; init; }

    /// <summary>Their position, e.g. "Finance Manager".</summary>
    [MaxLength(120)]
    public string? JobTitle { get; init; }

    /// <summary>A department (OrgUnit of kind Department) in this workspace.</summary>
    public long? DepartmentId { get; init; }

    /// <summary>The staff member they report to.</summary>
    public long? ManagerId { get; init; }
}

public sealed class UpdateStaffRequest
{
    [MaxLength(200)]
    public string? FullName { get; init; }

    [EmailAddress]
    [MaxLength(200)]
    public string? EmailAddress { get; init; }

    [MaxLength(20)]
    public string? PhoneNumber { get; init; }

    public long? RoleId { get; init; }

    [MaxLength(500)]
    public string? Notes { get; init; }

    public bool? HasAccessToAllStores { get; init; }

    public List<long>? StoreIds { get; init; }

    /// <summary>Leave out to keep; an empty string clears it.</summary>
    [MaxLength(120)]
    public string? JobTitle { get; init; }

    /// <summary>Leave out to keep; 0 takes them out of their department.</summary>
    public long? DepartmentId { get; init; }

    /// <summary>Leave out to keep; 0 means they report to no one.</summary>
    public long? ManagerId { get; init; }
}

public sealed class UpdateRolePermissionsRequest
{
    /// <summary>
    /// The full list of permission IDs to assign to this role.
    /// Existing permissions not in this list will be removed.
    /// </summary>
    [Required]
    public List<long> PermissionIds { get; init; } = [];
}

public sealed class CreateRoleRequest
{
    [Required]
    [MaxLength(60)]
    public string Name { get; init; } = string.Empty;

    [MaxLength(300)]
    public string? Description { get; init; }

    /// <summary>Permissions the role starts with. Empty is fine; add them later.</summary>
    public List<long>? PermissionIds { get; init; }

    /// <summary>Modules the role can open. Leave out to start with none; the owner turns them on.</summary>
    public UpdateRoleModulesRequest? Modules { get; init; }
}

public sealed class UpdateRoleModulesRequest
{
    /// <summary>True: every module the workspace has on, including ones added later.</summary>
    public bool AllModules { get; init; }

    /// <summary>Module keys the role can open when AllModules is false.</summary>
    public List<string> Modules { get; init; } = [];
}

public sealed class UpdateRoleRequest
{
    [Required]
    [MaxLength(60)]
    public string Name { get; init; } = string.Empty;

    [MaxLength(300)]
    public string? Description { get; init; }
}

public sealed class SetStaffRestrictionsRequest
{
    /// <summary>Every permission to take away from this person. Anything not listed is given back.</summary>
    [Required]
    public List<long> PermissionIds { get; init; } = [];
}
