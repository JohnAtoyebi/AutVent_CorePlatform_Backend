using System.Text;
using System.Text.RegularExpressions;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public sealed class SubscriptionPlanService(IUnitOfWork unitOfWork) : ISubscriptionPlanService
{
    public async Task<ApiResponse<PagedResponse<SubscriptionPlanResponse>>> GetAllAsync(PagedQueryRequest request, CancellationToken cancellationToken = default)
    {
        var pageNumber = Math.Max(1, request.PageNumber);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);

        var query = unitOfWork.Query<SubscriptionPlanDefinition>()
            .Where(x => !x.IsDeleted)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim().ToLower();
            query = query.Where(x =>
                x.Name.ToLower().Contains(search) ||
                x.Plan.ToLower().Contains(search) ||
                (x.Description != null && x.Description.ToLower().Contains(search)));
        }

        if (request.Filters is not null &&
            request.Filters.TryGetValue("isActive", out var isActiveFilter) &&
            bool.TryParse(isActiveFilter, out var isActive))
        {
            query = query.Where(x => x.IsActive == isActive);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        query = request.SortBy?.ToLower() switch
        {
            "oldest" => query.OrderBy(x => x.Id),
            "price" or "monthlyprice" => query.OrderBy(x => x.MonthlyPrice),
            _ => query.OrderBy(x => x.MonthlyPrice).ThenBy(x => x.Id)
        };

        var items = await query
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new SubscriptionPlanResponse
            {
                Id = x.Id,
                Plan = x.Plan,
                Name = x.Name,
                Description = x.Description,
                MonthlyPrice = x.MonthlyPrice,
                AnnualPrice = x.AnnualPrice,
                MaxStores = x.MaxStores,
                MaxStaff = x.MaxStaff,
                MaxProducts = x.MaxProducts,
                MaxPeople = x.MaxPeople,
                MaxVirtualAccounts = x.MaxVirtualAccounts,
                MaxRecurringDues = x.MaxRecurringDues,
                IsActive = x.IsActive
            })
            .ToListAsync(cancellationToken);

        var paged = new PagedResponse<SubscriptionPlanResponse>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize),
            Items = items
        };

        return ApiResponse<PagedResponse<SubscriptionPlanResponse>>.Ok(paged);
    }

    public async Task<ApiResponse<SubscriptionPlanResponse>> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        var plan = await unitOfWork.Query<SubscriptionPlanDefinition>()
            .Where(x => x.Id == id && !x.IsDeleted)
            .Select(x => new SubscriptionPlanResponse
            {
                Id = x.Id,
                Plan = x.Plan,
                Name = x.Name,
                Description = x.Description,
                MonthlyPrice = x.MonthlyPrice,
                AnnualPrice = x.AnnualPrice,
                MaxStores = x.MaxStores,
                MaxStaff = x.MaxStaff,
                MaxProducts = x.MaxProducts,
                MaxPeople = x.MaxPeople,
                MaxVirtualAccounts = x.MaxVirtualAccounts,
                MaxRecurringDues = x.MaxRecurringDues,
                IsActive = x.IsActive
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (plan is null)
        {
            return ApiResponse<SubscriptionPlanResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Subscription plan not found",
                [new ApiError("SubscriptionPlanNotFound", "No subscription plan found for this id", nameof(id))]);
        }

        return ApiResponse<SubscriptionPlanResponse>.Ok(plan);
    }

    public async Task<ApiResponse<SubscriptionPlanResponse>> CreateAsync(
        UpsertSubscriptionPlanRequest request,
        long actorUserId,
        CancellationToken cancellationToken = default)
    {
        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return ApiResponse<SubscriptionPlanResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "Plan name is required",
                [new ApiError("ValidationError", "Enter a plan name", nameof(request.Name))]);
        }

        var planKey = await ResolveUniquePlanKeyAsync(request.Plan, name, excludeId: null, cancellationToken);
        var now = DateTime.UtcNow;
        var entity = new SubscriptionPlanDefinition
        {
            Plan = planKey,
            Name = name,
            Description = TrimOrNull(request.Description),
            MonthlyPrice = request.MonthlyPrice,
            AnnualPrice = request.AnnualPrice,
            MaxStores = request.MaxStores,
            MaxStaff = request.MaxStaff,
            MaxProducts = request.MaxProducts,
            MaxPeople = request.MaxPeople,
            MaxVirtualAccounts = request.MaxVirtualAccounts,
            MaxRecurringDues = request.MaxRecurringDues,
            IsActive = request.IsActive,
            CreatedBy = actorUserId.ToString(),
            DateCreated = now
        };

        await unitOfWork.CreateAsync(entity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ApiResponse<SubscriptionPlanResponse>.Created(Map(entity), "Subscription plan created");
    }

    public async Task<ApiResponse<SubscriptionPlanResponse>> UpdateAsync(
        long id,
        UpsertSubscriptionPlanRequest request,
        long actorUserId,
        CancellationToken cancellationToken = default)
    {
        var entity = await unitOfWork.Query<SubscriptionPlanDefinition>()
            .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);

        if (entity is null)
        {
            return ApiResponse<SubscriptionPlanResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Subscription plan not found",
                [new ApiError("SubscriptionPlanNotFound", "No subscription plan found for this id", nameof(id))]);
        }

        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return ApiResponse<SubscriptionPlanResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "Plan name is required",
                [new ApiError("ValidationError", "Enter a plan name", nameof(request.Name))]);
        }

        if (!string.IsNullOrWhiteSpace(request.Plan))
        {
            var nextKey = await ResolveUniquePlanKeyAsync(request.Plan, name, excludeId: id, cancellationToken);
            entity.Plan = nextKey;
        }

        entity.Name = name;
        entity.Description = TrimOrNull(request.Description);
        entity.MonthlyPrice = request.MonthlyPrice;
        entity.AnnualPrice = request.AnnualPrice;
        entity.MaxStores = request.MaxStores;
        entity.MaxStaff = request.MaxStaff;
        entity.MaxProducts = request.MaxProducts;
        entity.MaxPeople = request.MaxPeople;
        entity.MaxVirtualAccounts = request.MaxVirtualAccounts;
        entity.MaxRecurringDues = request.MaxRecurringDues;
        entity.IsActive = request.IsActive;
        entity.UpdatedBy = actorUserId.ToString();
        entity.DateUpdated = DateTime.UtcNow;

        unitOfWork.Update(entity);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ApiResponse<SubscriptionPlanResponse>.Ok(Map(entity), "Subscription plan updated");
    }

    public async Task<ApiResponse<bool>> SetActiveAsync(
        long id,
        bool isActive,
        long actorUserId,
        CancellationToken cancellationToken = default)
    {
        var entity = await unitOfWork.Query<SubscriptionPlanDefinition>()
            .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);

        if (entity is null)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status404NotFound,
                "Subscription plan not found",
                [new ApiError("SubscriptionPlanNotFound", "No subscription plan found for this id", nameof(id))]);
        }

        if (entity.IsActive == isActive)
            return ApiResponse<bool>.Ok(true, isActive ? "Plan is already active" : "Plan is already inactive");

        entity.IsActive = isActive;
        entity.UpdatedBy = actorUserId.ToString();
        entity.DateUpdated = DateTime.UtcNow;

        unitOfWork.Update(entity);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ApiResponse<bool>.Ok(true, isActive ? "Plan activated" : "Plan deactivated");
    }

    private async Task<string> ResolveUniquePlanKeyAsync(
        string? requested,
        string name,
        long? excludeId,
        CancellationToken cancellationToken)
    {
        var baseKey = !string.IsNullOrWhiteSpace(requested)
            ? Slugify(requested)
            : Slugify(name);

        if (string.IsNullOrWhiteSpace(baseKey))
            baseKey = "Plan";

        var candidate = baseKey;
        var suffix = 2;
        while (await unitOfWork.Query<SubscriptionPlanDefinition>()
            .AnyAsync(
                x => !x.IsDeleted
                     && x.Plan == candidate
                     && (excludeId == null || x.Id != excludeId),
                cancellationToken))
        {
            candidate = $"{baseKey}{suffix}";
            suffix += 1;
        }

        return candidate;
    }

    private static string Slugify(string value)
    {
        var cleaned = Regex.Replace(value.Trim(), @"[^A-Za-z0-9]+", "");
        if (string.IsNullOrWhiteSpace(cleaned))
            return string.Empty;

        // Prefer PascalCase catalogue keys (Starter, Growth, …).
        var sb = new StringBuilder(cleaned.Length);
        sb.Append(char.ToUpperInvariant(cleaned[0]));
        for (var i = 1; i < cleaned.Length; i++)
            sb.Append(cleaned[i]);
        return sb.ToString()[..Math.Min(sb.Length, 50)];
    }

    private static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    private static SubscriptionPlanResponse Map(SubscriptionPlanDefinition x) => new()
    {
        Id = x.Id,
        Plan = x.Plan,
        Name = x.Name,
        Description = x.Description,
        MonthlyPrice = x.MonthlyPrice,
        AnnualPrice = x.AnnualPrice,
        MaxStores = x.MaxStores,
        MaxStaff = x.MaxStaff,
        MaxProducts = x.MaxProducts,
        MaxPeople = x.MaxPeople,
        MaxVirtualAccounts = x.MaxVirtualAccounts,
        MaxRecurringDues = x.MaxRecurringDues,
        IsActive = x.IsActive
    };
}
