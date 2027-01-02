using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public sealed class AdminUserService(
    IUnitOfWork unitOfWork,
    IAuditLogService auditLogService,
    INotificationService notificationService,
    IAccessContext accessContext,
    IAdminProtectionService adminProtection) : IAdminUserService
{
    private const string SystemActor = "system";

    public async Task<ApiResponse<UserOverviewResponse>> GetOverviewAsync(CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<UserOverviewResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "You do not have access to user overview",
                [new ApiError("Forbidden", "Only platform admins can view user overview")]);
        }

        var totalUsers = await unitOfWork.Query<User>()
            .CountAsync(x => !x.IsDeleted, cancellationToken);

        var activeUsers = await unitOfWork.Query<User>()
            .CountAsync(x => !x.IsDeleted && x.IsActive, cancellationToken);

        // New sign-ups stay inactive until they verify their email; count them apart
        // from accounts an admin suspended.
        var unverifiedUsers = await unitOfWork.Query<User>()
            .CountAsync(x => !x.IsDeleted && !x.IsActive && !x.IsEmailVerified && x.DateSuspended == null, cancellationToken);

        var suspendedUsers = await unitOfWork.Query<User>()
            .CountAsync(x => !x.IsDeleted && !x.IsActive && (x.IsEmailVerified || x.DateSuspended != null), cancellationToken);

        var membersWithoutLogin = await MembersWithoutLogin().CountAsync(cancellationToken);

        return ApiResponse<UserOverviewResponse>.Ok(new UserOverviewResponse
        {
            TotalUsers = totalUsers,
            ActiveUsers = activeUsers,
            SuspendedUsers = suspendedUsers,
            UnverifiedUsers = unverifiedUsers,
            MembersWithoutLogin = membersWithoutLogin
        });
    }

    /// <summary>
    /// People on a workspace's people list with no AutVent account: added by the workspace, imported,
    /// or joined with a link set to "people list only". The Users list holds accounts only, so they
    /// never show there.
    /// </summary>
    private IQueryable<OrgPerson> MembersWithoutLogin()
    {
        var users = unitOfWork.Query<User>().Where(u => !u.IsDeleted);
        return unitOfWork.Query<OrgPerson>()
            .Where(p => !p.IsDeleted && !p.Business.IsDeleted
                        && (p.Email == null || !users.Any(u => u.EmailAddress.ToLower() == p.Email.ToLower())));
    }

    public async Task<ApiResponse<PagedResponse<AdminMemberWithoutLoginResponse>>> GetMembersWithoutLoginAsync(PagedQueryRequest request, CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<PagedResponse<AdminMemberWithoutLoginResponse>>.Failed(
                StatusCodes.Status403Forbidden,
                "You do not have access to users",
                [new ApiError("Forbidden", "Only platform admins can view users")]);
        }

        var pageNumber = Math.Max(1, request.PageNumber);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);
        var query = MembersWithoutLogin();

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim().ToLower();
            query = query.Where(p =>
                p.FullName.ToLower().Contains(search) ||
                (p.Email != null && p.Email.ToLower().Contains(search)) ||
                (p.Phone != null && p.Phone.ToLower().Contains(search)) ||
                p.Business.BusinessName.ToLower().Contains(search));
        }

        if (request.Filters is not null
            && request.Filters.TryGetValue("businessId", out var businessFilter)
            && long.TryParse(businessFilter, out var businessId))
        {
            query = query.Where(p => p.BusinessId == businessId);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(p => p.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new
            {
                p.Id,
                p.FullName,
                p.Email,
                p.Phone,
                p.Role,
                p.BusinessId,
                p.Business.BusinessName,
                p.Business.OrganizationType,
                p.DateCreated
            })
            .ToListAsync(cancellationToken);

        return ApiResponse<PagedResponse<AdminMemberWithoutLoginResponse>>.Ok(new PagedResponse<AdminMemberWithoutLoginResponse>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize),
            Items = rows.Select(p => new AdminMemberWithoutLoginResponse
            {
                Id = p.Id,
                FullName = p.FullName,
                Email = p.Email,
                Phone = p.Phone,
                Role = p.Role.ToString(),
                BusinessId = p.BusinessId,
                BusinessName = p.BusinessName,
                OrganizationType = p.OrganizationType.ToString(),
                AddedAt = p.DateCreated
            }).ToList()
        });
    }

    public async Task<ApiResponse<PagedResponse<UserProfileResponse>>> GetAllAsync(PagedQueryRequest request, CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<PagedResponse<UserProfileResponse>>.Failed(
                StatusCodes.Status403Forbidden,
                "You do not have access to users",
                [new ApiError("Forbidden", "Only platform admins can view users")]);
        }

        var pageNumber = Math.Max(1, request.PageNumber);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);

        var query = unitOfWork.Query<User>()
            .Where(x => !x.IsDeleted)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim().ToLower();
            query = query.Where(x =>
                x.FullName.ToLower().Contains(search) ||
                x.EmailAddress.ToLower().Contains(search) ||
                x.PhoneNumber.ToLower().Contains(search));
        }

        if (request.Filters is not null)
        {
            if (request.Filters.TryGetValue("isActive", out var isActiveFilter) && bool.TryParse(isActiveFilter, out var isActive))
            {
                query = query.Where(x => x.IsActive == isActive);
            }
            if (request.Filters.TryGetValue("uses", out var uses) && !string.IsNullOrWhiteSpace(uses))
            {
                query = FilterByUse(query, uses.Trim());
            }
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(x => x.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new UserProfileResponse
            {
                Id = x.Id,
                FullName = x.FullName,
                EmailAddress = x.EmailAddress,
                PhoneNumber = x.PhoneNumber,
                ReferralCode = x.ReferralCode,
                IsActive = x.IsActive,
                IsEmailVerified = x.IsEmailVerified,
                ProfilePhotoUrl = x.ProfilePhotoUrl,
                MemberSince = x.DateCreated,
                DateSuspended = x.DateSuspended
            })
            .ToListAsync(cancellationToken);
        await AddUsesAsync(items, cancellationToken);

        return ApiResponse<PagedResponse<UserProfileResponse>>.Ok(new PagedResponse<UserProfileResponse>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize),
            Items = items
        });
    }

    /// <summary>"edu", "none", or an organization type: people who own or work in one.</summary>
    private IQueryable<User> FilterByUse(IQueryable<User> query, string uses)
    {
        var businesses = unitOfWork.Query<Business>().Where(b => !b.IsDeleted);
        var staff = unitOfWork.Query<Staff>().Where(s => !s.IsDeleted && s.IsActive && s.UserId != null && !s.Business.IsDeleted);
        var eduProfiles = unitOfWork.Query<EduProfile>().Where(p => !p.IsDeleted);
        var tutors = unitOfWork.Query<EduTutor>().Where(t => !t.IsDeleted);
        var organisations = unitOfWork.Query<EduOrganisation>().Where(o => !o.IsDeleted);
        var organisationStaff = unitOfWork.Query<EduOrganisationStaff>().Where(s => !s.IsDeleted && s.ApprovedAtUtc != null);
        if (uses.Equals("edu", StringComparison.OrdinalIgnoreCase))
            return query.Where(x => x.SignUpApp == EduLinks.App || eduProfiles.Any(p => p.UserId == x.Id) || tutors.Any(t => t.UserId == x.Id)
                || organisations.Any(o => o.OwnerUserId == x.Id) || organisationStaff.Any(s => s.UserId == x.Id));
        if (uses.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            var students = unitOfWork.Query<SchoolStudent>().Where(s => !s.IsDeleted && s.UserId != null);
            var guardians = unitOfWork.Query<SchoolGuardian>().Where(g => !g.IsDeleted && g.UserId != null);
            return query.Where(x => x.SignUpApp == null && !eduProfiles.Any(p => p.UserId == x.Id) && !tutors.Any(t => t.UserId == x.Id)
                && !organisations.Any(o => o.OwnerUserId == x.Id) && !organisationStaff.Any(s => s.UserId == x.Id)
                && !businesses.Any(b => b.UserId == x.Id) && !staff.Any(s => s.UserId == x.Id)
                && !students.Any(s => s.UserId == x.Id) && !guardians.Any(g => g.UserId == x.Id));
        }
        if (!Enum.TryParse<OrganizationType>(uses, true, out var type) || !Enum.IsDefined(type)) return query;
        return query.Where(x => businesses.Any(b => b.UserId == x.Id && b.OrganizationType == type)
            || staff.Any(s => s.UserId == x.Id && s.Business.OrganizationType == type));
    }

    /// <summary>What each person on the page uses AutVent for, one query per kind.</summary>
    private async Task AddUsesAsync(List<UserProfileResponse> users, CancellationToken ct)
    {
        var ids = users.Select(x => x.Id).ToList();
        var owned = await unitOfWork.Query<Business>().Where(x => ids.Contains(x.UserId) && !x.IsDeleted)
            .Select(x => new { x.UserId, x.Id, x.BusinessName, x.OrganizationType }).ToListAsync(ct);
        var jobs = await unitOfWork.Query<Staff>().Where(x => x.UserId != null && ids.Contains(x.UserId.Value) && !x.IsDeleted && x.IsActive && !x.Business.IsDeleted)
            .Select(x => new { UserId = x.UserId!.Value, x.BusinessId, x.Business.BusinessName, x.Business.OrganizationType }).ToListAsync(ct);
        var students = await unitOfWork.Query<SchoolStudent>().Where(x => x.UserId != null && ids.Contains(x.UserId.Value) && !x.IsDeleted)
            .Join(unitOfWork.Query<Business>().Where(b => !b.IsDeleted), x => x.BusinessId, b => b.Id, (x, b) => new { UserId = x.UserId!.Value, b.Id, b.BusinessName }).ToListAsync(ct);
        var guardians = await unitOfWork.Query<SchoolGuardian>().Where(x => x.UserId != null && ids.Contains(x.UserId.Value) && !x.IsDeleted)
            .Join(unitOfWork.Query<Business>().Where(b => !b.IsDeleted), x => x.BusinessId, b => b.Id, (x, b) => new { UserId = x.UserId!.Value, b.Id, b.BusinessName }).Distinct().ToListAsync(ct);
        var edu = await unitOfWork.Query<EduProfile>().Where(x => ids.Contains(x.UserId) && !x.IsDeleted)
            .Select(x => new { x.UserId, x.IsStudent, x.IsParent }).ToListAsync(ct);
        var tutors = await unitOfWork.Query<EduTutor>().Where(x => ids.Contains(x.UserId) && !x.IsDeleted).Select(x => x.UserId).ToListAsync(ct);
        var organisations = await unitOfWork.Query<EduOrganisation>().Where(x => ids.Contains(x.OwnerUserId) && !x.IsDeleted)
            .Select(x => new { x.OwnerUserId, x.Name, x.Status }).ToListAsync(ct);
        var organisationJobs = await unitOfWork.Query<EduOrganisationStaff>().Where(x => ids.Contains(x.UserId) && !x.IsDeleted && x.ApprovedAtUtc != null)
            .Join(unitOfWork.Query<EduOrganisation>().Where(o => !o.IsDeleted), x => x.OrganisationId, o => o.Id, (x, o) => new { x.UserId, o.Name }).ToListAsync(ct);
        var fromEdu = await unitOfWork.Query<User>().Where(x => ids.Contains(x.Id) && x.SignUpApp == EduLinks.App).Select(x => x.Id).ToListAsync(ct);

        foreach (var user in users)
        {
            var uses = new List<UserUseResponse>();
            var ownedIds = owned.Where(x => x.UserId == user.Id).Select(x => x.Id).ToHashSet();
            uses.AddRange(owned.Where(x => x.UserId == user.Id).Select(x => new UserUseResponse { Type = x.OrganizationType.ToString(), Name = x.BusinessName, Role = "Owner", BusinessId = x.Id }));
            // Owners often have a staff record in their own organization; say it once.
            uses.AddRange(jobs.Where(x => x.UserId == user.Id && !ownedIds.Contains(x.BusinessId)).DistinctBy(x => x.BusinessId)
                .Select(x => new UserUseResponse { Type = x.OrganizationType.ToString(), Name = x.BusinessName, Role = "Staff", BusinessId = x.BusinessId }));
            uses.AddRange(students.Where(x => x.UserId == user.Id).DistinctBy(x => x.Id).Select(x => new UserUseResponse { Type = nameof(OrganizationType.School), Name = x.BusinessName, Role = "Student", BusinessId = x.Id }));
            uses.AddRange(guardians.Where(x => x.UserId == user.Id).DistinctBy(x => x.Id).Select(x => new UserUseResponse { Type = nameof(OrganizationType.School), Name = x.BusinessName, Role = "Parent", BusinessId = x.Id }));

            var profile = edu.FirstOrDefault(x => x.UserId == user.Id);
            var roles = new List<string>();
            if (profile?.IsStudent == true) roles.Add("Student");
            if (profile?.IsParent == true) roles.Add("Parent");
            if (tutors.Contains(user.Id)) roles.Add("Tutor");
            // Registering an organisation is a choice of its own: most owners are never a student, parent or tutor.
            var eduOrganisations = organisations.Where(x => x.OwnerUserId == user.Id)
                .Select(x => new UserUseResponse { Type = "Edu", Name = x.Name, Role = EduOrganisationRoleText(x.Status) })
                .Concat(organisationJobs.Where(x => x.UserId == user.Id).Select(x => new UserUseResponse { Type = "Edu", Name = x.Name, Role = "Organisation's tutor" })).ToList();
            uses.AddRange(eduOrganisations);
            if (roles.Count > 0 || (eduOrganisations.Count == 0 && (profile is not null || fromEdu.Contains(user.Id))))
                uses.Add(new UserUseResponse { Type = "Edu", Role = roles.Count > 0 ? string.Join(", ", roles) : null });
            user.Uses = uses;
        }
    }

    private static string EduOrganisationRoleText(string status) => status switch
    {
        EduOrganisationStatus.Applied => "Organisation, waiting for approval",
        EduOrganisationStatus.Rejected => "Organisation, not approved",
        EduOrganisationStatus.Suspended => "Organisation, suspended",
        _ => "Organisation",
    };

    public async Task<ApiResponse<bool>> ActivateAsync(long id, long userId, CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status403Forbidden,
                "You do not have access to activate users",
                [new ApiError("Forbidden", "Only platform admins can activate users", nameof(id))]);
        }

        var user = await unitOfWork.Query<User>()
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (user is null)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status404NotFound,
                "User not found",
                [new ApiError("UserNotFound", "No user found for this id", nameof(id))]);
        }

        if (user.IsActive)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status400BadRequest,
                "User is already active",
                [new ApiError("AlreadyActive", "This user is already active", nameof(id))]);
        }

        user.IsActive = true;
        user.DateSuspended = null;
        user.UpdatedBy = SystemActor;
        user.DateUpdated = DateTime.UtcNow;

        unitOfWork.Update(user);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.UserProfileUpdated,
            nameof(User),
            $"User '{user.EmailAddress}' activated.",
            entityId: user.Id,
            cancellationToken: cancellationToken);

        await notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = user.Id,
            Type = NotificationType.General,
            Title = "User Activated",
            Message = "Your account has been activated.",
            ActionUrl = "/profile"
        }, cancellationToken);

        return ApiResponse<bool>.Ok(true, "User activated successfully");
    }

    public async Task<ApiResponse<bool>> DeactivateAsync(long id, long userId, CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status403Forbidden,
                "You do not have access to deactivate users",
                [new ApiError("Forbidden", "Only platform admins can deactivate users", nameof(id))]);
        }

        var user = await unitOfWork.Query<User>()
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (user is null)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status404NotFound,
                "User not found",
                [new ApiError("UserNotFound", "No user found for this id", nameof(id))]);
        }

        if (!user.IsActive)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status400BadRequest,
                "User is already inactive",
                [new ApiError("AlreadyInactive", "This user is already inactive", nameof(id))]);
        }

        var blocked = await adminProtection.BlockIfProtectedAsync<bool>(user, "suspended", cancellationToken);
        if (blocked is not null) return blocked;

        user.IsActive = false;
        user.DateSuspended = DateTime.UtcNow;
        user.UpdatedBy = SystemActor;
        user.DateUpdated = DateTime.UtcNow;

        unitOfWork.Update(user);
        await RefreshTokenRevocation.RevokeAllForUserAsync(unitOfWork, user.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.UserProfileUpdated,
            nameof(User),
            $"User '{user.EmailAddress}' deactivated.",
            entityId: user.Id,
            cancellationToken: cancellationToken);

        await notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = user.Id,
            Type = NotificationType.General,
            Title = "User Deactivated",
            Message = "Your account has been deactivated.",
            ActionUrl = "/profile"
        }, cancellationToken);

        return ApiResponse<bool>.Ok(true, "User deactivated successfully");
    }
}
