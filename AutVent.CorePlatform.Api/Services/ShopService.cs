using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Api.Infrastructure.Payments;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

public interface IShopService
{
    // Public (no sign-in)
    Task<ApiResponse<PublicShopResponse>> GetPublicShopAsync(string slug, CancellationToken cancellationToken = default);
    Task<ApiResponse<PagedResponse<PublicShopProductResponse>>> ListPublicProductsAsync(string slug, string? search, long? categoryId, int pageNumber, int pageSize, CancellationToken cancellationToken = default);
    Task<ApiResponse<PublicShopProductResponse>> GetPublicProductAsync(string slug, long productId, CancellationToken cancellationToken = default);
    Task<ApiResponse<ShopCheckoutResponse>> CheckoutAsync(string slug, ShopCheckoutRequest request, CancellationToken cancellationToken = default);
    /// <summary>A cart at today's prices and stock, with a discount code tried on it.</summary>
    Task<ApiResponse<ShopQuoteResponse>> QuoteAsync(string slug, ShopQuoteRequest request, CancellationToken cancellationToken = default);

    /// <summary>Checks Paystack and, once paid, records the order as a sale. Safe to call repeatedly.</summary>
    Task<(ApiResponse<PublicShopOrderResponse> Response, bool Retry)> ConfirmPaymentAsync(string reference, CancellationToken cancellationToken = default);

