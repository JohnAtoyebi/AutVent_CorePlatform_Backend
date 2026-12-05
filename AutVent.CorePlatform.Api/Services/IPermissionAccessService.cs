using AutVent.CorePlatform.Domain.Entities;

namespace AutVent.CorePlatform.Api.Services;

public interface IPermissionAccessService
{
    Task<Business?> ResolveBusinessAsync(long userId, CancellationToken cancellationToken = default);

    Task<bool> HasPermissionAsync(long userId, long businessId, string permissionName, CancellationToken cancellationToken = default);

    /// <summary>Module keys the user can open; null means every module (owners, or roles with no limit).</summary>
    Task<IReadOnlyCollection<string>?> GetAllowedModulesAsync(long userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<string>> GetPermissionNamesAsync(long userId, CancellationToken cancellationToken = default);
}
