using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public sealed class BusinessInsightSummaryResponse
{
    public int Days { get; init; }
    public int BusinessWorkspaces { get; init; }
    public int ActiveSellers { get; init; }
    public int ShopsOpen { get; init; }
    public int ShopsSetUp { get; init; }
    public int SalesCount { get; init; }
    public decimal SalesValue { get; init; }
    public int OnlineOrders { get; init; }
    public decimal OnlineValue { get; init; }
    public decimal AutVentFees { get; init; }
    public int OrdersToFulfil { get; init; }
    public int OrdersNeedingAttention { get; init; }
}

public sealed class BusinessInsightRowResponse
{
    public long BusinessId { get; init; }
    public string BusinessName { get; init; } = string.Empty;
    public string? OwnerEmail { get; init; }
    public DateTime DateCreated { get; init; }
    public bool Suspended { get; init; }
    public int Branches { get; init; }
    public int Products { get; init; }
    public int ProductsOnShop { get; init; }
    public int SalesCount { get; init; }
    public decimal SalesValue { get; init; }
    public DateTime? LastSaleAt { get; init; }
    public string? ShopSlug { get; init; }
    public bool ShopEnabled { get; init; }
    public bool ShopBankSet { get; init; }
    public int OnlineOrders { get; init; }
    public decimal OnlineValue { get; init; }
    public decimal AutVentFees { get; init; }
    public int OrdersToFulfil { get; init; }
}

public sealed class BusinessInsightOrderResponse
{
    public long Id { get; init; }
    public string Reference { get; init; } = string.Empty;
    public long BusinessId { get; init; }
    public string BusinessName { get; init; } = string.Empty;
    public string? ShopSlug { get; init; }
    public string Status { get; init; } = string.Empty;
    public string CustomerName { get; init; } = string.Empty;
    public int Items { get; init; }
    public decimal Total { get; init; }
    public decimal AutVentFee { get; init; }
    public DateTime DateCreated { get; init; }
    public DateTime? PaidAtUtc { get; init; }
}

public interface IAdminBusinessInsightService
{
    Task<ApiResponse<BusinessInsightSummaryResponse>> GetSummaryAsync(int days, CancellationToken cancellationToken = default);
    Task<ApiResponse<PagedResponse<BusinessInsightRowResponse>>> ListBusinessesAsync(int days, string? search, string? sort, int pageNumber, int pageSize, CancellationToken cancellationToken = default);
    Task<ApiResponse<PagedResponse<BusinessInsightOrderResponse>>> ListOrdersAsync(ShopOrderStatus? status, long? businessId, int pageNumber, int pageSize, CancellationToken cancellationToken = default);
}

/// <summary>
/// What Business workspaces (shops and traders) are doing: sales from POS and AutShop, stock,
/// whether their online shop is set up, online orders and AutVent's fees. Read-only, for operators.
/// </summary>
public sealed class AdminBusinessInsightService(IUnitOfWork unitOfWork) : IAdminBusinessInsightService
{
    // A List, not an array: on .NET 10 an array's Contains binds to the span overload, which EF Core 9 can't translate.
    private static readonly List<ShopOrderStatus> PaidStatuses =
        [ShopOrderStatus.Paid, ShopOrderStatus.Fulfilled, ShopOrderStatus.NeedsAttention];

    private IQueryable<Business> Businesses() =>
        unitOfWork.Query<Business>().Where(b => !b.IsDeleted && b.OrganizationType == OrganizationType.Business);

    public async Task<ApiResponse<BusinessInsightSummaryResponse>> GetSummaryAsync(int days, CancellationToken cancellationToken = default)
    {
        days = Math.Clamp(days <= 0 ? 30 : days, 1, 365);
        var since = DateTime.UtcNow.AddDays(-days);
        var ids = Businesses().Select(b => b.Id);

        var sales = unitOfWork.Query<Sale>()
            .Where(s => !s.IsDeleted && s.Status == SaleStatus.Completed && s.DateCreated >= since && ids.Contains(s.Store.BusinessId));
        var orders = unitOfWork.Query<ShopOrder>()
            .Where(o => !o.IsDeleted && ids.Contains(o.BusinessId));
        var paidOrders = orders.Where(o => PaidStatuses.Contains(o.Status) && (o.PaidAtUtc ?? o.DateCreated) >= since);

        var summary = new BusinessInsightSummaryResponse
        {
            Days = days,
            BusinessWorkspaces = await Businesses().CountAsync(cancellationToken),
            ActiveSellers = await sales.Select(s => s.Store.BusinessId).Distinct().CountAsync(cancellationToken),
            ShopsOpen = await Businesses().CountAsync(b => b.ShopEnabled, cancellationToken),
            ShopsSetUp = await Businesses().CountAsync(b => b.ShopSlug != null && b.PaystackSubaccountCode != null, cancellationToken),
            SalesCount = await sales.CountAsync(cancellationToken),
            SalesValue = await sales.SumAsync(s => (decimal?)s.TotalAmount, cancellationToken) ?? 0,
            OnlineOrders = await paidOrders.CountAsync(cancellationToken),
            OnlineValue = await paidOrders.SumAsync(o => (decimal?)o.Total, cancellationToken) ?? 0,
            AutVentFees = await paidOrders.SumAsync(o => (decimal?)o.AutVentFee, cancellationToken) ?? 0,
            OrdersToFulfil = await orders.CountAsync(o => o.Status == ShopOrderStatus.Paid, cancellationToken),
            OrdersNeedingAttention = await orders.CountAsync(o => o.Status == ShopOrderStatus.NeedsAttention, cancellationToken)
        };
        return ApiResponse<BusinessInsightSummaryResponse>.Ok(summary);
    }