    // Owner
    Task<ApiResponse<ShopSettingsResponse>> GetSettingsAsync(long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<ShopSettingsResponse>> SaveSettingsAsync(long userId, SaveShopSettingsRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<ShopSlugCheckResponse>> CheckSlugAsync(long userId, string slug, CancellationToken cancellationToken = default);
    Task<ApiResponse<IReadOnlyCollection<ShopBankOption>>> ListBanksAsync(long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<ResolvedShopBankResponse>> ResolveBankAsync(long userId, ResolveShopBankRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<ShopSettingsResponse>> SaveBankAsync(long userId, SaveShopBankRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<ShopSettingsResponse>> SaveDeliveryAsync(long userId, SaveShopDeliveryRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<IReadOnlyCollection<ShopDiscountResponse>>> ListDiscountsAsync(long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<IReadOnlyCollection<ShopDiscountResponse>>> CreateDiscountAsync(long userId, CreateShopDiscountRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<IReadOnlyCollection<ShopDiscountResponse>>> ChangeDiscountAsync(long userId, long id, bool isActive, bool remove, CancellationToken cancellationToken = default);
    Task<ApiResponse<PagedResponse<ShopOrderResponse>>> ListOrdersAsync(long userId, ShopOrderStatus? status, int pageNumber, int pageSize, CancellationToken cancellationToken = default);
    Task<ApiResponse<ShopOrderResponse>> GetOrderAsync(long userId, long id, CancellationToken cancellationToken = default);
    Task<ApiResponse<ShopOrderResponse>> UpdateOrderStatusAsync(long userId, long id, ShopOrderStatus status, CancellationToken cancellationToken = default);
}

/// <summary>
/// AutShop: each Business gets one public shop at shop.autvent.com/{slug}. Customers pay through
/// Paystack with the payment split to the business's subaccount, so the money settles straight to
/// the shop's bank; AutVent's per-order fee is the transaction charge. A paid order is recorded as a
/// sale at the shop branch and reduces stock like a POS sale. Getting the goods to the customer is
/// the business's job.
/// </summary>
public sealed partial class ShopService(
    IUnitOfWork unitOfWork,
    INotificationService notificationService,
    IPaystackClient paystack,
    IOptions<AutShopOptions> shopOptions,
    IOptions<AppOptions> appOptions,
    IOrgEmailQueue emailQueue,
    IOptions<EmailOptions> emailOptions,
    ILogger<ShopService> logger) : IShopService
{
    public const string ReferencePrefix = "avshop_";
    private const string SystemActor = "autshop";
    private const decimal MinimumOrder = 100m;
    private const decimal MaximumOrder = 10_000_000m;
    private const int MaxLines = 50;
    private const long MaxQuantityPerLine = 1000;

    /// <summary>The webhook and the customer's return page can arrive together.</summary>
    private static readonly SemaphoreSlim PaymentLock = new(1, 1);

    /// <summary>Slugs that would clash with shop routes, AutVent pages or look official.</summary>
    private static readonly HashSet<string> ReservedSlugs = new(StringComparer.Ordinal)
    {
        "admin", "api", "app", "apps", "www", "shop", "shops", "store", "stores", "help", "support",
        "login", "logout", "signin", "sign-in", "signup", "sign-up", "register", "account", "accounts",
        "checkout", "cart", "order", "orders", "p", "product", "products", "pay", "payment", "payments",
        "autvent", "autshop", "dashboard", "settings", "billing", "static", "assets", "public", "_next",
        "about", "terms", "privacy", "contact", "blog", "docs", "status", "mail", "email", "test",
        "paystack", "official", "security", "root", "system", "null", "undefined"
    };

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{1,38}[a-z0-9])$")]
    private static partial Regex SlugPattern();

    private AutShopOptions Options => shopOptions.Value;

    // ── Public ────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<PublicShopResponse>> GetPublicShopAsync(string slug, CancellationToken cancellationToken = default)
    {
        var clean = NormalizeSlug(slug);
        var business = await FindOpenShopAsync(clean, cancellationToken);
        if (business is not null)
        {
            var shop = MapPublicShop(business);
            shop.Categories = await ShopProducts(business.ShopStoreId!.Value)
                .GroupBy(x => new { x.ProductCategoryId, x.ProductCategory.Name })
                .OrderBy(g => g.Key.Name)
                .Select(g => new PublicShopCategoryResponse { Id = g.Key.ProductCategoryId, Name = g.Key.Name, ProductCount = g.Count() })
                .ToListAsync(cancellationToken);
            shop.DeliveryAreas = await DeliveryAreasAsync(business.Id, cancellationToken);
            var now = DateTime.UtcNow;
            shop.HasDiscountCodes = await unitOfWork.Query<ShopDiscountCode>().AnyAsync(x =>
                x.BusinessId == business.Id && !x.IsDeleted && x.IsActive && (x.EndsAtUtc == null || x.EndsAtUtc > now), cancellationToken);
            return ApiResponse<PublicShopResponse>.Ok(shop);
        }

        // An old slug: tell the caller where the shop lives now.
        var moved = await unitOfWork.Query<BusinessShopSlug>()
            .Where(x => x.Slug == clean && !x.IsDeleted)
            .Select(x => x.Business)
            .FirstOrDefaultAsync(cancellationToken);
        if (moved is not null && IsOpen(moved) && moved.ShopSlug != clean)
        {
            return ApiResponse<PublicShopResponse>.Ok(new PublicShopResponse
            {
                Slug = clean,
                RedirectToSlug = moved.ShopSlug,
                Name = moved.BusinessName
            }, "This shop has moved");
        }

        return ShopNotFound<PublicShopResponse>();
    }

    public async Task<ApiResponse<PagedResponse<PublicShopProductResponse>>> ListPublicProductsAsync(
        string slug, string? search, long? categoryId, int pageNumber, int pageSize, CancellationToken cancellationToken = default)
    {
        var business = await FindOpenShopAsync(NormalizeSlug(slug), cancellationToken);
        if (business is null) return ShopNotFound<PagedResponse<PublicShopProductResponse>>();

        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize <= 0 ? 24 : pageSize, 1, 100);

        var query = ShopProducts(business.ShopStoreId!.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = $"%{search.Trim()}%";
            query = query.Where(x => EF.Functions.ILike(x.Name, term) || (x.Description != null && EF.Functions.ILike(x.Description, term)));
        }

        if (categoryId is { } category) query = query.Where(x => x.ProductCategoryId == category);

        var total = await query.CountAsync(cancellationToken);
        var products = await query
            .Include(x => x.ProductCategory)
            // In stock first, then the ones with photos, so the shop always opens on its best side.
            .OrderBy(x => x.Quantity > 0 ? 0 : 1)
            .ThenBy(x => x.ProductImagesJson == null || x.ProductImagesJson == "" || x.ProductImagesJson == "[]" ? 1 : 0)
            .ThenBy(x => x.Name).ThenBy(x => x.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var items = products
            .Select(MapPublicProduct)
            .Where(x => x is not null)
            .Select(x => x!)
            .ToList();

        return ApiResponse<PagedResponse<PublicShopProductResponse>>.Ok(new PagedResponse<PublicShopProductResponse>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)pageSize),
            Items = items
        });
    }

    public async Task<ApiResponse<PublicShopProductResponse>> GetPublicProductAsync(string slug, long productId, CancellationToken cancellationToken = default)
    {
        var business = await FindOpenShopAsync(NormalizeSlug(slug), cancellationToken);
        if (business is null) return ShopNotFound<PublicShopProductResponse>();

        var product = await ShopProducts(business.ShopStoreId!.Value)
            .Include(x => x.ProductCategory)
            .FirstOrDefaultAsync(x => x.Id == productId, cancellationToken);
        var mapped = product is null ? null : MapPublicProduct(product);
        return mapped is null
            ? ApiResponse<PublicShopProductResponse>.Failed(StatusCodes.Status404NotFound, "This product isn't available",
                [new ApiError("ProductNotFound", "Not sold online", nameof(productId))])
            : ApiResponse<PublicShopProductResponse>.Ok(mapped);
    }

    public async Task<ApiResponse<ShopCheckoutResponse>> CheckoutAsync(string slug, ShopCheckoutRequest request, CancellationToken cancellationToken = default)
    {
        var business = await FindOpenShopAsync(NormalizeSlug(slug), cancellationToken);
        if (business is null) return ShopNotFound<ShopCheckoutResponse>();

        var name = (request.FullName ?? string.Empty).Trim();
        var email = (request.EmailAddress ?? string.Empty).Trim().ToLowerInvariant();
        var phone = (request.PhoneNumber ?? string.Empty).Trim();
        if (name.Length < 2) return Invalid<ShopCheckoutResponse>(nameof(request.FullName), "Enter your name.");
        if (name.Length > 200) return Invalid<ShopCheckoutResponse>(nameof(request.FullName), "That name is too long.");
        if (!email.Contains('@') || email.Length > 200 || email.StartsWith('@') || email.EndsWith('@'))
            return Invalid<ShopCheckoutResponse>(nameof(request.EmailAddress), "Enter a valid email address for your receipt.");
        if (phone.Count(char.IsDigit) < 7 || phone.Length > 40)
            return Invalid<ShopCheckoutResponse>(nameof(request.PhoneNumber), "Enter a phone number the shop can reach you on.");
        var address = Trimmed(request.Address, 500);
        var note = Trimmed(request.Note, 500);

        var areas = await DeliveryAreasAsync(business.Id, cancellationToken);
        ShopDeliveryMethod? method = null;
        ShopDeliveryAreaResponse? area = null;
        if (business.ShopPickupEnabled || areas.Count > 0)
        {
            method = request.DeliveryMethod;
            if (method == ShopDeliveryMethod.Delivery)
            {
                area = areas.FirstOrDefault(x => x.Id == request.DeliveryAreaId);
                if (area is null) return Invalid<ShopCheckoutResponse>(nameof(request.DeliveryAreaId), "Choose where we should deliver to.");
                if (address is null || address.Length < 5) return Invalid<ShopCheckoutResponse>(nameof(request.Address), "Enter the address to deliver to.");
            }
            else if (method != ShopDeliveryMethod.Pickup || !business.ShopPickupEnabled)
            {
                return Invalid<ShopCheckoutResponse>(nameof(request.DeliveryMethod), "Choose how you want to get your order.");
            }
        }

        // Checked before lines are added up, so huge numbers can't overflow the sum.
        if ((request.Items ?? []).Any(x => x.Quantity > MaxQuantityPerLine))
            return Invalid<ShopCheckoutResponse>(nameof(request.Items), $"You can order up to {MaxQuantityPerLine} of one product.");

        var lines = (request.Items ?? [])
            .Where(x => x.Quantity > 0)
            .GroupBy(x => x.ProductId)
            .Select(g => (ProductId: g.Key, Quantity: g.Sum(x => x.Quantity)))
            .ToList();
        if (lines.Count == 0) return Invalid<ShopCheckoutResponse>(nameof(request.Items), "Your cart is empty.");
        if (lines.Count > MaxLines) return Invalid<ShopCheckoutResponse>(nameof(request.Items), $"An order can have up to {MaxLines} different products.");
        if (lines.Any(x => x.Quantity > MaxQuantityPerLine))
            return Invalid<ShopCheckoutResponse>(nameof(request.Items), $"You can order up to {MaxQuantityPerLine} of one product.");

        var ids = lines.Select(x => x.ProductId).ToList();
        var products = await ShopProducts(business.ShopStoreId!.Value)
            .Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        var problems = new List<ApiError>();
        var items = new List<ShopOrderItem>();
        var now = DateTime.UtcNow;
        foreach (var (productId, quantity) in lines)
        {
            if (!products.TryGetValue(productId, out var product) || ParsePrice(product.Price) is not { } price)
            {
                problems.Add(new ApiError("ProductUnavailable", "One of the products in your cart is no longer sold online.", productId.ToString(CultureInfo.InvariantCulture)));
                continue;
            }
            if (product.Quantity < quantity)
            {
                problems.Add(new ApiError("InsufficientStock", product.Quantity <= 0
                        ? $"'{product.Name}' has sold out. Remove it from your cart to continue."
                        : $"Only {product.Quantity} of '{product.Name}' left.", productId.ToString(CultureInfo.InvariantCulture)));
                continue;
            }
            items.Add(new ShopOrderItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                UnitPrice = price,
                Quantity = quantity,
                LineTotal = price * quantity,
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = now
            });
        }
        if (problems.Count > 0)
        {
            return ApiResponse<ShopCheckoutResponse>.Failed(StatusCodes.Status409Conflict,
                "Some items in your cart changed. Please review your cart.", problems);
        }

        var subTotal = items.Sum(x => x.LineTotal);
        var code = CleanCode(request.DiscountCode);
        ShopDiscountCode? discount = null;
        if (code.Length > 0)
        {
            (discount, var discountProblem) = await FindDiscountAsync(business.Id, code, subTotal, email, phone, cancellationToken);
            if (discountProblem is not null) return Invalid<ShopCheckoutResponse>(nameof(request.DiscountCode), discountProblem);
        }
        var discountAmount = DiscountOn(discount, subTotal);
        var total = subTotal - discountAmount + (area?.Fee ?? 0m);
        if (request.ExpectedTotal is { } expected && Math.Abs(expected - total) >= 0.01m)
        {
            var changed = $"The total has changed to ₦{total:N2} since you opened this page. Check it, then pay.";
            return ApiResponse<ShopCheckoutResponse>.Failed(StatusCodes.Status409Conflict, changed,
                [new ApiError("TotalChanged", changed, nameof(request.ExpectedTotal))]);
        }
        if (total < MinimumOrder) return Invalid<ShopCheckoutResponse>(nameof(request.Items), $"The smallest order we can take is ₦{MinimumOrder:N0}.");
        if (total > MaximumOrder) return Invalid<ShopCheckoutResponse>(nameof(request.Items), "That's more than we can take in one payment. Please split the order.");

        if (!paystack.IsConfigured)
        {
            return ApiResponse<ShopCheckoutResponse>.Failed(StatusCodes.Status503ServiceUnavailable,
                "Payments aren't available right now. Please try again later.",
                [new ApiError("PaymentsUnavailable", "Online payments aren't available right now", null)]);
        }

        var fee = AutVentFee(total);
        var order = new ShopOrder
        {
            Reference = ReferencePrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(10)).ToLowerInvariant(),
            BusinessId = business.Id,
            StoreId = business.ShopStoreId!.Value,
            CustomerName = name,
            CustomerEmail = email,
            CustomerPhone = phone,
            CustomerAddress = address,
            CustomerNote = note,
            SubTotal = subTotal,
            DiscountCodeId = discount?.Id,
            DiscountCode = discount?.Code,
            DiscountAmount = discountAmount,
            DeliveryMethod = method,
            DeliveryArea = area?.Name,
            DeliveryFee = area?.Fee ?? 0m,
            Total = total,
            AutVentFee = fee,
            Currency = "NGN",
            PaystackSubaccountCode = business.PaystackSubaccountCode,
            Status = ShopOrderStatus.AwaitingPayment,
            Items = items,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };
        await unitOfWork.CreateAsync(order, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        string paymentUrl;
        try
        {
            paymentUrl = await paystack.InitializeSplitTransactionAsync(
                email,
                ToMinor(total),
                order.Reference,
                $"{PublicBase()}/{business.ShopSlug}/order/{order.Reference}",
                new PaystackSplit(business.PaystackSubaccountCode!, ToMinor(fee), FeeBearer()),
                new Dictionary<string, string>
                {
                    ["purpose"] = "autshop_order",
                    ["shop"] = business.BusinessName,
                    ["shop_slug"] = business.ShopSlug!,
                    ["order_reference"] = order.Reference
                },
                cancellationToken);
        }
        catch (Exception ex) when (ex is PaystackApiException or HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Paystack checkout for shop order {Reference} could not start.", order.Reference);
            order.Status = ShopOrderStatus.PaymentFailed;
            order.StatusNote = "Payment could not start.";
            unitOfWork.Update(order);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return ApiResponse<ShopCheckoutResponse>.Failed(StatusCodes.Status502BadGateway,
                "We couldn't start the payment. Please try again.",
                [new ApiError("PaymentStartFailed", "We couldn't start the payment. Please try again.", null)]);
        }

        return ApiResponse<ShopCheckoutResponse>.Ok(new ShopCheckoutResponse
        {
            PaymentUrl = paymentUrl,
            Reference = order.Reference
        }, "Continue to payment");
    }

    public async Task<(ApiResponse<PublicShopOrderResponse> Response, bool Retry)> ConfirmPaymentAsync(
        string reference, CancellationToken cancellationToken = default)
    {
        var clean = (reference ?? string.Empty).Trim();
        if (!clean.StartsWith(ReferencePrefix, StringComparison.Ordinal) || clean.Length > 100)
            return (OrderNotFound(), false);

        await PaymentLock.WaitAsync(cancellationToken);
        try
        {
            var order = await LoadOrderAsync(clean, cancellationToken);
            if (order is null) return (OrderNotFound(), false);
            // A cancelled checkout nobody paid for can still be paid on Paystack's page, so keep checking it.
            var cancelledUnpaid = order.Status == ShopOrderStatus.Cancelled && order.PaidAtUtc is null && order.SaleId is null;
            if (order.Status != ShopOrderStatus.AwaitingPayment && order.Status != ShopOrderStatus.PaymentFailed && !cancelledUnpaid)
                return (ApiResponse<PublicShopOrderResponse>.Ok(MapPublicOrder(order)), false);

            PaystackTransaction? transaction;
            try
            {
                transaction = await paystack.VerifyTransactionAsync(clean, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                logger.LogWarning(ex, "Couldn't verify shop order {Reference} with Paystack.", clean);
                return (ApiResponse<PublicShopOrderResponse>.Ok(MapPublicOrder(order)), true);
            }

            if (transaction is null) return (ApiResponse<PublicShopOrderResponse>.Ok(MapPublicOrder(order)), false);
            if (!string.Equals(transaction.Status, "success", StringComparison.OrdinalIgnoreCase))
            {
                if (transaction.Status is "failed" or "abandoned" or "reversed" && order.Status == ShopOrderStatus.AwaitingPayment)
                {
                    // Abandoned can still turn into a success if the customer retries on Paystack's page,
                    // so only "failed"/"reversed" are final; the order stays re-checkable either way.
                    if (transaction.Status is "failed" or "reversed")
                    {
                        order.Status = ShopOrderStatus.PaymentFailed;
                        order.StatusNote = transaction.GatewayResponse;
                        order.DateUpdated = DateTime.UtcNow;
                        order.UpdatedBy = SystemActor;
                        unitOfWork.Update(order);
                        await unitOfWork.SaveChangesAsync(cancellationToken);
                    }
                }
                return (ApiResponse<PublicShopOrderResponse>.Ok(MapPublicOrder(order)), false);
            }

            var expectedMinor = ToMinor(order.Total);
            var paidMinor = transaction.RequestedAmountMinor ?? transaction.AmountMinor;
            var wrongSubaccount = transaction.SubaccountCode is not null && order.PaystackSubaccountCode is not null &&
                !string.Equals(transaction.SubaccountCode, order.PaystackSubaccountCode, StringComparison.OrdinalIgnoreCase);
            if (paidMinor < expectedMinor || !string.Equals(transaction.Currency, order.Currency, StringComparison.OrdinalIgnoreCase) || wrongSubaccount)
            {
                logger.LogWarning("Shop order {Reference} paid {Paid} {Currency} to {Subaccount}, expected {Expected} to {ExpectedSubaccount}.",
                    clean, paidMinor, transaction.Currency, transaction.SubaccountCode, expectedMinor, order.PaystackSubaccountCode);
                await FlagForAttentionAsync(order, transaction,
                    wrongSubaccount
                        ? "The payment didn't go to this shop's bank account. Contact AutVent support before handing over the goods."
                        : $"The customer paid {paidMinor / 100m:N2} {transaction.Currency} instead of {order.Total:N2} {order.Currency}. Settle it with them before handing over the goods.",
                    cancellationToken);
                return (ApiResponse<PublicShopOrderResponse>.Ok(MapPublicOrder(await ReloadOrderAsync(order, cancellationToken))), false);
            }

            if (cancelledUnpaid)
            {
                await FlagForAttentionAsync(order, transaction,
                    "The customer paid after this order was cancelled. Contact them to refund or supply the goods.", cancellationToken);
            }
            else
            {
                await RecordPaidOrderAsync(order, transaction, cancellationToken);
            }
            return (ApiResponse<PublicShopOrderResponse>.Ok(MapPublicOrder(await ReloadOrderAsync(order, cancellationToken))), false);
        }
        finally
        {
            PaymentLock.Release();
        }
    }

    /// <summary>
    /// Marks the order paid and records the sale in one transaction. The order is claimed with a
    /// conditional update, so a second caller (another API instance) can't record it twice, and stock
    /// is reduced with a guarded update so it never goes below zero.
    /// </summary>
    private async Task RecordPaidOrderAsync(ShopOrder order, PaystackTransaction transaction, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var paidAt = transaction.PaidAtUtc ?? now;
        string? outOfStock = null;

        await using (var tx = await unitOfWork.BeginTransactionAsync(cancellationToken))
        {
            var claimed = await unitOfWork.Query<ShopOrder>()
                .Where(x => x.Id == order.Id && x.SaleId == null &&
                            (x.Status == ShopOrderStatus.AwaitingPayment || x.Status == ShopOrderStatus.PaymentFailed))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Status, ShopOrderStatus.Paid)
                    .SetProperty(x => x.DateUpdated, now), cancellationToken);
            if (claimed == 0)
            {
                await unitOfWork.RollbackTransactionAsync(tx, cancellationToken);
                return; // Someone else recorded it.
            }

            // Same order every time, so two orders for the same products can't block each other.
            foreach (var item in order.Items.OrderBy(x => x.ProductId))
            {
                var quantity = item.Quantity;
                var reduced = await unitOfWork.Query<Product>()
                    .Where(p => p.Id == item.ProductId && p.StoreId == order.StoreId && p.Quantity >= quantity)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.Quantity, p => p.Quantity - quantity)
                        .SetProperty(p => p.DateUpdated, now), cancellationToken);
                if (reduced == 0)
                {
                    outOfStock = item.ProductName;
                    break;
                }
            }

            if (outOfStock is not null)
            {
                await unitOfWork.RollbackTransactionAsync(tx, cancellationToken);
            }
            else
            {
                var customerId = await FindOrCreateCustomerAsync(order, now, cancellationToken);
                var sale = new Sale
                {
                    SaleNumber = $"SHOP-{now:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
                    StoreId = order.StoreId,
                    CustomerId = customerId,
                    SubTotal = order.SubTotal,
                    TaxAmount = 0,
                    DiscountType = order.DiscountAmount > 0 ? SaleDiscountType.Amount : null,
                    DiscountValue = order.DiscountAmount,
                    DiscountAmount = order.DiscountAmount,
                    TotalAmount = order.Total,
                    AmountPaid = order.Total,
                    BalanceRemaining = 0,
                    ChangeAmount = 0,
                    PaymentMethod = SalePaymentMethod.Online,
                    Status = SaleStatus.Completed,
                    Notes = $"AutShop order {order.Reference}" + (order.DeliveryFee > 0 ? $", with ₦{order.DeliveryFee:N2} delivery" : string.Empty),
                    SaleItems = order.Items.Select(i => new SaleItem
                    {
                        ProductId = i.ProductId,
                        Quantity = i.Quantity,
                        UnitPrice = i.UnitPrice,
                        LineTotal = i.LineTotal,
                        IsActive = true,
                        CreatedBy = SystemActor,
                        DateCreated = now
                    }).ToList(),
                    IsActive = true,
                    CreatedBy = SystemActor,
                    DateCreated = now
                };
                await unitOfWork.CreateAsync(sale, cancellationToken);
                await unitOfWork.SaveChangesAsync(cancellationToken);

                await unitOfWork.Query<ShopOrder>()
                    .Where(x => x.Id == order.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.SaleId, sale.Id)
                        .SetProperty(x => x.PaidAtUtc, paidAt)
                        .SetProperty(x => x.PaystackTransactionId, transaction.Id)
                        .SetProperty(x => x.PaymentChannel, transaction.Channel)
                        .SetProperty(x => x.StatusNote, (string?)null)
                        .SetProperty(x => x.UpdatedBy, SystemActor), cancellationToken);
                await unitOfWork.CommitTransactionAsync(tx, cancellationToken);
            }
        }

