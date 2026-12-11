using AutVent.CorePlatform.Api.Common.Validation;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>How a workspace is being created. Signup uses the defaults; the admin portal can relax them.</summary>
/// <param name="AllowUnofferedType">Admins may create any workspace type, even ones not open for signup yet.</param>
/// <param name="SendWelcomeEmail">False when the caller sends its own email (e.g. the admin's sign-in details).</param>
public sealed record BusinessCreateOptions(bool AllowUnofferedType = false, bool SendWelcomeEmail = true);

public sealed class BusinessService(IUnitOfWork unitOfWork, IEmailProvider emailProvider, IOptions<EmailOptions> emailOptions, IOptions<AppOptions> appOptions, IAuditLogService auditLogService, INotificationService notificationService, IAccessContext accessContext, IPlatformSettingsService platformSettings, ILogger<BusinessService> logger) : IBusinessService
{
    private const string SystemActor = "system";

    public Task<ApiResponse<CreateBusinessResponse>> CreateAsync(CreateBusinessRequest request, long userId, CancellationToken cancellationToken = default) =>
        CreateAsync(request, userId, new BusinessCreateOptions(), cancellationToken);

    public async Task<ApiResponse<CreateBusinessResponse>> CreateAsync(CreateBusinessRequest request, long userId, BusinessCreateOptions options, CancellationToken cancellationToken = default)
    {
        var businessName = request.Name.Trim();
        var now = DateTime.UtcNow;

        var user = await unitOfWork.Query<User>()
            .FirstOrDefaultAsync(x => x.Id == userId, cancellationToken);

        if (user is null)
        {
            return ApiResponse<CreateBusinessResponse>.Failed(
                StatusCodes.Status404NotFound,
                "User not found",
                [new ApiError("UserNotFound", "No user found for this id", "userId")]);
        }

        if (!user.IsActive)
        {
            return ApiResponse<CreateBusinessResponse>.Failed(
                StatusCodes.Status409Conflict,
                "User email is not verified",
                [new ApiError("UserNotVerified", "Verify user email before creating business", "userId")]);
        }

        var businessExists = await unitOfWork.Query<Business>()
            .AnyAsync(x => x.UserId == userId, cancellationToken);

        if (businessExists)
        {
            return ApiResponse<CreateBusinessResponse>.Failed(
                StatusCodes.Status409Conflict,
                "Business already exists for this user",
                [new ApiError("DuplicateBusiness", "Business already exists for this user", nameof(request.Name))]);
        }

        var organizationType = request.OrganizationType ?? OrganizationType.Business;
        var platform = await platformSettings.GetConfigAsync(cancellationToken);

        // Only types open for signup, unless an admin is creating it. Requests that name no type are
        // the older store-business clients (the desktop app), which keep working.
        if (request.OrganizationType is { } picked && !options.AllowUnofferedType && !platform.OfferedTypes.Contains(picked))
        {
            return ApiResponse<CreateBusinessResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "This kind of workspace isn't open for signup yet",
                [new ApiError("TypeNotOffered", "Pick one of the workspace types offered at signup", nameof(request.OrganizationType))]);
        }