    public async Task<ApiResponse<PagedResponse<BusinessInsightRowResponse>>> ListBusinessesAsync(
        int days, string? search, string? sort, int pageNumber, int pageSize, CancellationToken cancellationToken = default)
    {
        days = Math.Clamp(days <= 0 ? 30 : days, 1, 365);
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100);
        var since = DateTime.UtcNow.AddDays(-days);

        var query = Businesses();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = $"%{search.Trim()}%";
            query = query.Where(b => EF.Functions.ILike(b.BusinessName, term) ||
                                     (b.ShopSlug != null && EF.Functions.ILike(b.ShopSlug, term)) ||
                                     EF.Functions.ILike(b.User.EmailAddress, term));
        }

        var rows = query.Select(b => new BusinessInsightRowResponse
        {
            BusinessId = b.Id,
            BusinessName = b.BusinessName,
            OwnerEmail = b.User.EmailAddress,
            DateCreated = b.DateCreated,
            Suspended = b.DateSuspended != null,
            Branches = b.Stores.Count(s => !s.IsDeleted),
            Products = unitOfWork.Query<Product>().Count(p => !p.IsDeleted && p.Store.BusinessId == b.Id),
            ProductsOnShop = b.ShopStoreId == null ? 0 : unitOfWork.Query<Product>().Count(p =>
                !p.IsDeleted && p.StoreId == b.ShopStoreId && p.AvailableOnAutShop == true && p.Quantity > 0),
            SalesCount = unitOfWork.Query<Sale>().Count(s =>
                !s.IsDeleted && s.Status == SaleStatus.Completed && s.Store.BusinessId == b.Id && s.DateCreated >= since),
            SalesValue = unitOfWork.Query<Sale>().Where(s =>
                !s.IsDeleted && s.Status == SaleStatus.Completed && s.Store.BusinessId == b.Id && s.DateCreated >= since)
                .Sum(s => (decimal?)s.TotalAmount) ?? 0,
            LastSaleAt = unitOfWork.Query<Sale>().Where(s => !s.IsDeleted && s.Store.BusinessId == b.Id)
                .Max(s => (DateTime?)s.DateCreated),
            ShopSlug = b.ShopSlug,
            ShopEnabled = b.ShopEnabled,
            ShopBankSet = b.PaystackSubaccountCode != null,
            OnlineOrders = unitOfWork.Query<ShopOrder>().Count(o =>
                !o.IsDeleted && o.BusinessId == b.Id && PaidStatuses.Contains(o.Status) && (o.PaidAtUtc ?? o.DateCreated) >= since),
            OnlineValue = unitOfWork.Query<ShopOrder>().Where(o =>
                !o.IsDeleted && o.BusinessId == b.Id && PaidStatuses.Contains(o.Status) && (o.PaidAtUtc ?? o.DateCreated) >= since)
                .Sum(o => (decimal?)o.Total) ?? 0,
            AutVentFees = unitOfWork.Query<ShopOrder>().Where(o =>
                !o.IsDeleted && o.BusinessId == b.Id && PaidStatuses.Contains(o.Status) && (o.PaidAtUtc ?? o.DateCreated) >= since)
                .Sum(o => (decimal?)o.AutVentFee) ?? 0,
            OrdersToFulfil = unitOfWork.Query<ShopOrder>().Count(o => !o.IsDeleted && o.BusinessId == b.Id && o.Status == ShopOrderStatus.Paid)
        });

        rows = (sort ?? "sales") switch
        {
            "online" => rows.OrderByDescending(r => r.OnlineValue).ThenBy(r => r.BusinessName),
            "newest" => rows.OrderByDescending(r => r.DateCreated),
            "name" => rows.OrderBy(r => r.BusinessName),
            "recent" => rows.OrderByDescending(r => r.LastSaleAt ?? DateTime.MinValue),
            _ => rows.OrderByDescending(r => r.SalesValue).ThenBy(r => r.BusinessName)
        };

        var total = await query.CountAsync(cancellationToken);
        var items = await rows.Skip((pageNumber - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return ApiResponse<PagedResponse<BusinessInsightRowResponse>>.Ok(new PagedResponse<BusinessInsightRowResponse>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)pageSize),
            Items = items
        });
    }

    public async Task<ApiResponse<PagedResponse<BusinessInsightOrderResponse>>> ListOrdersAsync(
        ShopOrderStatus? status, long? businessId, int pageNumber, int pageSize, CancellationToken cancellationToken = default)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100);

        var query = unitOfWork.Query<ShopOrder>().Where(o => !o.IsDeleted);
        query = status is { } s ? query.Where(o => o.Status == s) : query.Where(o => PaidStatuses.Contains(o.Status) || o.Status == ShopOrderStatus.Cancelled);
        if (businessId is { } id) query = query.Where(o => o.BusinessId == id);

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(o => o.PaidAtUtc ?? o.DateCreated)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(o => new BusinessInsightOrderResponse
            {
                Id = o.Id,
                Reference = o.Reference,
                BusinessId = o.BusinessId,
                BusinessName = o.Business.BusinessName,
                ShopSlug = o.Business.ShopSlug,
                Status = o.Status.ToString(),
                CustomerName = o.CustomerName,
                Items = (int)o.Items.Sum(i => i.Quantity),
                Total = o.Total,
                AutVentFee = o.AutVentFee,
                DateCreated = o.DateCreated,
                PaidAtUtc = o.PaidAtUtc
            })
            .ToListAsync(cancellationToken);

        return ApiResponse<PagedResponse<BusinessInsightOrderResponse>>.Ok(new PagedResponse<BusinessInsightOrderResponse>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)pageSize),
            Items = items
        });
    }
}
