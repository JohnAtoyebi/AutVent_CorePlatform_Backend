using AutVent.CorePlatform.Domain.Entities;

namespace AutVent.CorePlatform.Api.Services;

public interface IPermissionAccessService
{
    Task<Business?> ResolveBusinessAsync(long userId, CancellationToken cancellationToken = default);

    Task<bool> HasPermissionAsync(long userId, long businessId, string permissionName, CancellationToken cancellationToken = default);

    /// <summary>Module keys the user can open; null means every module (owners, or roles with no limit).</summary>
    Task<IReadOnlyCollection<string>?> GetAllowedModulesAsync(long userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<string>> GetPermissionNamesAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>"Owner" for the workspace owner, otherwise the active staff role's name; null when there is none.</summary>
    Task<string?> GetRoleNameAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores this person may use as active staff holding any of these permissions: the ones they were
    /// given, or all of the business's. Doesn't include stores they own.
    /// </summary>
    IQueryable<long> StaffStoreIds(long userId, params string[] anyOfPermissions);
}
