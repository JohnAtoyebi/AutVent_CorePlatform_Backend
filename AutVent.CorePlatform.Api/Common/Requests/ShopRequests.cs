using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class ShopCheckoutItemRequest
{
    public long ProductId { get; set; }
    public long Quantity { get; set; }
}

/// <summary>A customer's cart at checkout. Prices come from the database, never from here.</summary>
public sealed class ShopCheckoutRequest
{
    public string FullName { get; set; } = string.Empty;
    public string EmailAddress { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string? Note { get; set; }
    public ShopDeliveryMethod? DeliveryMethod { get; set; }
    public long? DeliveryAreaId { get; set; }
    public string? DiscountCode { get; set; }
    /// <summary>The total the customer was shown. When it no longer matches, they're asked to look again instead of being charged.</summary>
    public decimal? ExpectedTotal { get; set; }
    public List<ShopCheckoutItemRequest> Items { get; set; } = [];
}

/// <summary>Asks what a cart costs right now, optionally with a discount code.</summary>
public sealed class ShopQuoteRequest
{
    public string? DiscountCode { get; set; }
    public List<ShopCheckoutItemRequest> Items { get; set; } = [];
}

public sealed class ShopDeliveryAreaRequest
{
    /// <summary>Null for a new area.</summary>
    public long? Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Fee { get; set; }
}

/// <summary>Replaces the shop's pickup and delivery setup. Areas left out are removed.</summary>
public sealed class SaveShopDeliveryRequest
{
    public bool PickupEnabled { get; set; }
    public string? PickupNote { get; set; }
    public List<ShopDeliveryAreaRequest> Areas { get; set; } = [];
}

public sealed class CreateShopDiscountRequest
{
    public string Code { get; set; } = string.Empty;
    public SaleDiscountType Type { get; set; }
    public decimal Value { get; set; }
    public decimal? MinimumOrder { get; set; }
    public int? MaxUses { get; set; }
    public bool OncePerCustomer { get; set; }
    /// <summary>The last day it works, in Nigerian time.</summary>
    public DateOnly? LastDay { get; set; }
}

public sealed class UpdateShopDiscountRequest
{
    public bool IsActive { get; set; }
}

public sealed class SaveShopSettingsRequest
{
    public string? Slug { get; set; }
    public string? Description { get; set; }
    /// <summary>When set, replaces the workspace logo.</summary>
    public string? LogoUrl { get; set; }
    public long? ShopStoreId { get; set; }
    public bool Enabled { get; set; }
}

public sealed class ResolveShopBankRequest
{
    public string BankCode { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;
}

public sealed class SaveShopBankRequest
{
    public string BankCode { get; set; } = string.Empty;
    public string? BankName { get; set; }
    public string AccountNumber { get; set; } = string.Empty;
}

public sealed class UpdateShopOrderStatusRequest
{
    public ShopOrderStatus Status { get; set; }
}
