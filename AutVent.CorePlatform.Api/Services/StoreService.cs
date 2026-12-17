using AutVent.CorePlatform.Api.Common.Validation;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public sealed class StoreService(
    IUnitOfWork unitOfWork,
    IAuditLogService auditLogService,
    INotificationService notificationService,
    IAccessContext accessContext,
    IPermissionAccessService permissionAccess) : IStoreService
{
    private const string SystemActor = "system";

    public async Task<ApiResponse<CreateStoreResponse>> CreateAsync(CreateStoreRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var storeName = request.Name.Trim();
        var normalizedEmail = request.EmailAddress.Trim().ToLowerInvariant();
        var normalizedPhone = request.PhoneNumber.Trim();
        var now = DateTime.UtcNow;

        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.Id == request.BusinessId, cancellationToken);

        if (business is null)
        {
            return ApiResponse<CreateStoreResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Business not found",
                [new ApiError("BusinessNotFound", "No business found for this id", nameof(request.BusinessId))]);
        }

        if (!accessContext.IsPlatformAdmin && business.UserId != userId)
        {
            return ApiResponse<CreateStoreResponse>.Failed(
                StatusCodes.Status409Conflict,
                "Business does not belong to the current user",
                [new ApiError("UnauthorizedBusiness", "The business does not belong to the current user", nameof(request.BusinessId))]);
        }

        var storeNameExists = await unitOfWork.Query<Store>()
            .AnyAsync(x => x.Name.ToLower() == storeName.ToLower() && x.BusinessId == business.Id, cancellationToken);

        if (storeNameExists)
        {
            return ApiResponse<CreateStoreResponse>.Failed(
                StatusCodes.Status409Conflict,
                "Store name already exists for this business",
                [new ApiError("DuplicateStoreName", "Store name already exists for this business", nameof(request.Name))]);
        }

        var storeCategory = await unitOfWork.Query<StoreCategory>()
            .FirstOrDefaultAsync(x => x.Id == request.StoreCategoryId, cancellationToken);

        if (storeCategory == null)
        {
            return ApiResponse<CreateStoreResponse>.Failed(
                StatusCodes.Status409Conflict,
                "Store category doesn't exists",
                [new ApiError("InvalidStoreCategory", "Store category doesn't exists", nameof(request.StoreCategoryId))]);
        }

        // Validate store limit based on subscription
        var activeSubscription = await unitOfWork.Query<BusinessSubscription>()
            .Include(x => x.SubscriptionPlan)
            .Where(x => x.BusinessId == business.Id && x.IsActive && !x.IsDeleted)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (activeSubscription?.SubscriptionPlan?.MaxStores.HasValue == true)
        {
            var currentStoreCount = await unitOfWork.Query<Store>()
                .CountAsync(x => x.BusinessId == business.Id && x.IsActive && !x.IsDeleted, cancellationToken);

            if (currentStoreCount >= activeSubscription.SubscriptionPlan.MaxStores)
            {
                return ApiResponse<CreateStoreResponse>.Failed(
                    StatusCodes.Status409Conflict,
                    $"Store limit of {activeSubscription.SubscriptionPlan.MaxStores} has been reached for this subscription",
                    [new ApiError("StoreLimitExceeded", $"Cannot create more than {activeSubscription.SubscriptionPlan.MaxStores} stores with the current subscription plan", nameof(request.BusinessId))]);
            }
        }

        var store = new Store
        {
            Name = storeName,
            EmailAddress = normalizedEmail,
            PhoneNumber = normalizedPhone,
            Address = request.Address?.Trim(),
            City = request.City?.Trim(),
            State = request.State?.Trim(),
            Country = request.Country?.Trim(),
            BusinessId = business.Id,
            StoreCategoryId = storeCategory.Id,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };

        await unitOfWork.CreateAsync(store, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.StoreCreated,
            nameof(Store),
            $"Store '{store.Name}' created.",
            businessId: store.BusinessId,
            entityId: store.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<CreateStoreResponse>.Created(MapToResponse(store, storeCategory.Name, null, []), "Store created successfully");
    }

    public async Task<ApiResponse<CreateStoreResponse>> GetByIdAsync(long id, long userId, CancellationToken cancellationToken = default)
    {
        var store = await unitOfWork.Query<Store>()
            .Include(x => x.Business)
            .Include(x => x.StoreCategory)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (store is null)
        {
            return ApiResponse<CreateStoreResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Store not found",
                [new ApiError("StoreNotFound", "No store found for this id", nameof(id))]);
        }

        if (!accessContext.IsPlatformAdmin && store.Business.UserId != userId)
        {
            return ApiResponse<CreateStoreResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "You do not have access to this store",
                [new ApiError("UnauthorizedStore", "This store does not belong to your business", nameof(id))]);
        }

        var bankAccounts = await GetBankAccountsAsync(store.BusinessId, cancellationToken);
        return ApiResponse<CreateStoreResponse>.Ok(MapToResponse(store, store.StoreCategory.Name, store.Business.LogoUrl, bankAccounts));
    }

    public async Task<ApiResponse<PagedResponse<CreateStoreResponse>>> GetAllAsync(PagedQueryRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var pageNumber = Math.Max(1, request.PageNumber);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);

        var query = unitOfWork.Query<Store>()
            .Include(x => x.Business)
            .Include(x => x.StoreCategory)
            .Where(x => !x.IsDeleted)
            .AsQueryable();

        if (!accessContext.IsPlatformAdmin)
        {
            // Staff need to see the stores they work in to pick one.
            var staffStores = permissionAccess.StaffStoreIds(userId, "pos.access", "pos.sales_history", "inventory.view");
            query = query.Where(x => x.Business.UserId == userId || staffStores.Contains(x.Id));
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim().ToLower();
            query = query.Where(x =>
                x.Name.ToLower().Contains(search) ||
                x.EmailAddress.ToLower().Contains(search) ||
                x.PhoneNumber.ToLower().Contains(search) ||
                x.StoreCategory.Name.ToLower().Contains(search));
        }

        if (request.Filters is not null)
        {
            if (request.Filters.TryGetValue("businessId", out var businessIdFilter) && long.TryParse(businessIdFilter, out var businessId))
            {
                query = query.Where(x => x.BusinessId == businessId);
            }

            if (request.Filters.TryGetValue("storeCategory", out var categoryFilter) && !string.IsNullOrWhiteSpace(categoryFilter))
            {
                var category = categoryFilter.Trim().ToLower();
                query = query.Where(x => x.StoreCategory.Name.ToLower() == category);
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
            .Select(x => new CreateStoreResponse
            {
                StoreId = x.Id,
                BusinessId = x.BusinessId,
                Name = x.Name,
                StoreCategory = x.StoreCategory.Name,
                EmailAddress = x.EmailAddress,
                PhoneNumber = x.PhoneNumber,
                Address = x.Address,
                City = x.City,
                State = x.State,
                Country = x.Country,
                LogoUrl = x.Business.LogoUrl
            })
            .ToListAsync(cancellationToken);

        var paged = new PagedResponse<CreateStoreResponse>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize),
            Items = items
        };

        return ApiResponse<PagedResponse<CreateStoreResponse>>.Ok(paged);
    }

    private static CreateStoreResponse MapToResponse(Store store, string storeCategory, string? logoUrl, List<BankAccountResponse> bankAccounts) => new()
    {
        StoreId = store.Id,
        BusinessId = store.BusinessId,
        Name = store.Name,
        StoreCategory = storeCategory,
        EmailAddress = store.EmailAddress,
        PhoneNumber = store.PhoneNumber,
        Address = store.Address,
        City = store.City,
        State = store.State,
        Country = store.Country,
        LogoUrl = logoUrl,
        BankAccounts = bankAccounts
    };

    private async Task<List<BankAccountResponse>> GetBankAccountsAsync(long businessId, CancellationToken cancellationToken)
    {
        return await unitOfWork.Query<BusinessBankAccount>()
            .Where(b => b.BusinessId == businessId && !b.IsDeleted)
            .OrderByDescending(b => b.IsDefault)
            .ThenBy(b => b.Id)
            .Select(b => new BankAccountResponse
            {
                Id = b.Id,
                BankName = b.BankName,
                AccountNumber = b.AccountNumber,
                AccountName = b.AccountName,
                SortCode = b.SortCode,
                UnitId = b.UnitId,
                EventId = b.EventId,
                IsDefault = b.IsDefault,
                IsActive = b.IsActive,
                BusinessId = b.BusinessId
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<ApiResponse<CreateStoreResponse>> UpdateAsync(long id, UpdateStoreRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var store = await unitOfWork.Query<Store>()
            .Include(x => x.Business)
            .Include(x => x.StoreCategory)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (store is null)
            return ApiResponse<CreateStoreResponse>.Failed(StatusCodes.Status404NotFound, "Store not found",
                [new ApiError("StoreNotFound", "No store found for this id", nameof(id))]);

        if (!accessContext.IsPlatformAdmin && store.Business.UserId != userId)
            return ApiResponse<CreateStoreResponse>.Failed(StatusCodes.Status403Forbidden, "You do not have access to this store",
                [new ApiError("UnauthorizedStore", "This store does not belong to your business", nameof(id))]);

        if (request.Name is not null)
        {
            var nameTaken = await unitOfWork.Query<Store>()
                .AnyAsync(x => x.Name.ToLower() == request.Name.Trim().ToLower() && x.BusinessId == store.BusinessId && x.Id != id, cancellationToken);
            if (nameTaken)
                return ApiResponse<CreateStoreResponse>.Failed(StatusCodes.Status409Conflict, "Store name already in use",
                    [new ApiError("DuplicateStoreName", "Another store in this business already has that name", nameof(request.Name))]);
            store.Name = request.Name.Trim();
        }

        if (request.StoreCategoryId.HasValue)
        {
            var category = await unitOfWork.Query<StoreCategory>()
                .FirstOrDefaultAsync(x => x.Id == request.StoreCategoryId.Value, cancellationToken);
            if (category is null)
                return ApiResponse<CreateStoreResponse>.Failed(StatusCodes.Status400BadRequest, "Store category not found",
                    [new ApiError("InvalidStoreCategory", "Store category not found", nameof(request.StoreCategoryId))]);
            store.StoreCategoryId = category.Id;
            store.StoreCategory = category;
        }

        if (request.EmailAddress is not null) store.EmailAddress = request.EmailAddress.Trim().ToLowerInvariant();
        if (request.PhoneNumber is not null)  store.PhoneNumber  = request.PhoneNumber.Trim();
        // Null keeps the saved value; blank clears these optional fields.
        if (request.Address is not null)      store.Address      = OptionalText.Clean(request.Address);
        if (request.City is not null)         store.City         = OptionalText.Clean(request.City);
        if (request.State is not null)        store.State        = OptionalText.Clean(request.State);
        if (request.Country is not null)      store.Country      = OptionalText.Clean(request.Country);

        store.UpdatedBy = SystemActor;
        store.DateUpdated = DateTime.UtcNow;

        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.StoreUpdated,
            nameof(Store),
            $"Store '{store.Name}' updated.",
            businessId: store.BusinessId,
            entityId: store.Id,
            cancellationToken: cancellationToken);

        await notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = userId,
            BusinessId = store.BusinessId,
            StoreId = store.Id,
            Type = NotificationType.General,
            Title = "Store Updated",
            Message = $"Store {store.Name} was updated successfully.",
            ActionUrl = $"/stores/{store.Id}"
        }, cancellationToken);

        var bankAccounts = await GetBankAccountsAsync(store.BusinessId, cancellationToken);
        return ApiResponse<CreateStoreResponse>.Ok(MapToResponse(store, store.StoreCategory.Name, store.Business.LogoUrl, bankAccounts), "Store updated successfully");
    }

    public async Task<ApiResponse<bool>> DeactivateAsync(long id, long userId, CancellationToken cancellationToken = default)
    {
        var store = await unitOfWork.Query<Store>()
            .Include(x => x.Business)
            .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);

        if (store is null)
            return ApiResponse<bool>.Failed(StatusCodes.Status404NotFound, "Store not found",
                [new ApiError("StoreNotFound", "No store found for this id", nameof(id))]);

        if (!accessContext.IsPlatformAdmin && store.Business.UserId != userId)
            return ApiResponse<bool>.Failed(StatusCodes.Status403Forbidden, "You do not have access to this store",
                [new ApiError("UnauthorizedStore", "This store does not belong to your business", nameof(id))]);

        if (!store.IsActive)
            return ApiResponse<bool>.Failed(StatusCodes.Status400BadRequest, "Store is already inactive",
                [new ApiError("AlreadyInactive", "This store is already deactivated", nameof(id))]);

        store.IsActive = false;
        store.UpdatedBy = SystemActor;
        store.DateUpdated = DateTime.UtcNow;

        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            userId,
            AuditAction.StoreDeactivated,
            nameof(Store),
            $"Store '{store.Name}' was deactivated.",
            businessId: store.BusinessId,
            entityId: store.Id,
            cancellationToken: cancellationToken);

        await notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = userId,
            BusinessId = store.BusinessId,
            StoreId = store.Id,
            Type = NotificationType.General,
            Title = "Store Deactivated",
            Message = $"Store {store.Name} was deactivated.",
            ActionUrl = $"/stores/{store.Id}"
        }, cancellationToken);

        return ApiResponse<bool>.Ok(true, "Store deactivated successfully");
    }
}
