using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>
/// Keeps the platform from losing its admins. Two rules, checked before an account is
/// suspended or moved off the BackOfficeAdmin role:
/// 1. The root admin (AdminSeed:Email, hello@autvent.com by default) is never suspended or demoted.
/// 2. No admin is suspended or demoted if that would leave no active BackOfficeAdmin.
/// </summary>
public interface IAdminProtectionService
{
    /// <summary>
    /// Returns a 403 response when <paramref name="user"/> must stay an active admin, otherwise null.
    /// <paramref name="action"/> finishes the sentence "This account can't be …", e.g. "suspended".
    /// </summary>
    Task<ApiResponse<T>?> BlockIfProtectedAsync<T>(User user, string action, CancellationToken cancellationToken = default);
}

public sealed class AdminProtectionService(IUnitOfWork unitOfWork, IConfiguration configuration) : IAdminProtectionService
{
    private const string DefaultRootAdminEmail = "hello@autvent.com";

    public async Task<ApiResponse<T>?> BlockIfProtectedAsync<T>(
        User user,
        string action,
        CancellationToken cancellationToken = default)
    {
        if (IsRootAdmin(user))
        {
            return ApiResponse<T>.Failed(
                StatusCodes.Status403Forbidden,
                $"This is the main AutVent admin account, so it can't be {action}.",
                [new ApiError("ProtectedAdmin", $"The root admin account can't be {action}.", "id")]);
        }

        if (!await IsActiveSuperAdminAsync(user.Id, cancellationToken))
        {
            return null;
        }

        var otherActiveAdmins = await ActiveSuperAdmins()
            .CountAsync(u => u.Id != user.Id, cancellationToken);

        if (otherActiveAdmins == 0)
        {
            return ApiResponse<T>.Failed(
                StatusCodes.Status403Forbidden,
                $"This is the only active admin, so it can't be {action}. Make someone else an admin first.",
                [new ApiError("LastActiveAdmin", $"The last active admin can't be {action}.", "id")]);
        }

        return null;
    }

    private bool IsRootAdmin(User user)
    {
        var rootEmail = configuration["AdminSeed:Email"]?.Trim();
        if (string.IsNullOrEmpty(rootEmail)) rootEmail = DefaultRootAdminEmail;
        return string.Equals(user.EmailAddress?.Trim(), rootEmail, StringComparison.OrdinalIgnoreCase);
    }

    private Task<bool> IsActiveSuperAdminAsync(long userId, CancellationToken cancellationToken) =>
        ActiveSuperAdmins().AnyAsync(u => u.Id == userId, cancellationToken);

    private IQueryable<User> ActiveSuperAdmins() =>
        unitOfWork.Query<User>().Where(u =>
            !u.IsDeleted &&
            u.IsActive &&
            u.DateSuspended == null &&
            u.Role != null &&
            u.Role.BusinessId == null &&
            u.Role.Name == AdminAccessService.SuperAdminRoleName);
}
