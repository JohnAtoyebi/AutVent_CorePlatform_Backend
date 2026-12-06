using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

public class Invoice : BaseEntity
{
    public string InvoiceNumber { get; set; } = string.Empty;
    /// <summary>Set for a shop's invoices; organizations (companies) have no store.</summary>
    public long? StoreId { get; set; }
    public virtual Store? Store { get; set; }

    /// <summary>Set for an organization's invoices, which are billed from the business itself.</summary>
    public long? BusinessId { get; set; }
    public virtual Business? Business { get; set; }

    /// <summary>An organization's client (an OrgPerson) being billed, in place of a store customer.</summary>
    public long? ClientId { get; set; }
    public virtual OrgPerson? Client { get; set; }
    public long? CustomerId { get; set; }
    public virtual Customer? Customer { get; set; }
    public DateTime IssueDate { get; set; }
    public DateTime DueDate { get; set; }
    public InvoicePaymentTerms PaymentTerms { get; set; }
    public decimal SubTotal { get; set; }
    public SaleDiscountType? DiscountType { get; set; }
    public decimal DiscountValue { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal VatRate { get; set; } = 7.5m;
    public decimal VatAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal AmountPaid { get; set; }
    public decimal BalanceRemaining { get; set; }
    public SalePaymentMethod PaymentMethod { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;
    public string? Notes { get; set; }
    public virtual ICollection<InvoiceItem> InvoiceItems { get; set; } = new List<InvoiceItem>();
}