        BusinessIndustry? industry = null;
        if (request.IndustryId is > 0)
        {
            industry = await unitOfWork.Query<BusinessIndustry>()
                .FirstOrDefaultAsync(x => x.Id == request.IndustryId.Value, cancellationToken);
            if (industry is null)
            {
                return ApiResponse<CreateBusinessResponse>.Failed(
                    StatusCodes.Status400BadRequest,
                    "Industry does not exist",
                    [new ApiError("InvalidIndustry", "Industry does not exist", nameof(request.IndustryId))]);
            }
        }
        else
        {
            industry = await unitOfWork.Query<BusinessIndustry>()
                .OrderBy(x => x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (industry is null)
            {
                return ApiResponse<CreateBusinessResponse>.Failed(
                    StatusCodes.Status500InternalServerError,
                    "No industries are configured",
                    [new ApiError("MissingIndustries", "Seed business industries before creating an organization", nameof(request.IndustryId))]);
            }
        }

        StaffRange? staffRange = null;
        if (request.StaffRangeId is > 0)
        {
            staffRange = await unitOfWork.Query<StaffRange>()
                .FirstOrDefaultAsync(x => x.Id == request.StaffRangeId.Value, cancellationToken);
            if (staffRange is null)
            {
                return ApiResponse<CreateBusinessResponse>.Failed(
                    StatusCodes.Status400BadRequest,
                    "Invalid staff range",
                    [new ApiError("InvalidStaffRange", "Staff range not found", nameof(request.StaffRangeId))]);
            }
        }
        else
        {
            staffRange = await unitOfWork.Query<StaffRange>()
                .OrderBy(x => x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (staffRange is null)
            {
                return ApiResponse<CreateBusinessResponse>.Failed(
                    StatusCodes.Status500InternalServerError,
                    "No staff ranges are configured",
                    [new ApiError("MissingStaffRanges", "Seed staff ranges before creating an organization", nameof(request.StaffRangeId))]);
            }
        }

        var business = new Business
        {
            BusinessName = businessName,
            OrganizationType = organizationType,
            LogoUrl = request.LogoUrl?.Trim(),
            Email = request.Email?.Trim().ToLowerInvariant(),
            PhoneNumber = request.PhoneNumber?.Trim(),
            Website = request.Website?.Trim(),
            Address = request.Address?.Trim(),
            City = request.City?.Trim(),
            State = request.State?.Trim(),
            Country = request.Country?.Trim(),
            Category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim(),
            // null keeps the type's defaults; otherwise only what the owner picked.
            EnabledModulesJson = request.EnabledModules is null
                ? null
                : BusinessModulesJson.Serialize(request.EnabledModules),
            StaffRangeId = staffRange.Id,
            UserId = user.Id,
            BusinessIndustry = industry,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };

        await unitOfWork.CreateAsync(business, cancellationToken);

        var ownerRole = await unitOfWork.Query<Role>()
            .FirstOrDefaultAsync(x => x.Name.ToLower() == "owner" && x.BusinessId == null, cancellationToken);
        if (ownerRole is not null)
        {
            // Someone who joined another workspace as a member and now sets up their own.
            if (user.RoleId != ownerRole.Id)
            {
                user.RoleId = ownerRole.Id;
                user.DateUpdated = now;
                user.UpdatedBy = SystemActor;
                unitOfWork.Update(user);
            }

            await unitOfWork.CreateAsync(new Staff
            {
                FullName = user.FullName.Trim(),
                EmailAddress = user.EmailAddress.Trim().ToLowerInvariant(),
                PhoneNumber = user.PhoneNumber?.Trim(),
                Business = business,
                RoleId = ownerRole.Id,
                UserId = user.Id,
                HasAccessToAllStores = true,
                InviteStatus = "Accepted",
                Notes = "Business owner",
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = now
            }, cancellationToken);
        }

        var starterPlan = await unitOfWork.Query<SubscriptionPlanDefinition>()
            .FirstAsync(x => x.Plan == nameof(SubscriptionPlan.Starter), cancellationToken);

        var subscription = new BusinessSubscription
        {
            Business = business,
            SubscriptionPlanId = starterPlan.Id,
            Status = SubscriptionStatus.Trial,
            TrialStartDate = now,
            TrialEndDate = now.AddDays(platform.TrialDays),
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };
        await unitOfWork.CreateAsync(subscription, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await ProductCategoryService.MapDefaultsToBusinessAsync(unitOfWork, business.Id, cancellationToken);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.BusinessCreated,
            nameof(Business),
            $"Business '{businessName}' created.",
            businessId: business.Id,
            entityId: business.Id,
            cancellationToken: cancellationToken);

        await notificationService.CreateAsync(
            new CreateNotificationRequest
            {
                UserId = userId,
                BusinessId = business.Id,
                Type = NotificationType.General,
                Title = "Business Created",
                Message = $"Business '{business.BusinessName}' was created successfully.",
                ActionUrl = "/business"
            },
            cancellationToken);

        // After everything is saved, so the email can quote the real trial end date and a send
        // failure can never undo the signup.
        if (options.SendWelcomeEmail)
        try
        {
            var dashboardLink = (appOptions.Value.FrontendBaseUrl ?? string.Empty).TrimEnd('/') + "/dashboard";
            await emailProvider.SendAsync(
                EmailTemplates.BusinessWelcome(
                    user.EmailAddress,
                    user.FullName,
                    businessName,
                    organizationType,
                    starterPlan.Name,
                    subscription.TrialEndDate,
                    dashboardLink,
                    emailOptions),
                cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Welcome email for business {BusinessId} could not be sent.", business.Id);
        }

        var response = MapToResponse(business, industry.Name, staffRange.Name);
        return ApiResponse<CreateBusinessResponse>.Created(response, "Organization created successfully");
    }

    public async Task<ApiResponse<CreateBusinessResponse>> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<CreateBusinessResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "Platform admin access required",
                [new ApiError("Forbidden", "Only platform admins can look up businesses by id", nameof(id))]);
        }

