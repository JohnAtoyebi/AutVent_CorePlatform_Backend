using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

// Workspace roles.
//
// Every workspace has the fixed system Owner role plus roles of its own (Role.BusinessId set).
// A new workspace starts with one of its own: "Staff", with a few view-only permissions.
// The owner can rename it, change what it allows, add more roles and delete roles nobody holds.
// Changing a role never reaches another workspace, and back-office roles are never shown.
public sealed partial class StaffService
{
    private const string OwnerRoleName = "Owner";
    private const string StaffRoleName = "Staff";
    private const string ControlPlanePermissionGroup = "ControlPlane";

    /// <summary>Permissions only the owner has; no workspace role can be given them.</summary>
    private static readonly string[] OwnerOnlyPermissions = ["staff.transfer_ownership"];

    /// <summary>What the starter Staff role can do: look, not change.</summary>
    private static readonly string[] StarterStaffPermissions =
    [
        "dashboard.view",
        "org.view",
        "inventory.view",
        "pos.access",
        "pos.sales_history",
    ];

    /// <summary>Stock and till permissions only mean something to store businesses.</summary>
    private static readonly string[] StorePermissionPrefixes = ["inventory.", "pos."];

    /// <summary>The starter Staff role's permissions for this kind of workspace: no stock or till access outside store businesses.</summary>
    private static string[] StarterStaffPermissionsFor(OrganizationType type) =>
        type == OrganizationType.Business
            ? StarterStaffPermissions
            : StarterStaffPermissions
                .Where(name => !StorePermissionPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
                .ToArray();

    public async Task<ApiResponse<IReadOnlyCollection<RoleResponse>>> GetRolesAsync(long userId, CancellationToken cancellationToken = default)
    {
        var business = await MemberBusinessAsync(userId, cancellationToken);
        if (business is null) return NoWorkspace<IReadOnlyCollection<RoleResponse>>();

        await EnsureWorkspaceRolesAsync(business, cancellationToken);

        var roles = await WorkspaceRolesQuery(business.Id)
            .Include(x => x.RolePermissions).ThenInclude(x => x.Permission)
            .ToListAsync(cancellationToken);
        var assignable = await AssignablePermissionsAsync(cancellationToken);

        var counts = await unitOfWork.Query<Staff>()
            .Where(s => s.BusinessId == business.Id && !s.IsDeleted)
            .GroupBy(s => s.RoleId)
            .Select(g => new { RoleId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RoleId, x => x.Count, cancellationToken);

        var result = roles
            .OrderBy(r => r.BusinessId == null ? 0 : 1)
            .ThenBy(r => r.Id)
            .Select(r => new RoleResponse
            {
                RoleId = r.Id,
                Name = r.Name,
                Description = r.Description,
                IsDefault = r.IsDefault,
                IsSystem = r.BusinessId == null,
                MemberCount = counts.GetValueOrDefault(r.Id),
                AllowedModules = AllowedModulesOf(r),
                Permissions = MapRolePermissions(r, assignable)
            })
            .ToList();

        return ApiResponse<IReadOnlyCollection<RoleResponse>>.Ok(result);
    }

    public async Task<ApiResponse<IReadOnlyCollection<PermissionResponse>>> GetAssignablePermissionsAsync(
        long userId, CancellationToken cancellationToken = default)
    {
        var business = await MemberBusinessAsync(userId, cancellationToken);
        if (business is null) return NoWorkspace<IReadOnlyCollection<PermissionResponse>>();

        var permissions = await AssignablePermissionsAsync(cancellationToken);
        return ApiResponse<IReadOnlyCollection<PermissionResponse>>.Ok(permissions
            .Select(p => new PermissionResponse
            {
                PermissionId = p.Id,
                Name = p.Name,
                Description = p.Description,
                Group = p.Group,
                IsActive = true
            })
            .ToList());
    }

    public async Task<ApiResponse<RoleDetailResponse>> GetRoleByIdAsync(long roleId, long userId, CancellationToken cancellationToken = default)
    {
        var business = await MemberBusinessAsync(userId, cancellationToken);
        if (business is null) return NoWorkspace<RoleDetailResponse>();

        await EnsureWorkspaceRolesAsync(business, cancellationToken);

        var role = await WorkspaceRolesQuery(business.Id)
            .FirstOrDefaultAsync(x => x.Id == roleId, cancellationToken);
        if (role is null) return RoleNotFound<RoleDetailResponse>(nameof(roleId));

        if (role.BusinessId is null && role.Name == OwnerRoleName)
        {
            var withUser = await unitOfWork.Query<Business>()
                .Include(x => x.User)
                .FirstAsync(x => x.Id == business.Id, cancellationToken);
            await EnsureOwnerStaffAsync(withUser, cancellationToken);
        }

        return ApiResponse<RoleDetailResponse>.Ok(await RoleDetailAsync(role.Id, business.Id, cancellationToken));
    }

    public async Task<ApiResponse<RoleDetailResponse>> CreateRoleAsync(
        CreateRoleRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var business = await OwnedWorkspaceAsync(userId, cancellationToken);
        if (business is null) return OwnerOnly<RoleDetailResponse>();

        await EnsureWorkspaceRolesAsync(business, cancellationToken);

        var name = request.Name.Trim();
        var nameProblem = await CheckRoleNameAsync(name, business.Id, null, cancellationToken);
        if (nameProblem is not null) return nameProblem.As<RoleDetailResponse>();

        var permissionIds = request.PermissionIds ?? [];
        var permissionProblem = await CheckPermissionIdsAsync(permissionIds, cancellationToken, business.OrganizationType);
        if (permissionProblem is not null) return permissionProblem.As<RoleDetailResponse>();

        var now = DateTime.UtcNow;
        var role = new Role
        {
            BusinessId = business.Id,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            IsDefault = false,
            // A new role opens nothing until the owner picks its modules.
            AllowedModulesJson = request.Modules is null ? "[]" : ModulesJsonFor(request.Modules),
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };
        await unitOfWork.CreateAsync(role, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await GrantAsync(role.Id, permissionIds.Distinct(), now, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.RoleCreated,
            nameof(Role),
            $"Role '{role.Name}' created with {permissionIds.Distinct().Count()} permissions.",
            businessId: business.Id,
            entityId: role.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<RoleDetailResponse>.Created(await RoleDetailAsync(role.Id, business.Id, cancellationToken), "Role created");
    }

    public async Task<ApiResponse<RoleDetailResponse>> UpdateRoleAsync(
        long roleId, UpdateRoleRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var business = await OwnedWorkspaceAsync(userId, cancellationToken);
        if (business is null) return OwnerOnly<RoleDetailResponse>();

        var role = await OwnRoleAsync(roleId, business.Id, cancellationToken);
        if (role is null) return SystemRoleOrMissing<RoleDetailResponse>(roleId, business.Id, cancellationToken);

        var name = request.Name.Trim();
        var nameProblem = await CheckRoleNameAsync(name, business.Id, role.Id, cancellationToken);
        if (nameProblem is not null) return nameProblem.As<RoleDetailResponse>();

        var oldName = role.Name;
        role.Name = name;
        role.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        role.DateUpdated = DateTime.UtcNow;
        role.UpdatedBy = SystemActor;
        unitOfWork.Update(role);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.RoleUpdated,
            nameof(Role),
            oldName == role.Name ? $"Role '{role.Name}' details updated." : $"Role '{oldName}' renamed to '{role.Name}'.",
            businessId: business.Id,
            entityId: role.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<RoleDetailResponse>.Ok(await RoleDetailAsync(role.Id, business.Id, cancellationToken), "Role updated");
    }

    public async Task<ApiResponse<RoleDetailResponse>> UpdateRoleModulesAsync(
        long roleId, UpdateRoleModulesRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var business = await OwnedWorkspaceAsync(userId, cancellationToken);
        if (business is null) return OwnerOnly<RoleDetailResponse>();

        var role = await OwnRoleAsync(roleId, business.Id, cancellationToken);
        if (role is null) return SystemRoleOrMissing<RoleDetailResponse>(roleId, business.Id, cancellationToken);

        role.AllowedModulesJson = ModulesJsonFor(request);
        role.DateUpdated = DateTime.UtcNow;
        role.UpdatedBy = SystemActor;
        unitOfWork.Update(role);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var count = request.AllModules ? "every module" : $"{AllowedModulesOf(role)!.Count} modules";
        await auditLogService.LogAsync(
            userId,
            AuditAction.RoleUpdated,
            nameof(Role),
            $"Role '{role.Name}' can now open {count}.",
            businessId: business.Id,
            entityId: role.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<RoleDetailResponse>.Ok(await RoleDetailAsync(role.Id, business.Id, cancellationToken), "Role modules updated");
    }

    /// <summary>Null when the role can open every module (Owner included).</summary>
    private static List<string>? AllowedModulesOf(Role role) =>
        role.BusinessId == null ? null : BusinessModulesJson.Deserialize(role.AllowedModulesJson)?.ToList();

    private static string? ModulesJsonFor(UpdateRoleModulesRequest request) =>
        request.AllModules ? null : BusinessModulesJson.Serialize(request.Modules.Select(m => m.ToLowerInvariant()));

    public async Task<ApiResponse<bool>> DeleteRoleAsync(long roleId, long userId, CancellationToken cancellationToken = default)
    {
        var business = await OwnedWorkspaceAsync(userId, cancellationToken);
        if (business is null) return OwnerOnly<bool>();

        var role = await OwnRoleAsync(roleId, business.Id, cancellationToken);
        if (role is null) return SystemRoleOrMissing<bool>(roleId, business.Id, cancellationToken);

        var holders = await unitOfWork.Query<Staff>()
            .CountAsync(s => s.RoleId == role.Id && s.BusinessId == business.Id && !s.IsDeleted, cancellationToken);
        if (holders > 0)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status409Conflict,
                $"{holders} {(holders == 1 ? "person has" : "people have")} this role. Give them another role first.",
                [new ApiError("RoleInUse", "Role still has staff assigned", nameof(roleId))]);
        }

        var ownRoles = await unitOfWork.Query<Role>()
            .CountAsync(r => r.BusinessId == business.Id && !r.IsDeleted, cancellationToken);
        if (ownRoles <= 1)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status409Conflict,
                "Keep at least one role besides Owner, so there's something to give new people.",
                [new ApiError("LastRole", "A workspace needs at least one role of its own", nameof(roleId))]);
        }

        var now = DateTime.UtcNow;
        role.IsDeleted = true;
        role.IsActive = false;
        role.DateUpdated = now;
        role.UpdatedBy = SystemActor;
        unitOfWork.Update(role);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.RoleDeleted,
            nameof(Role),
            $"Role '{role.Name}' deleted.",
            businessId: business.Id,
            entityId: role.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<bool>.Ok(true, "Role deleted");
    }

    public async Task<ApiResponse<RoleDetailResponse>> ToggleRolePermissionAsync(long roleId, long permissionId, bool isActive, long userId, CancellationToken cancellationToken = default)
    {
        var business = await OwnedWorkspaceAsync(userId, cancellationToken);
        if (business is null) return OwnerOnly<RoleDetailResponse>();

        var role = await OwnRoleAsync(roleId, business.Id, cancellationToken);
        if (role is null) return SystemRoleOrMissing<RoleDetailResponse>(roleId, business.Id, cancellationToken);

        var permissionProblem = await CheckPermissionIdsAsync([permissionId], cancellationToken, isActive ? business.OrganizationType : null);
        if (permissionProblem is not null) return permissionProblem.As<RoleDetailResponse>();

        var now = DateTime.UtcNow;
        var rolePermission = await unitOfWork.Query<RolePermission>()
            .FirstOrDefaultAsync(x => x.RoleId == roleId && x.PermissionId == permissionId && !x.IsDeleted, cancellationToken);

        if (rolePermission is null)
        {
            if (isActive) await GrantAsync(role.Id, [permissionId], now, cancellationToken);
        }
        else
        {
            rolePermission.IsActive = isActive;
            rolePermission.DateUpdated = now;
            rolePermission.UpdatedBy = SystemActor;
            unitOfWork.Update(rolePermission);
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ApiResponse<RoleDetailResponse>.Ok(await RoleDetailAsync(role.Id, business.Id, cancellationToken));
    }

    public async Task<ApiResponse<RoleDetailResponse>> UpdateRolePermissionsAsync(
        long roleId, UpdateRolePermissionsRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var business = await OwnedWorkspaceAsync(userId, cancellationToken);
        if (business is null) return OwnerOnly<RoleDetailResponse>();

        var role = await OwnRoleAsync(roleId, business.Id, cancellationToken);
        if (role is null) return SystemRoleOrMissing<RoleDetailResponse>(roleId, business.Id, cancellationToken);

        var wanted = request.PermissionIds.Distinct().ToList();
        var permissionProblem = await CheckPermissionIdsAsync(wanted, cancellationToken, business.OrganizationType);
        if (permissionProblem is not null) return permissionProblem.As<RoleDetailResponse>();

        var existing = await unitOfWork.Query<RolePermission>()
            .Where(x => x.RoleId == role.Id)
            .ToListAsync(cancellationToken);
        unitOfWork.DeleteRange(existing);

        var now = DateTime.UtcNow;
        await GrantAsync(role.Id, wanted, now, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.RoleUpdated,
            nameof(Role),
            $"Permissions for role '{role.Name}' changed ({wanted.Count} allowed).",
            businessId: business.Id,
            entityId: role.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<RoleDetailResponse>.Ok(await RoleDetailAsync(role.Id, business.Id, cancellationToken), "Role permissions updated successfully");
    }

    public async Task<ApiResponse<StaffPermissionsResponse>> GetStaffPermissionsAsync(
        long staffId, long userId, CancellationToken cancellationToken = default)
    {
        var business = await MemberBusinessAsync(userId, cancellationToken);
        if (business is null) return NoWorkspace<StaffPermissionsResponse>();

        var staff = await unitOfWork.Query<Staff>()
            .Include(s => s.Role)
            .FirstOrDefaultAsync(s => s.Id == staffId && s.BusinessId == business.Id && !s.IsDeleted, cancellationToken);
        if (staff is null) return StaffMissing<StaffPermissionsResponse>();

        return ApiResponse<StaffPermissionsResponse>.Ok(await StaffPermissionsAsync(staff, business, cancellationToken));
    }

    public async Task<ApiResponse<StaffPermissionsResponse>> SetStaffRestrictionsAsync(
        long staffId, SetStaffRestrictionsRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var business = await OwnedWorkspaceAsync(userId, cancellationToken);
        if (business is null) return OwnerOnly<StaffPermissionsResponse>();

        var staff = await unitOfWork.Query<Staff>()
            .Include(s => s.Role)
            .FirstOrDefaultAsync(s => s.Id == staffId && s.BusinessId == business.Id && !s.IsDeleted, cancellationToken);
        if (staff is null) return StaffMissing<StaffPermissionsResponse>();

        if (IsOwnerStaff(staff, business))
        {
            return ApiResponse<StaffPermissionsResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "The owner always has every permission.",
                [new ApiError("OwnerNotRestrictable", "The workspace owner can't be restricted", nameof(staffId))]);
        }

        var wanted = request.PermissionIds.Distinct().ToList();
        var permissionProblem = await CheckPermissionIdsAsync(wanted, cancellationToken);
        if (permissionProblem is not null) return permissionProblem.As<StaffPermissionsResponse>();

        var existing = await unitOfWork.Query<StaffPermissionRestriction>()
            .Where(r => r.StaffId == staff.Id)
            .ToListAsync(cancellationToken);
        unitOfWork.DeleteRange(existing);

        var now = DateTime.UtcNow;
        var rows = wanted.Select(pid => new StaffPermissionRestriction
        {
            StaffId = staff.Id,
            PermissionId = pid,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        }).ToList();
        if (rows.Count > 0) await unitOfWork.CreateRangeAsync(rows, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.StaffPermissionsRestricted,
            nameof(Staff),
            wanted.Count == 0
                ? $"All {staff.Role.Name} permissions given back to '{staff.FullName}'."
                : $"'{staff.FullName}' restricted from {wanted.Count} {staff.Role.Name} permission(s).",
            businessId: business.Id,
            entityId: staff.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<StaffPermissionsResponse>.Ok(await StaffPermissionsAsync(staff, business, cancellationToken), "Permissions updated");
    }

    private async Task<StaffPermissionsResponse> StaffPermissionsAsync(Staff staff, Business business, CancellationToken cancellationToken)
    {
        var assignable = await AssignablePermissionsAsync(cancellationToken);
        var role = await unitOfWork.Query<Role>()
            .Include(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .FirstAsync(r => r.Id == staff.RoleId, cancellationToken);
        var restricted = await unitOfWork.Query<StaffPermissionRestriction>()
            .Where(r => r.StaffId == staff.Id && !r.IsDeleted)
            .Select(r => r.PermissionId)
            .ToListAsync(cancellationToken);
        var isOwner = IsOwnerStaff(staff, business);

        var permissions = MapRolePermissions(role, assignable)
            .Where(p => p.IsActive)
            .Select(p => new PermissionResponse
            {
                PermissionId = p.PermissionId,
                Name = p.Name,
                Description = p.Description,
                Group = p.Group,
                IsActive = isOwner || !restricted.Contains(p.PermissionId)
            })
            .ToList();

        return new StaffPermissionsResponse
        {
            StaffId = staff.Id,
            RoleId = role.Id,
            RoleName = role.Name,
            IsOwner = isOwner,
            Permissions = permissions,
            RestrictedPermissionIds = isOwner ? [] : restricted
        };
    }

    private static bool IsOwnerStaff(Staff staff, Business business) =>
        staff.UserId == business.UserId || (staff.Role.BusinessId == null && staff.Role.Name == OwnerRoleName);

    private static ApiResponse<T> StaffMissing<T>() => ApiResponse<T>.Failed(
        StatusCodes.Status404NotFound,
        "Staff member not found",
        [new ApiError("StaffNotFound", "No staff member found for this id", "id")]);

    /// <summary>
    /// Gives a workspace its own roles the first time they're needed. Workspaces made before
    /// roles belonged to workspaces had people on the shared Admin, Staff and Viewer roles:
    /// each of those in use is copied into the workspace with its permissions, and its
    /// people move onto the copy, so nobody gains or loses access.
    /// </summary>
    private async Task EnsureWorkspaceRolesAsync(Business business, CancellationToken cancellationToken)
    {
        // Deleted roles count: a workspace that removed its starter role keeps its choice.
        var hasOwn = await unitOfWork.Query<Role>()
            .AnyAsync(r => r.BusinessId == business.Id && r.Name != JoinLinkService.MemberRoleName, cancellationToken);
        if (hasOwn) return;

        var now = DateTime.UtcNow;
        var legacyStaff = await unitOfWork.Query<Staff>()
            .Include(s => s.Role).ThenInclude(r => r.RolePermissions)
            .Where(s => s.BusinessId == business.Id && !s.IsDeleted
                        && s.Role.BusinessId == null
                        && s.Role.Name != OwnerRoleName
                        && !s.Role.Name.StartsWith("BackOffice"))
            .ToListAsync(cancellationToken);

        var copies = new Dictionary<long, Role>();
        foreach (var group in legacyStaff.GroupBy(s => s.RoleId))
        {
            var shared = group.First().Role;
            var copy = new Role
            {
                BusinessId = business.Id,
                Name = shared.Name,
                Description = shared.Description,
                IsDefault = shared.Name == StaffRoleName,
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = now
            };
            await unitOfWork.CreateAsync(copy, cancellationToken);
            copies[shared.Id] = copy;
        }

        Role? starter = null;
        if (!copies.Values.Any(r => r.Name == StaffRoleName))
        {
            starter = new Role
            {
                BusinessId = business.Id,
                Name = StaffRoleName,
                Description = "Can see the workspace and its records, but can't change them.",
                IsDefault = true,
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = now
            };
            await unitOfWork.CreateAsync(starter, cancellationToken);
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var assignable = (await AssignablePermissionsAsync(cancellationToken)).Select(p => p.Id).ToHashSet();
        foreach (var (sharedId, copy) in copies)
        {
            var shared = legacyStaff.First(s => s.RoleId == sharedId).Role;
            var keep = shared.RolePermissions
                .Where(rp => rp.IsActive && !rp.IsDeleted && assignable.Contains(rp.PermissionId))
                .Select(rp => rp.PermissionId);
            await GrantAsync(copy.Id, keep, now, cancellationToken);
        }

        if (starter is not null)
        {
            var starterNames = StarterStaffPermissionsFor(business.OrganizationType);
            var starterIds = await unitOfWork.Query<Permission>()
                .Where(p => starterNames.Contains(p.Name) && p.IsActive && !p.IsDeleted)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken);
            await GrantAsync(starter.Id, starterIds, now, cancellationToken);
        }

        foreach (var staff in legacyStaff)
        {
            var copy = copies[staff.RoleId];
            if (staff.UserId is long staffUserId)
            {
                var user = await unitOfWork.Query<User>()
                    .FirstOrDefaultAsync(u => u.Id == staffUserId && u.RoleId == staff.RoleId, cancellationToken);
                if (user is not null)
                {
                    user.RoleId = copy.Id;
                    user.DateUpdated = now;
                    user.UpdatedBy = SystemActor;
                    unitOfWork.Update(user);
                }
            }

            staff.RoleId = copy.Id;
            staff.DateUpdated = now;
            staff.UpdatedBy = SystemActor;
            unitOfWork.Update(staff);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>A role this workspace may give someone: one of its own, not deleted.</summary>
    private Task<Role?> AssignableRoleAsync(long roleId, long businessId, CancellationToken cancellationToken) =>
        unitOfWork.Query<Role>()
            .FirstOrDefaultAsync(r => r.Id == roleId && r.BusinessId == businessId && !r.IsDeleted && r.IsActive, cancellationToken);

    /// <summary>The system Owner role plus the workspace's own roles.</summary>
    private IQueryable<Role> WorkspaceRolesQuery(long businessId) =>
        unitOfWork.Query<Role>()
            .Where(r => !r.IsDeleted && (r.BusinessId == businessId || (r.BusinessId == null && r.Name == OwnerRoleName)));

    private Task<Role?> OwnRoleAsync(long roleId, long businessId, CancellationToken cancellationToken) =>
        unitOfWork.Query<Role>()
            .FirstOrDefaultAsync(r => r.Id == roleId && r.BusinessId == businessId && !r.IsDeleted, cancellationToken);

    private async Task<List<Permission>> AssignablePermissionsAsync(CancellationToken cancellationToken) =>
        await unitOfWork.Query<Permission>()
            .Where(p => p.IsActive && !p.IsDeleted
                        && p.Group != ControlPlanePermissionGroup
                        && !OwnerOnlyPermissions.Contains(p.Name))
            .OrderBy(p => p.Group).ThenBy(p => p.Name)
            .ToListAsync(cancellationToken);

    private async Task GrantAsync(long roleId, IEnumerable<long> permissionIds, DateTime now, CancellationToken cancellationToken)
    {
        var rows = permissionIds.Distinct().Select(pid => new RolePermission
        {
            RoleId = roleId,
            PermissionId = pid,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        }).ToList();
        if (rows.Count > 0) await unitOfWork.CreateRangeAsync(rows, cancellationToken);
    }

    private async Task<RoleDetailResponse> RoleDetailAsync(long roleId, long businessId, CancellationToken cancellationToken)
    {
        var role = await unitOfWork.Query<Role>()
            .Include(x => x.RolePermissions).ThenInclude(x => x.Permission)
            .FirstAsync(x => x.Id == roleId, cancellationToken);
        var assignable = await AssignablePermissionsAsync(cancellationToken);

        var members = await unitOfWork.Query<Staff>()
            .Where(s => s.RoleId == roleId && s.BusinessId == businessId && !s.IsDeleted)
            .OrderBy(s => s.FullName)
            .Select(s => new RoleMemberResponse
            {
                StaffId = s.Id,
                FullName = s.FullName,
                EmailAddress = s.EmailAddress,
                PhoneNumber = s.PhoneNumber,
                IsActive = s.IsActive
            })
            .ToListAsync(cancellationToken);

        return new RoleDetailResponse
        {
            RoleId = role.Id,
            Name = role.Name,
            Description = role.Description,
            IsDefault = role.IsDefault,
            IsSystem = role.BusinessId == null,
            AllowedModules = AllowedModulesOf(role),
            Permissions = MapRolePermissions(role, assignable),
            Members = members
        };
    }

    /// <summary>
    /// Owner has everything, so it's shown with every workspace permission on. Other roles show
    /// what they hold, limited to permissions a workspace can give.
    /// </summary>
    private static List<PermissionResponse> MapRolePermissions(Role role, List<Permission> assignable)
    {
        if (role.BusinessId == null && role.Name == OwnerRoleName)
        {
            return assignable.Select(p => new PermissionResponse
            {
                PermissionId = p.Id,
                Name = p.Name,
                Description = p.Description,
                Group = p.Group,
                IsActive = true
            }).ToList();
        }

        var allowed = assignable.Select(p => p.Id).ToHashSet();
        return role.RolePermissions
            .Where(rp => !rp.IsDeleted && allowed.Contains(rp.PermissionId))
            .Select(rp => new PermissionResponse
            {
                PermissionId = rp.Permission.Id,
                Name = rp.Permission.Name,
                Description = rp.Permission.Description,
                Group = rp.Permission.Group,
                IsActive = rp.IsActive
            })
            .ToList();
    }

    private async Task<ApiResponse<bool>?> CheckRoleNameAsync(string name, long businessId, long? exceptRoleId, CancellationToken cancellationToken)
    {
        if (name.Length < 2 || name.Length > 60)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status400BadRequest,
                "Give the role a name between 2 and 60 characters.",
                [new ApiError("InvalidRoleName", "Role name must be 2 to 60 characters", "name")]);
        }

        // Owner is the account that made the workspace, and back-office names belong to AutVent.
        if (name.Equals(OwnerRoleName, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("BackOffice", StringComparison.OrdinalIgnoreCase))
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status400BadRequest,
                $"'{name}' is reserved. Pick another name.",
                [new ApiError("ReservedRoleName", "This role name is reserved", "name")]);
        }

        var lower = name.ToLower();
        var taken = await unitOfWork.Query<Role>()
            .AnyAsync(r => r.BusinessId == businessId && !r.IsDeleted && r.Name.ToLower() == lower
                           && (exceptRoleId == null || r.Id != exceptRoleId), cancellationToken);
        if (taken)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status409Conflict,
                $"You already have a role called '{name}'.",
                [new ApiError("DuplicateRoleName", "A role with this name already exists in the workspace", "name")]);
        }

        return null;
    }

    /// <param name="workspaceType">
    /// When granting, the workspace's type: stock and till permissions belong to store businesses only.
    /// Left out when only taking permissions away.
    /// </param>
    private async Task<ApiResponse<bool>?> CheckPermissionIdsAsync(
        IReadOnlyCollection<long> permissionIds,
        CancellationToken cancellationToken,
        OrganizationType? workspaceType = null)
    {
        if (permissionIds.Count == 0) return null;
        var allowed = (await AssignablePermissionsAsync(cancellationToken))
            .Where(p => workspaceType is null or OrganizationType.Business ||
                        !StorePermissionPrefixes.Any(prefix => p.Name.StartsWith(prefix, StringComparison.Ordinal)))
            .Select(p => p.Id)
            .ToHashSet();
        var bad = permissionIds.Where(id => !allowed.Contains(id)).Distinct().ToList();
        if (bad.Count == 0) return null;

        return ApiResponse<bool>.Failed(
            StatusCodes.Status400BadRequest,
            "One or more permissions can't be given to a workspace role",
            bad.Select(id => new ApiError("PermissionNotAssignable", $"Permission {id} can't be given to a workspace role", "permissionIds")));
    }

    private Task<Business?> OwnedWorkspaceAsync(long userId, CancellationToken cancellationToken) =>
        unitOfWork.Query<Business>().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, cancellationToken);

