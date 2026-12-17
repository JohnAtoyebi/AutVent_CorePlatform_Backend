using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>A code customers type at the online shop's checkout to pay less for their items.</summary>
public class ShopDiscountCode : BaseEntity
{
    public long BusinessId { get; set; }
    public virtual Business Business { get; set; } = null!;
    /// <summary>Always upper case.</summary>
    public string Code { get; set; } = string.Empty;
    public SaleDiscountType Type { get; set; }
    /// <summary>A percentage (1 to 100) or an amount in naira, depending on the type.</summary>
    public decimal Value { get; set; }
    public decimal? MinimumOrder { get; set; }
    /// <summary>How many paid orders can use it. Null means no limit.</summary>
    public int? MaxUses { get; set; }
    public bool OncePerCustomer { get; set; }
    /// <summary>The code stops working at this moment.</summary>
    public DateTime? EndsAtUtc { get; set; }
}
