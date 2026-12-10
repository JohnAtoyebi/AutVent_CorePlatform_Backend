namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>One product line of a shop order, with the name and price as they were at checkout.</summary>
public class ShopOrderItem : BaseEntity
{
    public long ShopOrderId { get; set; }
    public virtual ShopOrder ShopOrder { get; set; } = null!;
    public long ProductId { get; set; }
    public virtual Product Product { get; set; } = null!;
    public string ProductName { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public long Quantity { get; set; }
    public decimal LineTotal { get; set; }
}