    /// <summary>The workspace the user owns, or else the one they're active staff in.</summary>
    private async Task<Business?> MemberBusinessAsync(long userId, CancellationToken cancellationToken) =>
        await OwnedWorkspaceAsync(userId, cancellationToken)
        ?? await unitOfWork.Query<Staff>()
            .Where(x => x.UserId == userId && !x.IsDeleted && x.IsActive && !x.Business.IsDeleted)
            .Select(x => x.Business)
            .FirstOrDefaultAsync(cancellationToken);

    private ApiResponse<T> SystemRoleOrMissing<T>(long roleId, long businessId, CancellationToken cancellationToken)
    {
        var isOwner = unitOfWork.Query<Role>().Any(r => r.Id == roleId && r.BusinessId == null && r.Name == OwnerRoleName);
        return isOwner
            ? ApiResponse<T>.Failed(
                StatusCodes.Status403Forbidden,
                "Owner permissions cannot be modified.",
                [new ApiError("OwnerPermissionsProtected", "The Owner role has fixed permissions and cannot be changed", nameof(roleId))])
            : RoleNotFound<T>(nameof(roleId));
    }

    private static ApiResponse<T> RoleNotFound<T>(string field) => ApiResponse<T>.Failed(
        StatusCodes.Status404NotFound,
        "Role not found",
        [new ApiError("RoleNotFound", "No role found for the provided id", field)]);

