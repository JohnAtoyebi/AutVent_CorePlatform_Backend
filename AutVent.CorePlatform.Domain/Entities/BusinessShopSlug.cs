namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>A shop slug a business used before. Links to it redirect to the business's current slug.</summary>
public class BusinessShopSlug : BaseEntity
{
    public string Slug { get; set; } = string.Empty;
    public long BusinessId { get; set; }
    public virtual Business Business { get; set; } = null!;
}
