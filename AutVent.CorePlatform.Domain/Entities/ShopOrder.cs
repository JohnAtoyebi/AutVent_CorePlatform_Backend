using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>An order a customer placed on a business's AutShop page.</summary>
public class ShopOrder : BaseEntity
{
    /// <summary>Paystack reference, avshop_…; also what the customer's order page is keyed by.</summary>
    public string Reference { get; set; } = string.Empty;
    public long BusinessId { get; set; }
    public virtual Business Business { get; set; } = null!;
    /// <summary>The branch whose stock the order reduces (the shop branch at checkout time).</summary>
    public long StoreId { get; set; }
    public virtual Store Store { get; set; } = null!;

    public string CustomerName { get; set; } = string.Empty;
    public string CustomerEmail { get; set; } = string.Empty;
    public string CustomerPhone { get; set; } = string.Empty;
    /// <summary>Optional; the business uses it to arrange getting the order to the customer.</summary>
    public string? CustomerAddress { get; set; }
    public string? CustomerNote { get; set; }

    /// <summary>The items alone, before any discount or delivery fee.</summary>
    public decimal SubTotal { get; set; }
    public long? DiscountCodeId { get; set; }
    public virtual ShopDiscountCode? Discount { get; set; }
    /// <summary>The code as it was typed at checkout, kept even if the code is later removed.</summary>
    public string? DiscountCode { get; set; }
    public decimal DiscountAmount { get; set; }
    /// <summary>Null when the shop hasn't set up pickup or delivery and arranges it with the customer.</summary>
    public ShopDeliveryMethod? DeliveryMethod { get; set; }
    public string? DeliveryArea { get; set; }
    public decimal DeliveryFee { get; set; }
    /// <summary>What the customer pays: SubTotal - DiscountAmount + DeliveryFee.</summary>
    public decimal Total { get; set; }
    /// <summary>AutVent's cut of this order, taken by Paystack as the transaction charge.</summary>
    public decimal AutVentFee { get; set; }
    public string Currency { get; set; } = "NGN";
    public string? PaystackSubaccountCode { get; set; }

    public ShopOrderStatus Status { get; set; } = ShopOrderStatus.AwaitingPayment;
    public DateTime? PaidAtUtc { get; set; }
    public DateTime? FulfilledAtUtc { get; set; }
    public DateTime? CancelledAtUtc { get; set; }
    public long? PaystackTransactionId { get; set; }
    public string? PaymentChannel { get; set; }
    /// <summary>Why it needs attention, e.g. which product ran out.</summary>
    public string? StatusNote { get; set; }

    /// <summary>The POS-style sale recorded once paid. Set means "already recorded": never record twice.</summary>
    public long? SaleId { get; set; }
    public virtual Sale? Sale { get; set; }

    public virtual ICollection<ShopOrderItem> Items { get; set; } = new List<ShopOrderItem>();
}