    private static ApiResponse<T> NoWorkspace<T>() => ApiResponse<T>.Failed(
        StatusCodes.Status404NotFound,
        "Workspace not found",
        [new ApiError("BusinessNotFound", "This account isn't part of a workspace", null)]);

    private static ApiResponse<T> OwnerOnly<T>() => ApiResponse<T>.Failed(
        StatusCodes.Status403Forbidden,
        "Only the workspace owner can change roles",
        [new ApiError("OwnerOnly", "Only the workspace owner can manage roles", null)]);

    /// <summary>
    /// Ensures the business creator exists as an Owner staff row (backfill for older orgs).
    /// </summary>
    private async Task EnsureOwnerStaffAsync(Business business, CancellationToken cancellationToken)
    {
        var ownerRole = await unitOfWork.Query<Role>()
            .FirstOrDefaultAsync(x => x.Name == OwnerRoleName && x.BusinessId == null, cancellationToken);
        if (ownerRole is null || business.User is null) return;

        var ownerUser = business.User;
        var existing = await unitOfWork.Query<Staff>()
            .FirstOrDefaultAsync(
                x =>
                    x.BusinessId == business.Id &&
                    !x.IsDeleted &&
                    (x.UserId == ownerUser.Id ||
                     x.EmailAddress.ToLower() == ownerUser.EmailAddress.ToLower()),
                cancellationToken);

        if (existing is not null)
        {
            var changed = false;
            if (existing.RoleId != ownerRole.Id)
            {
                existing.RoleId = ownerRole.Id;
                changed = true;
            }
            if (existing.UserId != ownerUser.Id)
            {
                existing.UserId = ownerUser.Id;
                changed = true;
            }
            if (!existing.IsActive)
            {
                existing.IsActive = true;
                changed = true;
            }
            if (changed)
            {
                existing.DateUpdated = DateTime.UtcNow;
                existing.UpdatedBy = SystemActor;
                unitOfWork.Update(existing);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
            return;
        }

        await unitOfWork.CreateAsync(new Staff
        {
            FullName = ownerUser.FullName.Trim(),
            EmailAddress = ownerUser.EmailAddress.Trim().ToLowerInvariant(),
            PhoneNumber = ownerUser.PhoneNumber?.Trim(),
            BusinessId = business.Id,
            RoleId = ownerRole.Id,
            UserId = ownerUser.Id,
            HasAccessToAllStores = true,
            InviteStatus = "Accepted",
            Notes = "Business owner",
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow
        }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

internal static class RoleResponseExtensions
{
    /// <summary>The same failure, as a response of another type.</summary>
    public static ApiResponse<T> As<T>(this ApiResponse<bool> failure) =>
        ApiResponse<T>.Failed(failure.StatusCode, failure.Message, failure.Errors);
}
