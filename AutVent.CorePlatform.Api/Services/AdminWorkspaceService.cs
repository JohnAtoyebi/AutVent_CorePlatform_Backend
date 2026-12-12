using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public sealed class AdminWorkspaceService(
    IUnitOfWork unitOfWork,
    IAccessContext accessContext,
    IStaffService staffService) : IAdminWorkspaceService
{
    public async Task<ApiResponse<IList<AdminWorkspaceStaffResponse>>> GetStaffByBusinessIdAsync(long businessId, CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<IList<AdminWorkspaceStaffResponse>>.Failed(
                StatusCodes.Status403Forbidden,
                "Access denied",
                [new ApiError("Forbidden", "Only platform admins can view workspace staff", nameof(businessId))]);
        }

        var ownerUserId = await unitOfWork.Query<Business>()
            .Where(b => b.Id == businessId && !b.IsDeleted)
            .Select(b => (long?)b.UserId)
            .FirstOrDefaultAsync(cancellationToken);
        var businessExists = ownerUserId is not null;
        var now = DateTime.UtcNow;

        if (!businessExists)
        {
            return ApiResponse<IList<AdminWorkspaceStaffResponse>>.Failed(
                StatusCodes.Status404NotFound,
                "Business not found",
                [new ApiError("BusinessNotFound", "No business found for this id", nameof(businessId))]);
        }

        var staff = await unitOfWork.Query<Staff>()
            .Include(s => s.Role)
            .Where(s => s.BusinessId == businessId && !s.IsDeleted)
            .OrderBy(s => s.FullName)
            .Select(s => new AdminWorkspaceStaffResponse
            {
                Id = s.Id,
                FullName = s.FullName,
                Email = s.EmailAddress,
                RoleName = s.Role.Name,
                IsActive = s.IsActive,
                InviteStatus = s.InviteStatus,
                IsOwner = s.UserId == ownerUserId,
                RestrictionMode = s.RestrictedUntil == null || s.RestrictedUntil > now ? s.RestrictionMode : null,
                RestrictionReason = s.RestrictedUntil == null || s.RestrictedUntil > now ? s.RestrictionReason : null,
                RestrictedUntil = s.RestrictedUntil == null || s.RestrictedUntil > now ? s.RestrictedUntil : null
            })
            .ToListAsync(cancellationToken);

        return ApiResponse<IList<AdminWorkspaceStaffResponse>>.Ok(staff);
    }

    /// <summary>
    /// The workspace's people list (members, volunteers, ...). People who joined with a link set to
    /// "people list only" are here but have no login, so they're not among the staff or the Users list.
    /// </summary>
    public async Task<ApiResponse<IList<AdminWorkspacePersonResponse>>> GetPeopleByBusinessIdAsync(long businessId, CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<IList<AdminWorkspacePersonResponse>>.Failed(
                StatusCodes.Status403Forbidden,
                "Access denied",
                [new ApiError("Forbidden", "Only platform admins can view workspace people", nameof(businessId))]);
        }

        var businessExists = await unitOfWork.Query<Business>()
            .AnyAsync(b => b.Id == businessId && !b.IsDeleted, cancellationToken);
        if (!businessExists)
        {
            return ApiResponse<IList<AdminWorkspacePersonResponse>>.Failed(
                StatusCodes.Status404NotFound,
                "Business not found",
                [new ApiError("BusinessNotFound", "No business found for this id", nameof(businessId))]);
        }

        var users = unitOfWork.Query<User>().Where(u => !u.IsDeleted);
        var rows = await unitOfWork.Query<OrgPerson>()
            .Where(p => p.BusinessId == businessId && !p.IsDeleted)
            .OrderBy(p => p.FullName)
            .Select(p => new
            {
                p.Id,
                p.FullName,
                p.Email,
                p.Phone,
                p.Role,
                p.Status,
                p.MembershipStatus,
                p.DateCreated,
                HasLogin = p.Email != null && users.Any(u => u.EmailAddress.ToLower() == p.Email.ToLower())
            })
            .ToListAsync(cancellationToken);

        IList<AdminWorkspacePersonResponse> people = rows.Select(p => new AdminWorkspacePersonResponse
        {
            Id = p.Id,
            FullName = p.FullName,
            Email = p.Email,
            Phone = p.Phone,
            Role = p.Role.ToString(),
            Status = p.Status.ToString(),
            MembershipStatus = p.MembershipStatus?.ToString(),
            HasLogin = p.HasLogin,
            AddedAt = p.DateCreated
        }).ToList();

        return ApiResponse<IList<AdminWorkspacePersonResponse>>.Ok(people);
    }

    public async Task<ApiResponse<bool>> SetStaffStatusAsync(long businessId, long staffId, bool isActive, long actorUserId, CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status403Forbidden,
                "Access denied",
                [new ApiError("Forbidden", "Only platform admins can update workspace staff status", nameof(staffId))]);
        }

        var staff = await unitOfWork.Query<Staff>()
            .FirstOrDefaultAsync(s => s.Id == staffId && s.BusinessId == businessId && !s.IsDeleted, cancellationToken);

        if (staff is null)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status404NotFound,
                "Staff member not found",
                [new ApiError("StaffNotFound", "No staff member found for this business", nameof(staffId))]);
        }

        var response = await staffService.UpdateStatusAsync(staffId, isActive, actorUserId, cancellationToken);
        if (!response.Success)
        {
            return ApiResponse<bool>.Failed(response.StatusCode, response.Message ?? "Failed to update staff status", response.Errors);
        }

        return ApiResponse<bool>.Ok(true, response.Message ?? "Staff status updated");
    }
}