        var business = await unitOfWork.Query<Business>()
            .Include(x => x.BusinessIndustry)
            .Include(x => x.StaffRange)
            .Include(x => x.User)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (business is null)
        {
            return ApiResponse<CreateBusinessResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Business not found",
                [new ApiError("BusinessNotFound", "No business found for this id", nameof(id))]);
        }

        return ApiResponse<CreateBusinessResponse>.Ok(await MapDetailsToResponseAsync(business, cancellationToken));
    }

    public async Task<ApiResponse<CreateBusinessResponse>> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default)
    {
        // The workspace they own, else the one they're active staff in (the access checks use the
        // same rule). Without the fallback, invited staff were sent to onboarding after signing in.
        var businessId = await unitOfWork.Query<Business>()
            .Where(x => x.UserId == userId && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken)
            ?? await unitOfWork.Query<Staff>()
                .Where(x => x.UserId == userId && !x.IsDeleted && x.IsActive && x.Business != null && !x.Business.IsDeleted)
                .OrderBy(x => x.Id)
                .Select(x => (long?)x.BusinessId)
                .FirstOrDefaultAsync(cancellationToken);

        var business = businessId is null
            ? null
            : await unitOfWork.Query<Business>()
                .Include(x => x.BusinessIndustry)
                .Include(x => x.StaffRange)
                .Include(x => x.User)
                .FirstOrDefaultAsync(x => x.Id == businessId.Value, cancellationToken);

        if (business is null)
        {
            return ApiResponse<CreateBusinessResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Business not found",
                [new ApiError("BusinessNotFound", "No business found for this user", nameof(userId))]);
        }

        return ApiResponse<CreateBusinessResponse>.Ok(await MapDetailsToResponseAsync(business, cancellationToken));
    }

    public async Task<ApiResponse<CreateBusinessResponse>> UpdateAsync(long id, UpdateBusinessRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var business = await unitOfWork.Query<Business>()
            .Include(x => x.BusinessIndustry)
            .Include(x => x.StaffRange)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (business is null)
        {
            return ApiResponse<CreateBusinessResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Business not found",
                [new ApiError("BusinessNotFound", "No business found for this id", nameof(id))]);
        }

        if (!accessContext.IsPlatformAdmin && business.UserId != userId)
        {
            return ApiResponse<CreateBusinessResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "You do not have access to this business",
                [new ApiError("UnauthorizedBusiness", "This business does not belong to your account", nameof(id))]);
        }

        if (request.Name is not null)
            business.BusinessName = request.Name.Trim();

        if (request.OrganizationType.HasValue)
            business.OrganizationType = request.OrganizationType.Value;

        if (request.IndustryId.HasValue)
        {
            var industry = await unitOfWork.Query<BusinessIndustry>()
                .FirstOrDefaultAsync(x => x.Id == request.IndustryId.Value, cancellationToken);

            if (industry is null)
            {
                return ApiResponse<CreateBusinessResponse>.Failed(
                    StatusCodes.Status400BadRequest,
                    "Industry not found",
                    [new ApiError("InvalidIndustry", "Industry not found", nameof(request.IndustryId))]);
            }

            business.BusinessIndustryId = industry.Id;
            business.BusinessIndustry = industry;
        }

        if (request.StaffRangeId.HasValue)
        {
            var staffRange = await unitOfWork.Query<StaffRange>()
                .FirstOrDefaultAsync(x => x.Id == request.StaffRangeId.Value, cancellationToken);

            if (staffRange is null)
            {
                return ApiResponse<CreateBusinessResponse>.Failed(
                    StatusCodes.Status400BadRequest,
                    "Staff range not found",
                    [new ApiError("InvalidStaffRange", "Staff range not found", nameof(request.StaffRangeId))]);
            }

            business.StaffRangeId = staffRange.Id;
            business.StaffRange = staffRange;
        }

        // Null keeps the saved value; blank clears it.
        if (request.LogoUrl is not null) business.LogoUrl = OptionalText.Clean(request.LogoUrl);
        if (request.Email is not null) business.Email = OptionalText.Clean(request.Email)?.ToLowerInvariant();
        if (request.PhoneNumber is not null) business.PhoneNumber = OptionalText.Clean(request.PhoneNumber);
        if (request.Website is not null) business.Website = OptionalText.Clean(request.Website);
        if (request.Address is not null) business.Address = OptionalText.Clean(request.Address);
        if (request.City is not null) business.City = OptionalText.Clean(request.City);
        if (request.State is not null) business.State = OptionalText.Clean(request.State);
        if (request.Country is not null) business.Country = OptionalText.Clean(request.Country);
        if (request.Category is not null)
            business.Category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();

        business.UpdatedBy = SystemActor;
        business.DateUpdated = DateTime.UtcNow;

        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.BusinessUpdated,
            nameof(Business),
            $"Business '{business.BusinessName}' updated.",
            businessId: business.Id,
            entityId: business.Id,
            cancellationToken: cancellationToken);

        await notificationService.CreateAsync(
            new CreateNotificationRequest
            {
                UserId = userId,
                BusinessId = business.Id,
                Type = NotificationType.General,
                Title = "Business Updated",
                Message = $"Business '{business.BusinessName}' details were updated.",
                ActionUrl = "/business"
            },
            cancellationToken);

        return ApiResponse<CreateBusinessResponse>.Ok(
            MapToResponse(business, business.BusinessIndustry.Name, business.StaffRange.Name),
            "Business updated successfully");
    }

    public async Task<ApiResponse<PagedResponse<CreateBusinessResponse>>> GetAllAsync(PagedQueryRequest request, CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<PagedResponse<CreateBusinessResponse>>.Failed(
                StatusCodes.Status403Forbidden,
                "Platform admin access required",
                [new ApiError("Forbidden", "Only platform admins can list all businesses", null)]);
        }

        var pageNumber = Math.Max(1, request.PageNumber);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);

        var query = unitOfWork.Query<Business>()
            .Include(x => x.BusinessIndustry)
            .Include(x => x.StaffRange)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim().ToLower();
            query = query.Where(x =>
                x.BusinessName.ToLower().Contains(search) ||
                x.StaffRange.Name.ToLower().Contains(search) ||
                x.BusinessIndustry.Name.ToLower().Contains(search));
        }

        if (request.Filters is not null)
        {
            if (request.Filters.TryGetValue("userId", out var userIdFilter) && long.TryParse(userIdFilter, out var userId))
            {
                query = query.Where(x => x.UserId == userId);
            }

            if (request.Filters.TryGetValue("industry", out var industry) && !string.IsNullOrWhiteSpace(industry))
            {
                var industryFilter = industry.Trim().ToLower();
                query = query.Where(x => x.BusinessIndustry.Name.ToLower() == industryFilter);
            }

            if (request.Filters.TryGetValue("staffRange", out var staffRange) && !string.IsNullOrWhiteSpace(staffRange))
            {
                var staffRangeFilter = staffRange.Trim().ToLower();
                query = query.Where(x => x.StaffRange.Name.ToLower() == staffRangeFilter);
            }

            if (request.Filters.TryGetValue("isActive", out var isActiveFilter) && bool.TryParse(isActiveFilter, out var isActive))
            {
                query = query.Where(x => x.IsActive == isActive);
            }
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(x => x.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new CreateBusinessResponse
            {
                BusinessId = x.Id,
                Name = x.BusinessName,
                OrganizationType = x.OrganizationType,
                Industry = x.BusinessIndustry.Name,
                StaffRange = x.StaffRange.Name,
                LogoUrl = x.LogoUrl,
                Email = x.Email,
                PhoneNumber = x.PhoneNumber,
                Website = x.Website,
                Address = x.Address,
                City = x.City,
                State = x.State,
                Country = x.Country,
                Category = x.Category,
                IsActive = x.IsActive,
                DateSuspended = x.DateSuspended,
                EnabledModules = BusinessModulesJson.Deserialize(x.EnabledModulesJson),
                AccessForce = x.AccessForce,
                Owner = new UserProfileResponse
                {
                    Id = x.User.Id,
                    FullName = x.User.FullName,
                    EmailAddress = x.User.EmailAddress,
                    PhoneNumber = x.User.PhoneNumber,
                    ReferralCode = x.User.ReferralCode,
                    IsActive = x.User.IsActive,
                    ProfilePhotoUrl = x.User.ProfilePhotoUrl,
                    MemberSince = x.User.DateCreated,
                    DateSuspended = x.User.DateSuspended
                }
            })
            .ToListAsync(cancellationToken);

        var paged = new PagedResponse<CreateBusinessResponse>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize),
            Items = items
        };

        return ApiResponse<PagedResponse<CreateBusinessResponse>>.Ok(paged);
    }

    private async Task<CreateBusinessResponse> MapDetailsToResponseAsync(Business business, CancellationToken cancellationToken)
    {
        return new CreateBusinessResponse
        {
            BusinessId = business.Id,
            Name = business.BusinessName,
            OrganizationType = business.OrganizationType,
            Industry = business.BusinessIndustry.Name,
            StaffRange = business.StaffRange.Name,
            LogoUrl = business.LogoUrl,
            Email = business.Email,
            PhoneNumber = business.PhoneNumber,
            Website = business.Website,
            Address = business.Address,
            City = business.City,
            State = business.State,
            Country = business.Country,
            Category = business.Category,
            IsActive = business.IsActive,
            DateSuspended = business.DateSuspended,
            EnabledModules = BusinessModulesJson.Deserialize(business.EnabledModulesJson),
            AccessForce = business.AccessForce,
            Owner = business.User is null ? null : new UserProfileResponse
            {
                Id = business.User.Id,
                FullName = business.User.FullName,
                EmailAddress = business.User.EmailAddress,
                PhoneNumber = business.User.PhoneNumber,
                ReferralCode = business.User.ReferralCode,
                IsActive = business.User.IsActive,
                ProfilePhotoUrl = business.User.ProfilePhotoUrl,
                MemberSince = business.User.DateCreated,
                DateSuspended = business.User.DateSuspended
            }
        };
    }

    private static CreateBusinessResponse MapToResponse(Business business, string industry, string staffRange) => new()
    {
        BusinessId = business.Id,
        Name = business.BusinessName,
        OrganizationType = business.OrganizationType,
        Industry = industry,
        StaffRange = staffRange,
        LogoUrl = business.LogoUrl,
        Email = business.Email,
        PhoneNumber = business.PhoneNumber,
        Website = business.Website,
        Address = business.Address,
        City = business.City,
        State = business.State,
        Country = business.Country,
        Category = business.Category,
        IsActive = business.IsActive,
        DateSuspended = business.DateSuspended,
        EnabledModules = BusinessModulesJson.Deserialize(business.EnabledModulesJson),
        AccessForce = business.AccessForce
    };
}