        if (outOfStock is not null)
        {
            // Paid, but we can't fill it: keep the money record and tell the owner. Never go below zero.
            await FlagForAttentionAsync(order, transaction,
                $"Paid, but '{outOfStock}' ran out before the order was recorded. Contact the customer to refund or swap.", cancellationToken);
            return;
        }

        await TellOwnerAsync(order, "New online order",
            $"{order.CustomerName} paid ₦{order.Total:N2} for order {order.Reference}.", null, cancellationToken);
    }

    /// <summary>
    /// Money came in but the order can't simply be filled. Keeps the payment on the order, moves it to
    /// Needs attention and tells the owner why. Only the first caller does it.
    /// </summary>
    private async Task FlagForAttentionAsync(ShopOrder order, PaystackTransaction transaction, string reason, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var paidAt = transaction.PaidAtUtc ?? now;
        var flagged = await unitOfWork.Query<ShopOrder>()
            .Where(x => x.Id == order.Id && x.SaleId == null && x.PaidAtUtc == null &&
                        (x.Status == ShopOrderStatus.AwaitingPayment || x.Status == ShopOrderStatus.PaymentFailed || x.Status == ShopOrderStatus.Cancelled))
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, ShopOrderStatus.NeedsAttention)
                .SetProperty(x => x.PaidAtUtc, paidAt)
                .SetProperty(x => x.PaystackTransactionId, transaction.Id)
                .SetProperty(x => x.PaymentChannel, transaction.Channel)
                .SetProperty(x => x.StatusNote, reason)
                .SetProperty(x => x.CancelledAtUtc, (DateTime?)null)
                .SetProperty(x => x.DateUpdated, now)
                .SetProperty(x => x.UpdatedBy, SystemActor), cancellationToken);
        if (flagged == 0) return;

        await TellOwnerAsync(order, "Online order needs attention",
            $"Order {order.Reference} from {order.CustomerName}: {reason}", reason, cancellationToken);
    }

    /// <summary>In-app notification and email to the business. Neither can undo a recorded payment.</summary>
    private async Task TellOwnerAsync(ShopOrder order, string title, string message, string? problem, CancellationToken cancellationToken)
    {
        await SafelyAsync(() => notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = order.Business.UserId,
            BusinessId = order.BusinessId,
            Type = NotificationType.SaleCompleted,
            Title = title,
            Message = message,
            ActionUrl = "/online-shop/orders"
        }, cancellationToken));

        await SafelyAsync(() => EmailOwnerAsync(order, problem, cancellationToken));
    }

    private async Task EmailOwnerAsync(ShopOrder order, string? problem, CancellationToken cancellationToken)
    {
        var owner = await unitOfWork.Query<User>()
            .Where(x => x.Id == order.Business.UserId)
            .Select(x => new { x.FullName, x.EmailAddress })
            .FirstOrDefaultAsync(cancellationToken);

        // The business's own address when it has one, otherwise the owner's sign-in address.
        var to = string.IsNullOrWhiteSpace(order.Business.Email) ? owner?.EmailAddress : order.Business.Email.Trim();
        if (string.IsNullOrWhiteSpace(to)) return;

        const int shown = 10;
        var items = order.Items.Take(shown).Select(i => $"{i.Quantity} × {i.ProductName}: ₦{i.LineTotal:N2}").ToList();
        if (order.Items.Count > shown) items.Add($"…and {order.Items.Count - shown} more");
        if (order.DiscountAmount > 0) items.Add($"Discount ({order.DiscountCode}): -₦{order.DiscountAmount:N2}");
        if (order.DeliveryMethod == ShopDeliveryMethod.Delivery) items.Add($"Delivery ({order.DeliveryArea}): ₦{order.DeliveryFee:N2}");
        items.Add($"Order total: ₦{order.Total:N2}");

        var customer = new List<string> { "Customer", order.CustomerName, $"Phone: {order.CustomerPhone}", $"Email: {order.CustomerEmail}" };
        if (!string.IsNullOrWhiteSpace(order.CustomerAddress)) customer.Add($"Address: {order.CustomerAddress}");
        if (!string.IsNullOrWhiteSpace(order.CustomerNote)) customer.Add($"Note: {order.CustomerNote}");

        var paragraphs = new List<string>
        {
            problem ?? $"{order.CustomerName} has placed and paid for an order in your online shop.",
            string.Join("\n", items),
            string.Join("\n", customer),
            $"Order reference: {order.Reference}"
        };
        if (problem is null)
        {
            paragraphs.Add(order.DeliveryMethod switch
            {
                ShopDeliveryMethod.Pickup => "The customer will collect this order. Let them know when it's ready, then mark it fulfilled once they have it.",
                ShopDeliveryMethod.Delivery => $"Deliver this order to the customer's address ({order.DeliveryArea}), then mark it fulfilled.",
                _ => "Contact the customer to arrange pickup or delivery, then mark the order fulfilled."
            });
        }

        // The name goes in the subject line, where line breaks aren't allowed.
        var name = new string(order.CustomerName.Where(c => !char.IsControl(c)).ToArray());
        var frontend = string.IsNullOrWhiteSpace(appOptions.Value.FrontendBaseUrl) ? "http://localhost:3000" : appOptions.Value.FrontendBaseUrl;

        emailQueue.Enqueue(EmailTemplates.AutVentNotice(
            to,
            owner?.FullName ?? order.Business.BusinessName,
            problem is null ? $"New paid order: ₦{order.Total:N2} from {name}" : $"Online order needs attention: {name}",
            problem is null ? "You have a new paid order" : "An online order needs your attention",
            paragraphs,
            "View order",
            $"{frontend.TrimEnd('/')}/online-shop/orders",
            "shop-order",
            order.BusinessId,
            emailOptions));
    }

    private async Task<long?> FindOrCreateCustomerAsync(ShopOrder order, DateTime now, CancellationToken cancellationToken)
    {
        var existing = await unitOfWork.Query<Customer>()
            .Where(x => x.StoreId == order.StoreId && !x.IsDeleted &&
                        (x.PhoneNumber == order.CustomerPhone || (x.Email != null && x.Email == order.CustomerEmail)))
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is not null) return existing;

        var customer = new Customer
        {
            FullName = order.CustomerName,
            PhoneNumber = order.CustomerPhone.Length > 20 ? order.CustomerPhone[..20] : order.CustomerPhone,
            Email = order.CustomerEmail,
            Address = order.CustomerAddress,
            StoreId = order.StoreId,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };
        await unitOfWork.CreateAsync(customer, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return customer.Id;
    }

    // ── Owner ─────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<ShopSettingsResponse>> GetSettingsAsync(long userId, CancellationToken cancellationToken = default)
    {
        var (business, error) = await OwnerBusinessAsync<ShopSettingsResponse>(userId, cancellationToken);
        if (error is not null) return error;
        return ApiResponse<ShopSettingsResponse>.Ok(await MapSettingsAsync(business, cancellationToken));
    }

    public async Task<ApiResponse<ShopSettingsResponse>> SaveSettingsAsync(long userId, SaveShopSettingsRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await OwnerBusinessAsync<ShopSettingsResponse>(userId, cancellationToken);
        if (error is not null) return error;
        var now = DateTime.UtcNow;

        // Slug
        var newSlug = string.IsNullOrWhiteSpace(request.Slug) ? null : NormalizeSlug(request.Slug);
        if (newSlug != business.ShopSlug)
        {
            if (newSlug is null)
            {
                if (business.ShopSlug is not null)
                    return Invalid<ShopSettingsResponse>(nameof(request.Slug), "A shop needs a web address. Pick a new one instead of clearing it.");
            }
            else
            {
                var reason = await SlugProblemAsync(newSlug, business.Id, cancellationToken);
                if (reason is not null) return Invalid<ShopSettingsResponse>(nameof(request.Slug), reason);

                if (business.ShopSlug is not null)
                {
                    // Keep the old address pointing here.
                    var history = await unitOfWork.Query<BusinessShopSlug>()
                        .FirstOrDefaultAsync(x => x.Slug == business.ShopSlug, cancellationToken);
                    if (history is null)
                    {
                        await unitOfWork.CreateAsync(new BusinessShopSlug
                        {
                            Slug = business.ShopSlug,
                            BusinessId = business.Id,
                            IsActive = true,
                            CreatedBy = userId.ToString(CultureInfo.InvariantCulture),
                            DateCreated = now
                        }, cancellationToken);
                    }
                }
                // Taking back one of our own old slugs: it's current again, not a redirect.
                var own = await unitOfWork.Query<BusinessShopSlug>()
                    .FirstOrDefaultAsync(x => x.Slug == newSlug && x.BusinessId == business.Id, cancellationToken);
                if (own is not null) unitOfWork.Delete(own);
                business.ShopSlug = newSlug;
            }
        }

        // Branch
        if (request.ShopStoreId is { } storeId)
        {
            var ok = await unitOfWork.Query<Store>().AnyAsync(x => x.Id == storeId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
            if (!ok) return Invalid<ShopSettingsResponse>(nameof(request.ShopStoreId), "Pick one of your branches.");
            business.ShopStoreId = storeId;
        }
        else
        {
            business.ShopStoreId = null;
        }

        business.ShopDescription = Trimmed(request.Description, 1000);
        if (!string.IsNullOrWhiteSpace(request.LogoUrl))
        {
            var logo = request.LogoUrl.Trim();
            if (!Uri.TryCreate(logo, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || logo.Length > 1000)
                return Invalid<ShopSettingsResponse>(nameof(request.LogoUrl), "Upload the logo again.");
            business.LogoUrl = logo;
        }

        if (request.Enabled)
        {
            var missing = Missing(business);
            if (missing.Count > 0)
                return Invalid<ShopSettingsResponse>(nameof(request.Enabled), $"Before the shop can open: {string.Join("; ", missing)}.");
        }
        business.ShopEnabled = request.Enabled;
        business.DateUpdated = now;
        business.UpdatedBy = userId.ToString(CultureInfo.InvariantCulture);
        unitOfWork.Update(business);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            logger.LogInformation(ex, "Shop slug {Slug} was taken while saving.", newSlug);
            return Invalid<ShopSettingsResponse>(nameof(request.Slug), "That web address was just taken. Try another.");
        }

        return ApiResponse<ShopSettingsResponse>.Ok(await MapSettingsAsync(business, cancellationToken), "Shop saved");
    }

    public async Task<ApiResponse<ShopSlugCheckResponse>> CheckSlugAsync(long userId, string slug, CancellationToken cancellationToken = default)
    {
        var (business, error) = await OwnerBusinessAsync<ShopSlugCheckResponse>(userId, cancellationToken);
        if (error is not null) return error;
        var clean = NormalizeSlug(slug);
        var reason = clean == business.ShopSlug ? null : await SlugProblemAsync(clean, business.Id, cancellationToken);
        return ApiResponse<ShopSlugCheckResponse>.Ok(new ShopSlugCheckResponse { Slug = clean, Available = reason is null, Reason = reason });
    }

    public async Task<ApiResponse<IReadOnlyCollection<ShopBankOption>>> ListBanksAsync(long userId, CancellationToken cancellationToken = default)
    {
        var (_, error) = await OwnerBusinessAsync<IReadOnlyCollection<ShopBankOption>>(userId, cancellationToken, allowSchool: true);
        if (error is not null) return error;
        try
        {
            var banks = await paystack.ListBanksAsync(cancellationToken);
            // Paystack lists a few banks twice under one code; show each code once.
            return ApiResponse<IReadOnlyCollection<ShopBankOption>>.Ok(banks
                .GroupBy(b => b.Code)
                .Select(g => new ShopBankOption { Name = g.First().Name, Code = g.Key })
                .OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
                .ToList());
        }
        catch (Exception ex) when (ex is PaystackApiException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Couldn't list banks from Paystack.");
            return PaystackDown<IReadOnlyCollection<ShopBankOption>>();
        }
    }

    public async Task<ApiResponse<ResolvedShopBankResponse>> ResolveBankAsync(long userId, ResolveShopBankRequest request, CancellationToken cancellationToken = default)
    {
        var (_, error) = await OwnerBusinessAsync<ResolvedShopBankResponse>(userId, cancellationToken, allowSchool: true);
        if (error is not null) return error;
        var (bankCode, accountNumber, invalid) = CleanBank<ResolvedShopBankResponse>(request.BankCode, request.AccountNumber);
        if (invalid is not null) return invalid;
        try
        {
            var name = await paystack.ResolveAccountNameAsync(accountNumber, bankCode, cancellationToken);
            return ApiResponse<ResolvedShopBankResponse>.Ok(new ResolvedShopBankResponse { AccountName = name });
        }
        catch (PaystackApiException ex) when (ex.StatusCode is >= 400 and < 500)
        {
            return Invalid<ResolvedShopBankResponse>(nameof(request.AccountNumber), "We couldn't find that account. Check the number and bank.");
        }
        catch (Exception ex) when (ex is PaystackApiException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Couldn't resolve a bank account with Paystack.");
            return PaystackDown<ResolvedShopBankResponse>();
        }
    }

    public async Task<ApiResponse<ShopSettingsResponse>> SaveBankAsync(long userId, SaveShopBankRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await OwnerBusinessAsync<ShopSettingsResponse>(userId, cancellationToken, allowSchool: true);
        if (error is not null) return error;
        var (bankCode, accountNumber, invalid) = CleanBank<ShopSettingsResponse>(request.BankCode, request.AccountNumber);
        if (invalid is not null) return invalid;

        try
        {
            // Always check the account with the bank first; the name shown is the bank's, not typed.
            var accountName = await paystack.ResolveAccountNameAsync(accountNumber, bankCode, cancellationToken);
            if (business.PaystackSubaccountCode is { } code)
            {
                await paystack.UpdateSubaccountAsync(code, business.BusinessName, bankCode, accountNumber, Options.FeePercent, business.Email, cancellationToken);
            }
            else
            {
                business.PaystackSubaccountCode = await paystack.CreateSubaccountAsync(
                    business.BusinessName, bankCode, accountNumber, Options.FeePercent, business.Email, cancellationToken);
            }

            business.ShopSettlementBankCode = bankCode;
            business.ShopSettlementBankName = Trimmed(request.BankName, 120);
            business.ShopSettlementAccountNumber = accountNumber;
            business.ShopSettlementAccountName = accountName;
            business.DateUpdated = DateTime.UtcNow;
            business.UpdatedBy = userId.ToString(CultureInfo.InvariantCulture);
            unitOfWork.Update(business);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (PaystackApiException ex) when (ex.StatusCode is >= 400 and < 500)
        {
            logger.LogInformation(ex, "Paystack refused shop bank details for business {BusinessId}.", business.Id);
            return Invalid<ShopSettingsResponse>(nameof(request.AccountNumber), $"Paystack couldn't use that account: {ex.Message}");
        }
        catch (Exception ex) when (ex is PaystackApiException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Couldn't set up the Paystack subaccount for business {BusinessId}.", business.Id);
            return PaystackDown<ShopSettingsResponse>();
        }

        return ApiResponse<ShopSettingsResponse>.Ok(await MapSettingsAsync(business, cancellationToken), "Bank account saved");
    }

    public async Task<ApiResponse<PagedResponse<ShopOrderResponse>>> ListOrdersAsync(
        long userId, ShopOrderStatus? status, int pageNumber, int pageSize, CancellationToken cancellationToken = default)
    {
        var (business, error) = await OwnerBusinessAsync<PagedResponse<ShopOrderResponse>>(userId, cancellationToken);
        if (error is not null) return error;
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100);

        var query = unitOfWork.Query<ShopOrder>()
            .Where(x => x.BusinessId == business.Id && !x.IsDeleted);
        // By default hide checkouts nobody paid for; they're noise for the owner.
        query = status is { } s
            ? query.Where(x => x.Status == s)
            : query.Where(x => x.Status != ShopOrderStatus.AwaitingPayment && x.Status != ShopOrderStatus.PaymentFailed);

        var total = await query.CountAsync(cancellationToken);
        var orders = await query
            .Include(x => x.Items)
            .Include(x => x.Store)
            .Include(x => x.Sale)
            .OrderByDescending(x => x.PaidAtUtc ?? x.DateCreated)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        return ApiResponse<PagedResponse<ShopOrderResponse>>.Ok(new PagedResponse<ShopOrderResponse>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)pageSize),
            Items = orders.Select(MapOrder).ToList()
        });
    }

    public async Task<ApiResponse<ShopOrderResponse>> GetOrderAsync(long userId, long id, CancellationToken cancellationToken = default)
    {
        var (business, error) = await OwnerBusinessAsync<ShopOrderResponse>(userId, cancellationToken);
        if (error is not null) return error;
        var order = await OwnerOrderAsync(business.Id, id, cancellationToken);
        return order is null ? OwnerOrderNotFound() : ApiResponse<ShopOrderResponse>.Ok(MapOrder(order));
    }

    public async Task<ApiResponse<ShopOrderResponse>> UpdateOrderStatusAsync(long userId, long id, ShopOrderStatus status, CancellationToken cancellationToken = default)
    {
        var (business, error) = await OwnerBusinessAsync<ShopOrderResponse>(userId, cancellationToken);
        if (error is not null) return error;
        var order = await OwnerOrderAsync(business.Id, id, cancellationToken);
        if (order is null) return OwnerOrderNotFound();

        var allowed = (order.Status, status) switch
        {
            (ShopOrderStatus.Paid, ShopOrderStatus.Fulfilled) => true,
            (ShopOrderStatus.Paid, ShopOrderStatus.Cancelled) => true,
            (ShopOrderStatus.NeedsAttention, ShopOrderStatus.Cancelled) => true,
            (ShopOrderStatus.AwaitingPayment, ShopOrderStatus.Cancelled) => true,
            _ => false
        };
        if (!allowed)
            return Invalid<ShopOrderResponse>(nameof(UpdateShopOrderStatusRequest.Status), $"An order that is {order.Status} can't be marked {status}.");

        var now = DateTime.UtcNow;
        if (status == ShopOrderStatus.Cancelled && order.Status == ShopOrderStatus.Paid)
        {
            if (!await CancelPaidOrderAsync(order, userId, now, cancellationToken))
                return Invalid<ShopOrderResponse>(nameof(UpdateShopOrderStatusRequest.Status), "This order just changed. Reload and try again.");

            var cancelled = await unitOfWork.Query<ShopOrder>()
                .AsNoTracking()
                .Include(x => x.Items)
                .Include(x => x.Store)
                .Include(x => x.Sale)
                .AsSplitQuery()
                .FirstAsync(x => x.Id == order.Id, cancellationToken);
            return ApiResponse<ShopOrderResponse>.Ok(MapOrder(cancelled), "Order cancelled and stock returned");
        }

        order.Status = status;
        if (status == ShopOrderStatus.Fulfilled) order.FulfilledAtUtc = now;
        if (status == ShopOrderStatus.Cancelled) order.CancelledAtUtc = now;
        order.DateUpdated = now;
        order.UpdatedBy = userId.ToString(CultureInfo.InvariantCulture);
        unitOfWork.Update(order);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ApiResponse<ShopOrderResponse>.Ok(MapOrder(order), status == ShopOrderStatus.Fulfilled ? "Marked fulfilled" : "Order cancelled");
    }

    /// <summary>Cancels a paid order once: its goods go back into stock and its sale leaves the reports.</summary>
    private async Task<bool> CancelPaidOrderAsync(ShopOrder order, long userId, DateTime now, CancellationToken cancellationToken)
    {
        var actor = userId.ToString(CultureInfo.InvariantCulture);
        await using var tx = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var claimed = await unitOfWork.Query<ShopOrder>()
            .Where(x => x.Id == order.Id && x.Status == ShopOrderStatus.Paid)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, ShopOrderStatus.Cancelled)
                .SetProperty(x => x.CancelledAtUtc, now)
                .SetProperty(x => x.DateUpdated, now)
                .SetProperty(x => x.UpdatedBy, actor), cancellationToken);
        if (claimed == 0) return false;

        foreach (var item in order.Items.OrderBy(x => x.ProductId))
        {
            var quantity = item.Quantity;
            await unitOfWork.Query<Product>()
                .Where(p => p.Id == item.ProductId && p.StoreId == order.StoreId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.Quantity, p => p.Quantity + quantity)
                    .SetProperty(p => p.DateUpdated, now), cancellationToken);
        }

        if (order.SaleId is { } saleId)
        {
            await unitOfWork.Query<Sale>()
                .Where(x => x.Id == saleId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.IsDeleted, true)
                    .SetProperty(x => x.DateDeleted, now)
                    .SetProperty(x => x.UpdatedBy, actor), cancellationToken);
        }

        await unitOfWork.CommitTransactionAsync(tx, cancellationToken);
        return true;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static bool IsOpen(Business b) =>
        b.ShopEnabled && !b.IsDeleted && b.DateSuspended == null &&
        b.OrganizationType == OrganizationType.Business &&
        b.ShopSlug != null && b.ShopStoreId != null && !string.IsNullOrEmpty(b.PaystackSubaccountCode);

    private async Task<Business?> FindOpenShopAsync(string slug, CancellationToken cancellationToken)
    {
        if (slug.Length == 0) return null;
        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.ShopSlug == slug && !x.IsDeleted, cancellationToken);
        return business is not null && IsOpen(business) ? business : null;
    }

    /// <summary>What the shop shows. Sold-out products stay, marked as such; checkout refuses them.</summary>
    private IQueryable<Product> ShopProducts(long storeId) =>
        unitOfWork.Query<Product>()
            .Where(x => x.StoreId == storeId && !x.IsDeleted && x.IsActive && x.AvailableOnAutShop == true);

    private async Task<ShopOrder?> LoadOrderAsync(string reference, CancellationToken cancellationToken) =>
        await unitOfWork.Query<ShopOrder>()
            .Include(x => x.Items)
            .Include(x => x.Business)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Reference == reference && !x.IsDeleted, cancellationToken);

    /// <summary>
    /// The order as it is in the database now. Payments are recorded with direct updates, which the copy
    /// already loaded for this request doesn't see.
    /// </summary>
    private async Task<ShopOrder> ReloadOrderAsync(ShopOrder order, CancellationToken cancellationToken) =>
        await unitOfWork.Query<ShopOrder>()
            .AsNoTracking()
            .Include(x => x.Items)
            .Include(x => x.Business)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == order.Id, cancellationToken) ?? order;

    private async Task<ShopOrder?> OwnerOrderAsync(long businessId, long id, CancellationToken cancellationToken) =>
        await unitOfWork.Query<ShopOrder>()
            .Include(x => x.Items)
            .Include(x => x.Store)
            .Include(x => x.Sale)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == businessId && !x.IsDeleted, cancellationToken);

    /// <summary>Only the workspace owner sets up the shop and its bank account.</summary>
    private async Task<(Business Business, ApiResponse<T>? Error)> OwnerBusinessAsync<T>(long userId, CancellationToken cancellationToken, bool allowSchool = false)
    {
        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, cancellationToken);
        if (business is null)
        {
            return (null!, ApiResponse<T>.Failed(StatusCodes.Status403Forbidden, "Only the workspace owner can manage the online shop",
                [new ApiError("OwnerOnly", "Not the workspace owner", null)]));
        }
        // Schools use the same settlement account (and Paystack subaccount) for online fees.
        if (business.OrganizationType != OrganizationType.Business && !(allowSchool && business.OrganizationType == OrganizationType.School))
        {
            return (null!, ApiResponse<T>.Failed(StatusCodes.Status400BadRequest, "Online shops are for Business workspaces",
                [new ApiError("NotABusiness", "Workspace type has no online shop", null)]));
        }
        return (business, null);
    }

    private async Task<string?> SlugProblemAsync(string slug, long businessId, CancellationToken cancellationToken)
    {
        if (!SlugPattern().IsMatch(slug))
            return "Use 3 to 40 lowercase letters, numbers and hyphens, starting and ending with a letter or number.";
        if (slug.Contains("--", StringComparison.Ordinal)) return "Don't use two hyphens in a row.";
        if (ReservedSlugs.Contains(slug)) return "That web address is reserved. Try another.";
        if (await unitOfWork.Query<Business>().AnyAsync(x => x.ShopSlug == slug && x.Id != businessId, cancellationToken))
            return "Another shop already uses that web address.";
        if (await unitOfWork.Query<BusinessShopSlug>().AnyAsync(x => x.Slug == slug && x.BusinessId != businessId, cancellationToken))
            return "Another shop used that web address before. Try another.";
        return null;
    }

    private static List<string> Missing(Business b)
    {
        var missing = new List<string>();
        if (string.IsNullOrEmpty(b.ShopSlug)) missing.Add("pick a web address");
        if (string.IsNullOrEmpty(b.PaystackSubaccountCode)) missing.Add("add the bank account payments go to");
        if (b.ShopStoreId is null) missing.Add("choose the branch whose stock the shop sells");
        return missing;
    }

    private async Task<ShopSettingsResponse> MapSettingsAsync(Business b, CancellationToken cancellationToken)
    {
        var stores = await unitOfWork.Query<Store>()
            .Where(x => x.BusinessId == b.Id && !x.IsDeleted)
            .OrderBy(x => x.Name)
            .Select(x => new ShopStoreOption
            {
                Id = x.Id,
                Name = x.Name,
                ShopProductCount = unitOfWork.Query<Product>().Count(p =>
                    p.StoreId == x.Id && !p.IsDeleted && p.IsActive && p.AvailableOnAutShop == true && p.Quantity > 0)
            })
            .ToListAsync(cancellationToken);

        return new ShopSettingsResponse
        {
            Slug = b.ShopSlug,
            Enabled = b.ShopEnabled,
            Description = b.ShopDescription,
            LogoUrl = b.LogoUrl,
            BusinessName = b.BusinessName,
            ShopStoreId = b.ShopStoreId,
            Stores = stores,
            BankCode = b.ShopSettlementBankCode,
            BankName = b.ShopSettlementBankName,
            AccountNumberMasked = b.ShopSettlementAccountNumber is { Length: >= 4 } n ? $"******{n[^4..]}" : null,
            AccountName = b.ShopSettlementAccountName,
            HasSubaccount = !string.IsNullOrEmpty(b.PaystackSubaccountCode),
            PickupEnabled = b.ShopPickupEnabled,
            PickupNote = b.ShopPickupNote,
            DeliveryAreas = await DeliveryAreasAsync(b.Id, cancellationToken),
            Missing = Missing(b),
            ShopUrl = b.ShopSlug is null ? null : $"{PublicBase()}/{b.ShopSlug}",
            FeePercent = Options.FeePercent,
            FeeFlatNaira = Options.FeeFlatNaira,
            FeeCapNaira = Options.FeeCapNaira,
            PaystackFeeBearer = FeeBearer(),
            LiveMode = paystack.IsConfigured && paystack.IsLiveMode
        };
    }

    private static PublicShopResponse MapPublicShop(Business b) => new()
    {
        Slug = b.ShopSlug!,
        Name = b.BusinessName,
        Description = b.ShopDescription,
        LogoUrl = b.LogoUrl,
        PhoneNumber = b.PhoneNumber,
        Email = b.Email,
        PickupEnabled = b.ShopPickupEnabled,
        PickupNote = b.ShopPickupNote
    };

    private static PublicShopProductResponse? MapPublicProduct(Product p)
    {
        if (ParsePrice(p.Price) is not { } price) return null;
        return new PublicShopProductResponse
        {
            Id = p.Id,
            Name = p.Name,
            Description = p.Description,
            Price = price,
            CompareAtPrice = ParsePrice(p.CompareAtPrice) is { } compare && compare > price ? compare : null,
            Available = p.Quantity,
            Category = p.ProductCategory?.Name,
            Images = ParseImages(p.ProductImagesJson)
        };
    }

    private static PublicShopOrderResponse MapPublicOrder(ShopOrder o) => new()
    {
        Reference = o.Reference,
        ShopSlug = o.Business.ShopSlug ?? string.Empty,
        ShopName = o.Business.BusinessName,
        ShopPhone = o.Business.PhoneNumber,
        ShopEmail = o.Business.Email,
        // The customer sees "paid" for anything after payment; NeedsAttention is the owner's problem to explain.
        Status = o.Status.ToString(),
        CustomerName = o.CustomerName,
        CustomerAddress = o.DeliveryMethod == ShopDeliveryMethod.Delivery ? o.CustomerAddress : null,
        PickupNote = o.DeliveryMethod == ShopDeliveryMethod.Pickup ? o.Business.ShopPickupNote : null,
        SubTotal = o.SubTotal,
        DiscountAmount = o.DiscountAmount,
        DiscountCode = o.DiscountCode,
        DeliveryMethod = o.DeliveryMethod?.ToString(),
        DeliveryArea = o.DeliveryArea,
        DeliveryFee = o.DeliveryFee,
        Total = o.Total,
        Currency = o.Currency,
        DateCreated = o.DateCreated,
        PaidAtUtc = o.PaidAtUtc,
        Items = o.Items.Select(MapItem).ToList()
    };

    private static ShopOrderResponse MapOrder(ShopOrder o) => new()
    {
        Id = o.Id,
        Reference = o.Reference,
        Status = o.Status.ToString(),
        StatusNote = o.StatusNote,
        CustomerName = o.CustomerName,
        CustomerEmail = o.CustomerEmail,
        CustomerPhone = o.CustomerPhone,
        CustomerAddress = o.CustomerAddress,
        CustomerNote = o.CustomerNote,
        SubTotal = o.SubTotal,
        DiscountAmount = o.DiscountAmount,
        DiscountCode = o.DiscountCode,
        DeliveryMethod = o.DeliveryMethod?.ToString(),
        DeliveryArea = o.DeliveryArea,
        DeliveryFee = o.DeliveryFee,
        Total = o.Total,
        AutVentFee = o.AutVentFee,
        Currency = o.Currency,
        StoreId = o.StoreId,
        StoreName = o.Store?.Name,
        SaleId = o.SaleId,
        SaleNumber = o.Sale?.SaleNumber,
        PaymentChannel = o.PaymentChannel,
        DateCreated = o.DateCreated,
        PaidAtUtc = o.PaidAtUtc,
        FulfilledAtUtc = o.FulfilledAtUtc,
        CancelledAtUtc = o.CancelledAtUtc,
        Items = o.Items.Select(MapItem).ToList()
    };

    private static ShopOrderItemResponse MapItem(ShopOrderItem i) => new()
    {
        ProductId = i.ProductId,
        ProductName = i.ProductName,
        UnitPrice = i.UnitPrice,
        Quantity = i.Quantity,
        LineTotal = i.LineTotal
    };

    /// <summary>AutVent's cut, never more than half the order so the shop always gets most of it.</summary>
    private decimal AutVentFee(decimal total)
    {
        var fee = Options.FeeFlatNaira + total * Options.FeePercent / 100m;
        if (Options.FeeCapNaira > 0) fee = Math.Min(fee, Options.FeeCapNaira);
        fee = Math.Min(fee, total / 2m);
        return Math.Max(0, Math.Round(fee, 2, MidpointRounding.AwayFromZero));
    }

    private string FeeBearer() =>
        string.Equals(Options.PaystackFeeBearer, "account", StringComparison.OrdinalIgnoreCase) ? "account" : "subaccount";

    private string PublicBase()
    {
        if (!string.IsNullOrWhiteSpace(Options.PublicBaseUrl)) return Options.PublicBaseUrl.TrimEnd('/');
        var frontend = string.IsNullOrWhiteSpace(appOptions.Value.FrontendBaseUrl) ? "http://localhost:3000" : appOptions.Value.FrontendBaseUrl;
        return $"{frontend.TrimEnd('/')}/shop";
    }

    private static long ToMinor(decimal naira) => (long)Math.Round(naira * 100m, MidpointRounding.AwayFromZero);

    internal static string NormalizeSlug(string? slug) => (slug ?? string.Empty).Trim().ToLowerInvariant();

    private static decimal? ParsePrice(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var cleaned = raw.Replace(",", string.Empty).Replace("₦", string.Empty).Trim();
        return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) && value > 0
            ? Math.Round(value, 2)
            : null;
    }

    private static IReadOnlyCollection<string> ParseImages(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return (JsonSerializer.Deserialize<List<string>>(json) ?? [])
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? Trimmed(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var t = value.Trim();
        return t.Length > max ? t[..max] : t;
    }

    private static (string BankCode, string AccountNumber, ApiResponse<T>? Error) CleanBank<T>(string? bankCode, string? accountNumber)
    {
        var code = (bankCode ?? string.Empty).Trim();
        var number = new string((accountNumber ?? string.Empty).Where(char.IsDigit).ToArray());
        if (code.Length == 0 || code.Length > 20) return (code, number, Invalid<T>("BankCode", "Choose your bank."));
        if (number.Length != 10) return (code, number, Invalid<T>("AccountNumber", "Enter the 10-digit account number."));
        return (code, number, null);
    }

    private static ApiResponse<T> Invalid<T>(string field, string message) =>
        ApiResponse<T>.Failed(StatusCodes.Status400BadRequest, message, [new ApiError("Invalid", message, field)]);

    private static ApiResponse<T> ShopNotFound<T>() =>
        ApiResponse<T>.Failed(StatusCodes.Status404NotFound, "This shop isn't open",
            [new ApiError("ShopNotFound", "No open shop at this address", "slug")]);

    private static ApiResponse<PublicShopOrderResponse> OrderNotFound() =>
        ApiResponse<PublicShopOrderResponse>.Failed(StatusCodes.Status404NotFound, "Order not found",
            [new ApiError("OrderNotFound", "No order with this reference", "reference")]);

    private static ApiResponse<ShopOrderResponse> OwnerOrderNotFound() =>
        ApiResponse<ShopOrderResponse>.Failed(StatusCodes.Status404NotFound, "Order not found",
            [new ApiError("OrderNotFound", "No order with this id", "id")]);

    private static ApiResponse<T> PaystackDown<T>() =>
        ApiResponse<T>.Failed(StatusCodes.Status502BadGateway, "We couldn't reach our payment partner. Please try again in a moment.",
            [new ApiError("PaystackUnavailable", "Payment service unavailable", null)]);

    private async Task SafelyAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "AutShop side effect failed.");
        }
    }
}
