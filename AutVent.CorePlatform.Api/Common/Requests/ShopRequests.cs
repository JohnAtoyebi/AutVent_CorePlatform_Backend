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
    public List<ShopCheckoutItemRequest> Items { get; set; } = [];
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
