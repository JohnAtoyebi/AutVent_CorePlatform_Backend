using System.Security.Cryptography;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Common.Security;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

public sealed partial class StaffService(
    IUnitOfWork unitOfWork,
    IAuditLogService auditLogService,
    INotificationService notificationService,
    IAccessContext accessContext,
    IEmailProvider emailProvider,
    IOptions<EmailOptions> emailOptions,
    IOptions<AppOptions> appOptions,
    IJwtTokenService jwtTokenService,
    IJoinLinkService joinLinks) : IStaffService
{
    private const string SystemActor = "system";

    public async Task<ApiResponse<StaffResponse>> CreateAsync(CreateStaffRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);

        if (business is null)
        {
            return ApiResponse<StaffResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Business not found for this user",
                [new ApiError("BusinessNotFound", "Create a business before adding staff", nameof(userId))]);
        }

        await EnsureWorkspaceRolesAsync(business, cancellationToken);
        var role = await AssignableRoleAsync(request.RoleId, business.Id, cancellationToken)
                   ?? await unitOfWork.Query<Role>().FirstOrDefaultAsync(x => x.Id == request.RoleId && x.BusinessId == null && x.Name == OwnerRoleName, cancellationToken);

        if (role is null)
        {
            return ApiResponse<StaffResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Role not found",
                [new ApiError("RoleNotFound", "No role found for the provided id", nameof(request.RoleId))]);
        }

        if (role.Name.Equals("Owner", StringComparison.OrdinalIgnoreCase))
        {
            return ApiResponse<StaffResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "The Owner role cannot be assigned to a staff member. Ownership belongs to the account that created the business.",
                [new ApiError("OwnerRoleReserved", "Owner role assignment is not permitted through this operation", nameof(request.RoleId))]);
        }

        var emailExists = await unitOfWork.Query<Staff>()
            .AnyAsync(x => x.EmailAddress.ToLower() == request.EmailAddress.ToLower() && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);

        if (emailExists)
        {
            return ApiResponse<StaffResponse>.Failed(
                StatusCodes.Status409Conflict,
                "A staff member with this email already exists",
                [new ApiError("DuplicateEmail", "Email address is already in use within this business", nameof(request.EmailAddress))]);
        }

        var maxStaff = (await PlanLimits.ForBusinessAsync(unitOfWork, business.Id, cancellationToken)).MaxStaff;
        if (maxStaff.HasValue && await PlanLimits.CountStaffAsync(unitOfWork, business, cancellationToken) >= maxStaff.Value)
        {
            var limitMessage = PlanLimits.StaffLimitMessage(maxStaff.Value);
            return ApiResponse<StaffResponse>.Failed(StatusCodes.Status409Conflict, limitMessage,
                [new ApiError("StaffLimitExceeded", limitMessage, nameof(request.EmailAddress))]);
        }

        var storeCount = await unitOfWork.Query<Store>()
            .CountAsync(x => x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        var grantAllStores = request.HasAccessToAllStores || storeCount == 0;

        // Build store access list
        List<StaffStoreAccess> storeAccessList = new();

        if (grantAllStores)
        {
            var allStoreIds = await unitOfWork.Query<Store>()
                .Where(x => x.BusinessId == business.Id && !x.IsDeleted)
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);

            storeAccessList = allStoreIds.Select(storeId => new StaffStoreAccess
            {
                StoreId = storeId,
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = DateTime.UtcNow
            }).ToList();
        }
        else if (request.StoreIds is { Count: > 0 })
        {
            var validStores = await unitOfWork.Query<Store>()
                .Where(x => request.StoreIds.Contains(x.Id) && x.BusinessId == business.Id)
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);

            var invalidStoreIds = request.StoreIds.Except(validStores).ToList();
            if (invalidStoreIds.Count > 0)
            {
                return ApiResponse<StaffResponse>.Failed(
                    StatusCodes.Status404NotFound,
                    "One or more store IDs not found in your business",
                    invalidStoreIds.Select(id => new ApiError("StoreNotFound", $"Store {id} does not belong to your business", "storeIds")));
            }

            storeAccessList = validStores.Select(storeId => new StaffStoreAccess
            {
                StoreId = storeId,
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = DateTime.UtcNow
            }).ToList();
        }

        var now = DateTime.UtcNow;
        var staff = new Staff
        {
            FullName = request.FullName.Trim(),
            EmailAddress = request.EmailAddress.Trim().ToLower(),
            PhoneNumber = request.PhoneNumber?.Trim(),
            BusinessId = business.Id,
            RoleId = role.Id,
            HasAccessToAllStores = grantAllStores,
            Notes = request.Notes,
            StoreAccess = storeAccessList,
            InviteStatus = "Pending",
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };

        var placementError = await ApplyPlacementAsync(
            staff, new PlacementInput(request.JobTitle, request.DepartmentId, request.ManagerId), cancellationToken);
        if (placementError is not null) return PlacementFailed<StaffResponse>(placementError);

        await unitOfWork.CreateAsync(staff, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await CreateAndSendInviteAsync(staff, business, userId, cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.OrgEntityCreated,
            nameof(Staff),
            $"Staff invite sent to '{staff.FullName}' ({role.Name}).",
            businessId: business.Id,
            entityId: staff.Id,
            cancellationToken: cancellationToken);

        await notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = userId,
            BusinessId = business.Id,
            Type = NotificationType.StaffAdded,
            Title = "Team invite sent",
            Message = $"{staff.FullName} was invited as {role.Name}.",
            ActionUrl = "/staff-management"
        }, cancellationToken);

        var created = await LoadStaffWithIncludes(staff.Id, cancellationToken);
        return ApiResponse<StaffResponse>.Created(MapToResponse(created!), "Staff invited successfully");
    }

    public async Task<ApiResponse<StaffResponse>> GetByIdAsync(long id, long userId, CancellationToken cancellationToken = default)
    {
        var staff = await LoadStaffWithIncludes(id, cancellationToken);

        if (staff is null || (!accessContext.IsPlatformAdmin && staff.Business.UserId != userId) || staff.IsDeleted)
        {
            return ApiResponse<StaffResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Staff member not found",
                [new ApiError("StaffNotFound", "No staff member found for this id", nameof(id))]);
        }

        return ApiResponse<StaffResponse>.Ok(MapToResponse(staff));
    }

    public async Task<ApiResponse<PagedResponse<StaffResponse>>> GetAllAsync(PagedQueryRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var pageNumber = Math.Max(1, request.PageNumber);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);

        var query = unitOfWork.Query<Staff>()
            .Include(x => x.Business)
            .Include(x => x.Role)
            .Include(x => x.StoreAccess).ThenInclude(x => x.Store)
            .Include(x => x.Department)
            .Include(x => x.Manager)
            // People who joined with a join link are members, listed on the people pages, not staff.
            .Where(x => !x.IsDeleted && x.Role.Name != JoinLinkService.MemberRoleName)
            .AsQueryable();

        if (!accessContext.IsPlatformAdmin)
        {
            query = query.Where(x => x.Business.UserId == userId);
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim().ToLower();
            query = query.Where(x =>
                x.FullName.ToLower().Contains(search) ||
                x.EmailAddress.ToLower().Contains(search));
        }

        if (request.Filters is not null)
        {
            if (request.Filters.TryGetValue("roleId", out var roleFilter) && long.TryParse(roleFilter, out var roleId))
                query = query.Where(x => x.RoleId == roleId);

            if (request.Filters.TryGetValue("isActive", out var activeFilter) && bool.TryParse(activeFilter, out var isActive))
                query = query.Where(x => x.IsActive == isActive);

            if (request.Filters.TryGetValue("departmentId", out var departmentFilter) && long.TryParse(departmentFilter, out var departmentId))
                query = query.Where(x => departmentId == 0 ? x.DepartmentId == null : x.DepartmentId == departmentId);

            if (request.Filters.TryGetValue("managerId", out var managerFilter) && long.TryParse(managerFilter, out var managerId))
                query = query.Where(x => x.ManagerId == managerId);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(x => x.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var paged = new PagedResponse<StaffResponse>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize),
            Items = items.Select(MapToResponse).ToList()
        };

        return ApiResponse<PagedResponse<StaffResponse>>.Ok(paged);
    }

    public async Task<ApiResponse<StaffResponse>> UpdateAsync(long id, UpdateStaffRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var staff = await LoadStaffWithIncludes(id, cancellationToken);

        if (staff is null || (!accessContext.IsPlatformAdmin && staff.Business.UserId != userId) || staff.IsDeleted)
        {
            return ApiResponse<StaffResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Staff member not found",
                [new ApiError("StaffNotFound", "No staff member found for this id", nameof(id))]);
        }

        var now = DateTime.UtcNow;

        if (request.RoleId.HasValue && request.RoleId.Value != staff.RoleId)
        {
            var role = await AssignableRoleAsync(request.RoleId.Value, staff.BusinessId, cancellationToken)
                       ?? await unitOfWork.Query<Role>().FirstOrDefaultAsync(x => x.Id == request.RoleId.Value && x.BusinessId == null && x.Name == OwnerRoleName, cancellationToken);

            if (role is null)
            {
                return ApiResponse<StaffResponse>.Failed(
                    StatusCodes.Status404NotFound,
                    "Role not found",
                    [new ApiError("RoleNotFound", "No role found for the provided id", nameof(request.RoleId))]);
            }

            if (role.Name.Equals("Owner", StringComparison.OrdinalIgnoreCase))
            {
                return ApiResponse<StaffResponse>.Failed(
                    StatusCodes.Status403Forbidden,
                    "The Owner role cannot be assigned to a staff member. Use Transfer Ownership instead.",
                    [new ApiError("OwnerRoleReserved", "Owner role assignment is not permitted through this operation", nameof(request.RoleId))]);
            }

            if (staff.Role.Name.Equals("Owner", StringComparison.OrdinalIgnoreCase))
            {
                return ApiResponse<StaffResponse>.Failed(
                    StatusCodes.Status403Forbidden,
                    "The Owner's role cannot be changed. Use Transfer Ownership to reassign ownership.",
                    [new ApiError("OwnerRoleProtected", "Cannot change the role of the business owner", nameof(id))]);
            }

            staff.RoleId = role.Id;
        }

        if (request.EmailAddress is not null)
        {
            var normalizedEmail = request.EmailAddress.Trim().ToLower();
            if (normalizedEmail != staff.EmailAddress)
            {
                var emailExists = await unitOfWork.Query<Staff>()
                    .AnyAsync(x => x.EmailAddress.ToLower() == normalizedEmail && x.BusinessId == staff.BusinessId && x.Id != id && !x.IsDeleted, cancellationToken);

                if (emailExists)
                {
                    return ApiResponse<StaffResponse>.Failed(
                        StatusCodes.Status409Conflict,
                        "A staff member with this email already exists",
                        [new ApiError("DuplicateEmail", "Email address is already in use within this business", nameof(request.EmailAddress))]);
                }

                staff.EmailAddress = normalizedEmail;
            }
        }

        if (request.FullName is not null) staff.FullName = request.FullName.Trim();
        if (request.PhoneNumber is not null) staff.PhoneNumber = request.PhoneNumber.Trim();
        if (request.Notes is not null) staff.Notes = request.Notes;

        var placementError = await ApplyPlacementAsync(
            staff, new PlacementInput(request.JobTitle, request.DepartmentId, request.ManagerId), cancellationToken);
        if (placementError is not null) return PlacementFailed<StaffResponse>(placementError);

        if (request.HasAccessToAllStores.HasValue)
        {
            staff.HasAccessToAllStores = request.HasAccessToAllStores.Value;
        }

        // Rebuild store access when HasAccessToAllStores is toggled or StoreIds are provided
        bool rebuildAccess = request.HasAccessToAllStores.HasValue || request.StoreIds is not null;
        if (rebuildAccess)
        {
            unitOfWork.DeleteRange(staff.StoreAccess.ToList());

            if (staff.HasAccessToAllStores)
            {
                var allStoreIds = await unitOfWork.Query<Store>()
                    .Where(x => x.BusinessId == staff.BusinessId && !x.IsDeleted)
                    .Select(x => x.Id)
                    .ToListAsync(cancellationToken);

                var allAccess = allStoreIds.Select(storeId => new StaffStoreAccess
                {
                    StaffId = staff.Id,
                    StoreId = storeId,
                    IsActive = true,
                    CreatedBy = SystemActor,
                    DateCreated = now
                }).ToList();

                await unitOfWork.CreateRangeAsync(allAccess, cancellationToken);
            }
            else if (request.StoreIds is { Count: > 0 })
            {
                var validStores = await unitOfWork.Query<Store>()
                    .Where(x => request.StoreIds.Contains(x.Id) && x.BusinessId == staff.BusinessId)
                    .Select(x => x.Id)
                    .ToListAsync(cancellationToken);

                var invalidIds = request.StoreIds.Except(validStores).ToList();
                if (invalidIds.Count > 0)
                {
                    return ApiResponse<StaffResponse>.Failed(
                        StatusCodes.Status404NotFound,
                        "One or more store IDs not found in your business",
                        invalidIds.Select(sid => new ApiError("StoreNotFound", $"Store {sid} does not belong to your business", "storeIds")));
                }

                var newAccess = validStores.Select(storeId => new StaffStoreAccess
                {
                    StaffId = staff.Id,
                    StoreId = storeId,
                    IsActive = true,
                    CreatedBy = SystemActor,
                    DateCreated = now
                }).ToList();

                await unitOfWork.CreateRangeAsync(newAccess, cancellationToken);
            }
        }

        staff.DateUpdated = now;
        staff.UpdatedBy = SystemActor;

        unitOfWork.Update(staff);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.UserProfileUpdated,
            nameof(Staff),
            $"Staff member '{staff.FullName}' updated.",
            businessId: staff.BusinessId,
            entityId: staff.Id,
            cancellationToken: cancellationToken);

        await notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = userId,
            BusinessId = staff.BusinessId,
            Type = NotificationType.General,
            Title = "Staff Updated",
            Message = $"{staff.FullName} was updated successfully.",
            ActionUrl = "/staff"
        }, cancellationToken);

        var updated = await LoadStaffWithIncludes(staff.Id, cancellationToken);
        return ApiResponse<StaffResponse>.Ok(MapToResponse(updated!), "Staff member updated successfully");
    }

    public async Task<ApiResponse<StaffResponse>> ChangeRoleAsync(long id, long roleId, long userId, CancellationToken cancellationToken = default)
    {
        var staff = await LoadStaffWithIncludes(id, cancellationToken);

        if (staff is null || (!accessContext.IsPlatformAdmin && staff.Business.UserId != userId) || staff.IsDeleted)
        {
            return ApiResponse<StaffResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Staff member not found",
                [new ApiError("StaffNotFound", "No staff member found for this id", nameof(id))]);
        }

        if (staff.RoleId == roleId)
        {
            return ApiResponse<StaffResponse>.Ok(MapToResponse(staff), "Staff role is already set to the requested role");
        }

        var role = await AssignableRoleAsync(roleId, staff.BusinessId, cancellationToken)
                   ?? await unitOfWork.Query<Role>().FirstOrDefaultAsync(x => x.Id == roleId && x.BusinessId == null && x.Name == OwnerRoleName, cancellationToken);

        if (role is null)
        {
            return ApiResponse<StaffResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Role not found",
                [new ApiError("RoleNotFound", "No role found for the provided id", nameof(roleId))]);
        }

        // The Owner role is exclusive and cannot be assigned or taken away via this endpoint
        if (role.Name.Equals("Owner", StringComparison.OrdinalIgnoreCase))
        {
            return ApiResponse<StaffResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "The Owner role cannot be assigned to a staff member. Use Transfer Ownership instead.",
                [new ApiError("OwnerRoleReserved", "Owner role assignment is not permitted through this operation", nameof(roleId))]);
        }

        if (staff.Role.Name.Equals("Owner", StringComparison.OrdinalIgnoreCase))
        {
            return ApiResponse<StaffResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "The Owner's role cannot be changed. Use Transfer Ownership to reassign ownership.",
                [new ApiError("OwnerRoleProtected", "Cannot change the role of the business owner", nameof(id))]);
        }

        staff.RoleId = role.Id;
        staff.DateUpdated = DateTime.UtcNow;
        staff.UpdatedBy = SystemActor;

        unitOfWork.Update(staff);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var updated = await LoadStaffWithIncludes(staff.Id, cancellationToken);
        return ApiResponse<StaffResponse>.Ok(MapToResponse(updated!), "Staff role updated successfully");
    }

    public async Task<ApiResponse<StaffResponse>> UpdateStatusAsync(long id, bool isActive, long userId, CancellationToken cancellationToken = default)
    {
        var staff = await LoadStaffWithIncludes(id, cancellationToken);

        if (staff is null || (!accessContext.IsPlatformAdmin && staff.Business.UserId != userId) || staff.IsDeleted)
        {
            return ApiResponse<StaffResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Staff member not found",
                [new ApiError("StaffNotFound", "No staff member found for this id", nameof(id))]);
        }

        if (!isActive && IsBusinessOwnerStaff(staff))
        {
            return ApiResponse<StaffResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "The business owner cannot be deactivated.",
                [new ApiError("OwnerProtected", "The business owner cannot be deactivated", nameof(id))]);
        }

        if (staff.IsActive == isActive)
        {
            return ApiResponse<StaffResponse>.Ok(MapToResponse(staff),
                $"Staff member is already {(isActive ? "active" : "inactive")}");
        }

        if (isActive)
        {
            var maxStaff = (await PlanLimits.ForBusinessAsync(unitOfWork, staff.BusinessId, cancellationToken)).MaxStaff;
            if (maxStaff.HasValue && await PlanLimits.CountStaffAsync(unitOfWork, staff.Business, cancellationToken) >= maxStaff.Value)
            {
                var limitMessage = PlanLimits.StaffLimitMessage(maxStaff.Value);
                return ApiResponse<StaffResponse>.Failed(StatusCodes.Status409Conflict, limitMessage,
                    [new ApiError("StaffLimitExceeded", limitMessage, nameof(id))]);
            }
        }

        staff.IsActive = isActive;
        staff.DateUpdated = DateTime.UtcNow;
        staff.UpdatedBy = SystemActor;

        unitOfWork.Update(staff);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            isActive ? AuditAction.UserProfileUpdated : AuditAction.StaffDeactivated,
            nameof(Staff),
            $"Staff member '{staff.FullName}' was {(isActive ? "activated" : "deactivated")}.",
            businessId: staff.BusinessId,
            entityId: staff.Id,
            cancellationToken: cancellationToken);

        await notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = userId,
            BusinessId = staff.BusinessId,
            Type = NotificationType.General,
            Title = "Staff Status Updated",
            Message = $"{staff.FullName} is now {(isActive ? "active" : "inactive")}.",
            ActionUrl = "/staff"
        }, cancellationToken);

        var updated = await LoadStaffWithIncludes(staff.Id, cancellationToken);
        return ApiResponse<StaffResponse>.Ok(MapToResponse(updated!),
            $"Staff member {(isActive ? "activated" : "deactivated")} successfully");
    }

    public async Task<ApiResponse<bool>> DeleteAsync(long id, long userId, CancellationToken cancellationToken = default)
    {
        var staff = await unitOfWork.Query<Staff>()
            .Include(x => x.Business)
            .Include(x => x.Role)
            .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);

        if (staff is null || (!accessContext.IsPlatformAdmin && staff.Business.UserId != userId))
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status404NotFound,
                "Staff member not found",
                [new ApiError("StaffNotFound", "No staff member found for this id", nameof(id))]);
        }

        if (IsBusinessOwnerStaff(staff))
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status400BadRequest,
                "The business owner cannot be removed.",
                [new ApiError("OwnerProtected", "The business owner cannot be deleted", nameof(id))]);
        }

        var now = DateTime.UtcNow;
        staff.IsDeleted = true;
        staff.IsActive = false;
        staff.DateDeleted = now;
        staff.DateUpdated = now;
        staff.UpdatedBy = SystemActor;

        unitOfWork.Update(staff);
        await ClearLinksToStaffAsync(staff, now, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.StaffDeleted,
            nameof(Staff),
            $"Staff member '{staff.FullName}' was deleted.",
            businessId: staff.BusinessId,
            entityId: staff.Id,
            cancellationToken: cancellationToken);

        await notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = userId,
            BusinessId = staff.BusinessId,
            Type = NotificationType.General,
            Title = "Staff Deleted",
            Message = $"{staff.FullName} was deleted.",
            ActionUrl = "/staff"
        }, cancellationToken);

        return ApiResponse<bool>.Ok(true, "Staff member deleted successfully");
    }

    private Task<Staff?> LoadStaffWithIncludes(long id, CancellationToken cancellationToken) =>
        unitOfWork.Query<Staff>()
            .Include(x => x.Business)
            .Include(x => x.Role)
            .Include(x => x.StoreAccess).ThenInclude(x => x.Store)
            .Include(x => x.Department)
            .Include(x => x.Manager)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<ApiResponse<StaffInviteDetailsResponse>> GetInviteByTokenAsync(
        string token, CancellationToken cancellationToken = default)
    {
        var invite = await unitOfWork.Query<StaffInvite>()
            .Include(x => x.Staff).ThenInclude(x => x.Role)
            .Include(x => x.Business)
            .FirstOrDefaultAsync(x => x.Token == token && !x.IsDeleted, cancellationToken);

        if (invite is null || invite.AcceptedAtUtc.HasValue || invite.ExpiresAtUtc <= DateTime.UtcNow)
        {
            return ApiResponse<StaffInviteDetailsResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Invite not found",
                [new ApiError("InviteNotFound", "Invite is invalid or expired", "token")]);
        }

        return ApiResponse<StaffInviteDetailsResponse>.Ok(new StaffInviteDetailsResponse
        {
            FullName = invite.Staff.FullName,
            EmailAddress = invite.EmailAddress,
            InvitedBy = invite.Business.BusinessName,
            RoleName = invite.Staff.Role.Name,
            ExpiresAt = invite.ExpiresAtUtc
        });
    }

    public async Task<ApiResponse<VerifyOtpResponse>> AcceptInviteAsync(
        string token, AcceptStaffInviteRequest request, CancellationToken cancellationToken = default)
    {
        if (!string.Equals(request.Password, request.ConfirmPassword, StringComparison.Ordinal))
        {
            return ApiResponse<VerifyOtpResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "Passwords do not match",
                [new ApiError("PasswordMismatch", "Password and confirmation must match", nameof(request.ConfirmPassword))]);
        }

        var invite = await unitOfWork.Query<StaffInvite>()
            .Include(x => x.Staff).ThenInclude(x => x.Role)
            .FirstOrDefaultAsync(x => x.Token == token && !x.IsDeleted, cancellationToken);

        if (invite is null || invite.AcceptedAtUtc.HasValue || invite.ExpiresAtUtc <= DateTime.UtcNow)
        {
            return ApiResponse<VerifyOtpResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Invite not found",
                [new ApiError("InviteNotFound", "Invite is invalid or expired", "token")]);
        }

        if (invite.JoinRequestId is { } joinRequestId)
        {
            var blocked = await joinLinks.CheckCanAcceptAsync(joinRequestId, cancellationToken);
            if (blocked is not null)
            {
                return ApiResponse<VerifyOtpResponse>.Failed(
                    StatusCodes.Status410Gone,
                    blocked,
                    [new ApiError("JoinClosed", blocked, "token")]);
            }
        }

        var email = invite.EmailAddress.Trim().ToLowerInvariant();
        var existingUser = await unitOfWork.Query<User>()
            .FirstOrDefaultAsync(x => x.EmailAddress.ToLower() == email, cancellationToken);

        var now = DateTime.UtcNow;

        // Joining someone's workspace with a link must not touch an account the person already
        // has (their own workspace, their password). Link them as a member and ask them to sign in.
        if (invite.JoinRequestId.HasValue && existingUser is not null)
        {
            invite.Staff.UserId = existingUser.Id;
            invite.Staff.InviteStatus = "Accepted";
            invite.Staff.DateUpdated = now;
            invite.Staff.UpdatedBy = SystemActor;
            unitOfWork.Update(invite.Staff);
            invite.AcceptedAtUtc = now;
            invite.DateUpdated = now;
            invite.UpdatedBy = SystemActor;
            unitOfWork.Update(invite);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await joinLinks.CompleteJoinAsync(invite.JoinRequestId.Value, cancellationToken);

            return ApiResponse<VerifyOtpResponse>.Ok(new VerifyOtpResponse
            {
                EmailAddress = email,
                IsVerified = true
            }, "You've joined. Sign in with your existing AutVent account.");
        }
        User user;
        if (existingUser is null)
        {
            user = new User
            {
                FullName = invite.Staff.FullName,
                EmailAddress = email,
                PhoneNumber = string.IsNullOrWhiteSpace(invite.Staff.PhoneNumber)
                    ? $"+234{invite.StaffId:D10}"
                    : invite.Staff.PhoneNumber,
                Password = PasswordHasher.Hash(request.Password),
                IsEmailVerified = true,
                IsActive = true,
                RoleId = invite.Staff.RoleId,
                CreatedBy = SystemActor,
                DateCreated = now
            };
            await unitOfWork.CreateAsync(user, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        else
        {
            user = existingUser;
            user.Password = PasswordHasher.Hash(request.Password);
            user.IsEmailVerified = true;
            user.IsActive = true;
            user.RoleId = invite.Staff.RoleId;
            user.DateUpdated = now;
            user.UpdatedBy = SystemActor;
            unitOfWork.Update(user);
        }

        invite.Staff.UserId = user.Id;
        invite.Staff.InviteStatus = "Accepted";
        invite.Staff.DateUpdated = now;
        invite.Staff.UpdatedBy = SystemActor;
        unitOfWork.Update(invite.Staff);

        invite.AcceptedAtUtc = now;
        invite.DateUpdated = now;
        invite.UpdatedBy = SystemActor;
        unitOfWork.Update(invite);

        var (accessToken, accessExpiresAt) = jwtTokenService.GenerateAccessTokenWithExpiry(user);
        var (rawRefreshToken, refreshExpiresAt) = jwtTokenService.GenerateRefreshToken();
        await unitOfWork.CreateAsync(new RefreshToken
        {
            UserId = user.Id,
            Token = SecretHasher.Sha256(rawRefreshToken),
            DateExpired = refreshExpiresAt,
            IsUsed = false,
            IsRevoked = false,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        }, cancellationToken);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        if (invite.JoinRequestId is { } joinedId)
        {
            await joinLinks.CompleteJoinAsync(joinedId, cancellationToken);
        }

        return ApiResponse<VerifyOtpResponse>.Ok(new VerifyOtpResponse
        {
            EmailAddress = email,
            IsVerified = true,
            AccessToken = accessToken,
            AccessTokenExpiresAtUtc = accessExpiresAt,
            RefreshToken = rawRefreshToken,
            RefreshTokenExpiresAtUtc = refreshExpiresAt
        }, "Invite accepted");
    }

    public async Task<ApiResponse<StaffInviteDetailsResponse>> ResendInviteAsync(
        long staffId, long userId, CancellationToken cancellationToken = default)
    {
        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, cancellationToken);
        if (business is null)
        {
            return ApiResponse<StaffInviteDetailsResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Organization not found",
                [new ApiError("BusinessNotFound", "No organization for this user", null)]);
        }

        var staff = await unitOfWork.Query<Staff>()
            .Include(x => x.Role)
            .FirstOrDefaultAsync(x => x.Id == staffId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (staff is null)
        {
            return ApiResponse<StaffInviteDetailsResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Staff not found",
                [new ApiError("StaffNotFound", "Staff member not found", "id")]);
        }

        if (string.Equals(staff.InviteStatus, "Accepted", StringComparison.OrdinalIgnoreCase))
        {
            return ApiResponse<StaffInviteDetailsResponse>.Failed(
                StatusCodes.Status409Conflict,
                "Invite already accepted",
                [new ApiError("AlreadyAccepted", "This staff member already accepted", "id")]);
        }

        var invite = await CreateAndSendInviteAsync(staff, business, userId, cancellationToken);
        return ApiResponse<StaffInviteDetailsResponse>.Ok(new StaffInviteDetailsResponse
        {
            FullName = staff.FullName,
            EmailAddress = staff.EmailAddress,
            InvitedBy = business.BusinessName,
            RoleName = staff.Role.Name,
            ExpiresAt = invite.ExpiresAtUtc
        }, "Invite resent");
    }

    private async Task<StaffInvite> CreateAndSendInviteAsync(
        Staff staff, Business business, long invitedByUserId, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var active = await unitOfWork.Query<StaffInvite>()
            .Where(x => x.StaffId == staff.Id && !x.IsDeleted && x.AcceptedAtUtc == null)
            .ToListAsync(cancellationToken);
        foreach (var old in active)
        {
            old.IsDeleted = true;
            old.IsActive = false;
            old.DateDeleted = now;
            old.DateUpdated = now;
            old.UpdatedBy = SystemActor;
            unitOfWork.Update(old);
        }

        var invite = new StaffInvite
        {
            StaffId = staff.Id,
            BusinessId = business.Id,
            InvitedByUserId = invitedByUserId,
            EmailAddress = staff.EmailAddress,
            Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(),
            ExpiresAtUtc = now.AddDays(Math.Max(1, appOptions.Value.StaffInviteExpiryDays)),
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };
        await unitOfWork.CreateAsync(invite, cancellationToken);

        staff.InviteStatus = "Pending";
        staff.DateUpdated = now;
        staff.UpdatedBy = SystemActor;
        unitOfWork.Update(staff);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var baseUrl = string.IsNullOrWhiteSpace(appOptions.Value.FrontendBaseUrl)
            ? "http://localhost:3000"
            : appOptions.Value.FrontendBaseUrl.TrimEnd('/');
        var inviteLink = $"{baseUrl}/invite/{invite.Token}";

        try
        {
            await emailProvider.SendAsync(
                EmailTemplates.StaffInvite(
                    staff.EmailAddress,
                    staff.FullName,
                    business.BusinessName,
                    inviteLink,
                    invite.ExpiresAtUtc,
                    emailOptions),
                cancellationToken);
        }
        catch
        {
            // Invite remains valid even if email fails in non-strict environments.
            if (emailOptions.Value.FailOnError) throw;
        }

        return invite;
    }

    private static bool IsBusinessOwnerStaff(Staff staff)
    {
        if (staff.Role?.Name.Equals("Owner", StringComparison.OrdinalIgnoreCase) == true)
        {
            return true;
        }

        return staff.UserId.HasValue && staff.UserId.Value == staff.Business.UserId;
    }

    private static StaffResponse MapToResponse(Staff staff)
    {
        var restricted = staff.RestrictionMode is not null && RestrictionService.IsInForce(staff.RestrictedUntil);
        return new StaffResponse
        {
        RestrictionMode = restricted ? staff.RestrictionMode : null,
        RestrictionReason = restricted ? staff.RestrictionReason : null,
        RestrictedUntil = restricted ? staff.RestrictedUntil : null,
        StaffId = staff.Id,
        FullName = staff.FullName,
        EmailAddress = staff.EmailAddress,
        PhoneNumber = staff.PhoneNumber,
        RoleId = staff.RoleId,
        RoleName = staff.Role.Name,
        HasAccessToAllStores = staff.HasAccessToAllStores,
        StoreAccess = staff.StoreAccess.Select(x => new StaffStoreAccessResponse
        {
            StoreId = x.StoreId,
            StoreName = x.Store.Name
        }).ToList(),
        Notes = staff.Notes,
        InviteStatus = staff.InviteStatus,
        IsActive = staff.IsActive,
        CreatedAt = staff.DateCreated,
        JobTitle = staff.JobTitle,
        // Soft-deleted departments and managers read as none.
        DepartmentId = staff.Department is { IsDeleted: false } ? staff.DepartmentId : null,
        DepartmentName = staff.Department is { IsDeleted: false } department ? department.Name : null,
        ManagerId = staff.Manager is { IsDeleted: false } ? staff.ManagerId : null,
        ManagerName = staff.Manager is { IsDeleted: false } manager ? manager.FullName : null,
        IsDepartmentHead = staff.Department is { IsDeleted: false } head && head.HeadStaffId == staff.Id
        };
    }
}
