using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>
/// Resolves which admin sections (admin.* permissions) a back-office operator can use.
/// BackOfficeAdmin is the super admin and always gets every section, so an admin can
/// never lock themselves out. Everyone else gets the permissions picked for them on
/// invite, or their role's defaults when none were picked.
/// </summary>
public interface IAdminAccessService
{
    Task<AdminAccessResponse> GetAccessAsync(long userId, CancellationToken cancellationToken = default);

    Task<bool> HasPermissionAsync(long userId, string permissionName, CancellationToken cancellationToken = default);
}

public sealed class AdminAccessService(IUnitOfWork unitOfWork) : IAdminAccessService
{
    public const string SuperAdminRoleName = "BackOfficeAdmin";
    private const string ControlPlaneGroup = "ControlPlane";

    public async Task<AdminAccessResponse> GetAccessAsync(long userId, CancellationToken cancellationToken = default)
    {
        var user = await unitOfWork.Query<User>()
            .Include(u => u.Role)
            .Where(u => u.Id == userId && !u.IsDeleted)
            .Select(u => new { u.RoleId, RoleName = u.Role != null && u.Role.BusinessId == null ? u.Role.Name : "" })
            .FirstOrDefaultAsync(cancellationToken);

        if (user is null || !user.RoleName.StartsWith("BackOffice", StringComparison.Ordinal))
        {
            return new AdminAccessResponse { RoleName = user?.RoleName ?? "", Permissions = [] };
        }

        if (user.RoleName == SuperAdminRoleName)
        {
            var all = await unitOfWork.Query<Permission>()
                .Where(p => p.Group == ControlPlaneGroup && p.IsActive && !p.IsDeleted)
                .Select(p => p.Name)
                .OrderBy(n => n)
                .ToListAsync(cancellationToken);
            return new AdminAccessResponse { RoleName = user.RoleName, IsSuperAdmin = true, Permissions = all };
        }

        var explicitPerms = await unitOfWork.Query<UserPermission>()
            .Where(up =>
                up.UserId == userId &&
                up.IsActive &&
                !up.IsDeleted &&
                up.Permission != null &&
                up.Permission.Group == ControlPlaneGroup &&
                up.Permission.IsActive &&
                !up.Permission.IsDeleted)
            .Select(up => up.Permission.Name)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(cancellationToken);

        if (explicitPerms.Count > 0 || user.RoleId is null)
        {
            return new AdminAccessResponse { RoleName = user.RoleName, Permissions = explicitPerms };
        }

        var rolePerms = await unitOfWork.Query<RolePermission>()
            .Where(rp =>
                rp.RoleId == user.RoleId &&
                rp.IsActive &&
                !rp.IsDeleted &&
                rp.Permission != null &&
                rp.Permission.Group == ControlPlaneGroup &&
                rp.Permission.IsActive &&
                !rp.Permission.IsDeleted)
            .Select(rp => rp.Permission.Name)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(cancellationToken);

        return new AdminAccessResponse { RoleName = user.RoleName, Permissions = rolePerms };
    }

    public async Task<bool> HasPermissionAsync(long userId, string permissionName, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(userId, cancellationToken);
        return access.IsSuperAdmin || access.Permissions.Contains(permissionName);
    }
}
