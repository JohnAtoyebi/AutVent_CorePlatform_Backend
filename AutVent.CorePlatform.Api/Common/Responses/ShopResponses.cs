namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class PublicShopResponse
{
    public string Slug { get; init; } = string.Empty;
    /// <summary>Set when the slug asked for is an old one: send the customer to this slug instead.</summary>
    public string? RedirectToSlug { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string? LogoUrl { get; init; }
    public string? PhoneNumber { get; init; }
    public string? Email { get; init; }
    public string Currency { get; init; } = "NGN";
    /// <summary>Categories that have something on sale right now, for browsing.</summary>
    public IReadOnlyCollection<PublicShopCategoryResponse> Categories { get; set; } = [];
    public bool PickupEnabled { get; init; }
    public string? PickupNote { get; init; }
    /// <summary>Where the shop delivers. Empty with pickup off means the shop arranges it with each customer.</summary>
    public IReadOnlyCollection<ShopDeliveryAreaResponse> DeliveryAreas { get; set; } = [];
    /// <summary>Whether checkout should offer a box for a discount code.</summary>
    public bool HasDiscountCodes { get; set; }
}

public sealed class ShopDeliveryAreaResponse
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public decimal Fee { get; init; }
}

/// <summary>A cart at today's prices and stock. Products no longer sold online are left out.</summary>
public sealed class ShopQuoteResponse
{
    public IReadOnlyCollection<PublicShopProductResponse> Products { get; init; } = [];
    public decimal SubTotal { get; init; }
    /// <summary>Set only when the code asked for works on this cart.</summary>
    public string? DiscountCode { get; init; }
    public decimal DiscountAmount { get; init; }
    /// <summary>Why the code asked for doesn't work.</summary>
    public string? DiscountProblem { get; init; }
}

public sealed class ShopDiscountResponse
{
    public long Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public decimal Value { get; init; }
    public decimal? MinimumOrder { get; init; }
    public int? MaxUses { get; init; }
    public bool OncePerCustomer { get; init; }
    public DateOnly? LastDay { get; init; }
    public bool IsActive { get; init; }
    public bool Expired { get; init; }
    /// <summary>Paid orders that used it.</summary>
    public int TimesUsed { get; init; }
    /// <summary>What it has taken off those orders altogether.</summary>
    public decimal TotalDiscounted { get; init; }
}

public sealed class PublicShopCategoryResponse
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public int ProductCount { get; init; }
}

public sealed class PublicShopProductResponse
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public decimal Price { get; init; }
    public decimal? CompareAtPrice { get; init; }
    public long Available { get; init; }
    public string? Category { get; init; }
    public IReadOnlyCollection<string> Images { get; init; } = [];
}

public sealed class ShopCheckoutResponse
{
    public string PaymentUrl { get; init; } = string.Empty;
    public string Reference { get; init; } = string.Empty;
}

public sealed class ShopOrderItemResponse
{
    public long ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public decimal UnitPrice { get; init; }
    public long Quantity { get; init; }
    public decimal LineTotal { get; init; }
}

/// <summary>What the customer's order page shows.</summary>
public sealed class PublicShopOrderResponse
{
    public string Reference { get; init; } = string.Empty;
    public string ShopSlug { get; init; } = string.Empty;
    public string ShopName { get; init; } = string.Empty;
    public string? ShopPhone { get; init; }
    public string? ShopEmail { get; init; }
    /// <summary>AwaitingPayment, Paid, Fulfilled, Cancelled, PaymentFailed, NeedsAttention.</summary>
    public string Status { get; init; } = string.Empty;
    public string CustomerName { get; init; } = string.Empty;
    public string? CustomerAddress { get; init; }
    public string? PickupNote { get; init; }
    public decimal SubTotal { get; init; }
    public decimal DiscountAmount { get; init; }
    public string? DiscountCode { get; init; }
    /// <summary>Pickup, Delivery, or null when the shop arranges it with the customer.</summary>
    public string? DeliveryMethod { get; init; }
    public string? DeliveryArea { get; init; }
    public decimal DeliveryFee { get; init; }
    public decimal Total { get; init; }
    public string Currency { get; init; } = "NGN";
    public DateTime DateCreated { get; init; }
    public DateTime? PaidAtUtc { get; init; }
    public IReadOnlyCollection<ShopOrderItemResponse> Items { get; init; } = [];
}

public sealed class ShopOrderResponse
{
    public long Id { get; init; }
    public string Reference { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string? StatusNote { get; init; }
    public string CustomerName { get; init; } = string.Empty;
    public string CustomerEmail { get; init; } = string.Empty;
    public string CustomerPhone { get; init; } = string.Empty;
    public string? CustomerAddress { get; init; }
    public string? CustomerNote { get; init; }
    public decimal SubTotal { get; init; }
    public decimal DiscountAmount { get; init; }
    public string? DiscountCode { get; init; }
    /// <summary>Pickup, Delivery, or null when the shop arranges it with the customer.</summary>
    public string? DeliveryMethod { get; init; }
    public string? DeliveryArea { get; init; }
    public decimal DeliveryFee { get; init; }
    public decimal Total { get; init; }
    public decimal AutVentFee { get; init; }
    public string Currency { get; init; } = "NGN";
    public long StoreId { get; init; }
    public string? StoreName { get; init; }
    public long? SaleId { get; init; }
    public string? SaleNumber { get; init; }
    public string? PaymentChannel { get; init; }
    public DateTime DateCreated { get; init; }
    public DateTime? PaidAtUtc { get; init; }
    public DateTime? FulfilledAtUtc { get; init; }
    public DateTime? CancelledAtUtc { get; init; }
    public IReadOnlyCollection<ShopOrderItemResponse> Items { get; init; } = [];
}

public sealed class ShopStoreOption
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    /// <summary>Products marked for AutShop with stock above 0 at this branch.</summary>
    public int ShopProductCount { get; init; }
}

public sealed class ShopSettingsResponse
{
    public string? Slug { get; init; }
    public bool Enabled { get; init; }
    public string? Description { get; init; }
    public string? LogoUrl { get; init; }
    public string BusinessName { get; init; } = string.Empty;
    public long? ShopStoreId { get; init; }
    public IReadOnlyCollection<ShopStoreOption> Stores { get; init; } = [];
    public string? BankCode { get; init; }
    public string? BankName { get; init; }
    /// <summary>Last four digits only.</summary>
    public string? AccountNumberMasked { get; init; }
    public string? AccountName { get; init; }
    public bool HasSubaccount { get; init; }
    public bool PickupEnabled { get; init; }
    public string? PickupNote { get; init; }
    public IReadOnlyCollection<ShopDeliveryAreaResponse> DeliveryAreas { get; init; } = [];
    /// <summary>What's still missing before the shop can be switched on.</summary>
    public IReadOnlyCollection<string> Missing { get; init; } = [];
    public string? ShopUrl { get; init; }
    public decimal FeePercent { get; init; }
    public decimal FeeFlatNaira { get; init; }
    public decimal FeeCapNaira { get; init; }
    public string PaystackFeeBearer { get; init; } = "subaccount";
    public bool LiveMode { get; init; }
}

public sealed class ShopSlugCheckResponse
{
    public string Slug { get; init; } = string.Empty;
    public bool Available { get; init; }
    public string? Reason { get; init; }
}

public sealed class ShopBankOption
{
    public string Name { get; init; } = string.Empty;
    public string Code { get; init; } = string.Empty;
}

public sealed class ResolvedShopBankResponse
{
    public string AccountName { get; init; } = string.Empty;
}
