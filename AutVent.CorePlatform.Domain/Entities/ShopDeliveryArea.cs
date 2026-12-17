namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>Somewhere a business delivers online orders to, and what it charges, e.g. "Outside Lagos".</summary>
public class ShopDeliveryArea : BaseEntity
{
    public long BusinessId { get; set; }
    public virtual Business Business { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    /// <summary>0 means free delivery.</summary>
    public decimal Fee { get; set; }
    public int SortOrder { get; set; }
}
