using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public sealed class PermissionAccessService(IUnitOfWork unitOfWork) : IPermissionAccessService
{
    public async Task<Business?> ResolveBusinessAsync(long userId, CancellationToken cancellationToken = default)
    {
        var owned = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, cancellationToken);
        if (owned is not null) return owned;

        return await unitOfWork.Query<Staff>()
            .Where(x =>
                x.UserId == userId &&
                !x.IsDeleted &&
                x.IsActive &&
                x.Business != null &&
                !x.Business.IsDeleted)
            .OrderBy(x => x.Id)
            .Select(x => x.Business)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> HasPermissionAsync(
        long userId,
        long businessId,
        string permissionName,
        CancellationToken cancellationToken = default)
    {
        var ownsBusiness = await unitOfWork.Query<Business>()
            .AnyAsync(x => x.Id == businessId && x.UserId == userId && !x.IsDeleted, cancellationToken);
        if (ownsBusiness) return true;

        var normalized = permissionName.Trim().ToLowerInvariant();
        return await unitOfWork.Query<Staff>()
            .Where(x =>
                x.UserId == userId &&
                x.BusinessId == businessId &&
                !x.IsDeleted &&
                x.IsActive)
            .SelectMany(x => x.Role.RolePermissions
                .Where(rp => !unitOfWork.Query<StaffPermissionRestriction>()
                    .Any(r => r.StaffId == x.Id && r.PermissionId == rp.PermissionId && !r.IsDeleted)))
            .Where(rp => rp.IsActive && !rp.IsDeleted && rp.Permission != null && rp.Permission.IsActive)
            .AnyAsync(rp => rp.Permission.Name.ToLower() == normalized, cancellationToken);
    }

    public async Task<IReadOnlyCollection<string>?> GetAllowedModulesAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        var business = await ResolveBusinessAsync(userId, cancellationToken);
        if (business is null || business.UserId == userId) return null;

        var json = await unitOfWork.Query<Staff>()
            .Where(x => x.UserId == userId && x.BusinessId == business.Id && !x.IsDeleted && x.IsActive)
            .Select(x => x.Role.AllowedModulesJson)
            .FirstOrDefaultAsync(cancellationToken);
        return BusinessModulesJson.Deserialize(json);
    }

    public async Task<string?> GetRoleNameAsync(long userId, CancellationToken cancellationToken = default)
    {
        var business = await ResolveBusinessAsync(userId, cancellationToken);
        if (business is null) return null;
        if (business.UserId == userId) return "Owner";

        return await unitOfWork.Query<Staff>()
            .Where(x => x.UserId == userId && x.BusinessId == business.Id && !x.IsDeleted && x.IsActive)
            .Select(x => x.Role.Name)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<string>> GetPermissionNamesAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        var business = await ResolveBusinessAsync(userId, cancellationToken);
        if (business is null) return [];

        if (business.UserId == userId)
        {
            return await unitOfWork.Query<Permission>()
                .Where(x => x.IsActive && !x.IsDeleted)
                .Select(x => x.Name)
                .OrderBy(x => x)
                .ToListAsync(cancellationToken);
        }

        return await unitOfWork.Query<Staff>()
            .Where(x =>
                x.UserId == userId &&
                x.BusinessId == business.Id &&
                !x.IsDeleted &&
                x.IsActive)
            .SelectMany(x => x.Role.RolePermissions
                .Where(rp => !unitOfWork.Query<StaffPermissionRestriction>()
                    .Any(r => r.StaffId == x.Id && r.PermissionId == rp.PermissionId && !r.IsDeleted)))
            .Where(rp => rp.IsActive && !rp.IsDeleted && rp.Permission != null && rp.Permission.IsActive)
            .Select(rp => rp.Permission.Name)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync(cancellationToken);
    }

    public IQueryable<long> StaffStoreIds(long userId, params string[] anyOfPermissions)
    {
        var now = DateTime.UtcNow;
        return unitOfWork.Query<Store>()
            .Where(store => !store.IsDeleted && !store.Business.IsDeleted && unitOfWork.Query<Staff>().Any(x =>
                x.UserId == userId &&
                x.BusinessId == store.BusinessId &&
                !x.IsDeleted &&
                x.IsActive &&
                !(x.RestrictionMode == RestrictionService.Blocked && (x.RestrictedUntil == null || x.RestrictedUntil > now)) &&
                (x.HasAccessToAllStores || x.StoreAccess.Any(a => a.StoreId == store.Id && !a.IsDeleted && a.IsActive)) &&
                x.Role.RolePermissions.Any(rp =>
                    rp.IsActive && !rp.IsDeleted && rp.Permission.IsActive &&
                    anyOfPermissions.Contains(rp.Permission.Name) &&
                    !unitOfWork.Query<StaffPermissionRestriction>()
                        .Any(r => r.StaffId == x.Id && r.PermissionId == rp.PermissionId && !r.IsDeleted))))
            .Select(store => store.Id);
    }
}
