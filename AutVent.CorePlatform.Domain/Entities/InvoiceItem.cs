namespace AutVent.CorePlatform.Domain.Entities;

public class InvoiceItem : BaseEntity
{
    public long InvoiceId { get; set; }
    public virtual Invoice Invoice { get; set; } = null!;
    /// <summary>A store product; empty for a free-text line such as a service.</summary>
    public long? ProductId { get; set; }
    public virtual Product? Product { get; set; }

    /// <summary>What the line is for, when it isn't a product, e.g. "Website design".</summary>
    public string? Description { get; set; }
    public long Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Discount { get; set; }
    public decimal LineTotal { get; set; } // (Quantity * UnitPrice) - Discount
}
