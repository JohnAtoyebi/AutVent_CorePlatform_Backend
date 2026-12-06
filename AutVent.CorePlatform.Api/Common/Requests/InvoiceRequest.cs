using System.ComponentModel.DataAnnotations;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.AspNetCore.Http;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class CreateInvoiceItemRequest
{
    /// <summary>Required on a store invoice; an organization's line can use Description instead.</summary>
    public long? ProductId { get; init; }

    /// <summary>Free-text line, e.g. "Website design". Used when there's no product.</summary>
    [MaxLength(300)]
    public string? Description { get; init; }

    [Range(1, long.MaxValue)]
    public long Quantity { get; init; }

    [Range(0.01, double.MaxValue)]
    public decimal UnitPrice { get; init; }

    [Range(0, double.MaxValue)]
    public decimal Discount { get; init; }
}

public sealed class CreateInvoiceRequest
{
    public long? CustomerId { get; init; }

    /// <summary>An organization's client (OrgPerson) to bill. Organization invoices only.</summary>
    public long? ClientId { get; init; }

    [Required]
    public DateTime IssueDate { get; init; }

    [Required]
    public DateTime DueDate { get; init; }

    [Required]
    [EnumDataType(typeof(InvoicePaymentTerms))]
    public InvoicePaymentTerms PaymentTerms { get; init; }

    [EnumDataType(typeof(SaleDiscountType))]
    public SaleDiscountType? DiscountType { get; init; }

    [Range(0, double.MaxValue)]
    public decimal DiscountValue { get; init; }

    /// <summary>Tax/VAT rate as percentage (e.g., 7.5 for 7.5%).</summary>
    [Range(0, 100)]
    public decimal TaxAmount { get; init; } = 7.5m;

    [Required]
    [EnumDataType(typeof(SalePaymentMethod))]
    public SalePaymentMethod PaymentMethod { get; init; }

    [MaxLength(500)]
    public string? Notes { get; init; }

    /// <summary>Optional invoice document file (PDF, etc.) to send to customer email.</summary>
    public IFormFile? InvoiceDocument { get; init; }

    [Required]
    [MinLength(1)]
    public List<CreateInvoiceItemRequest> Items { get; init; } = new();
}

public sealed class UpdateInvoiceRequest
{
    public long? CustomerId { get; init; }

    /// <summary>An organization's client (OrgPerson) to bill. Organization invoices only.</summary>
    public long? ClientId { get; init; }

    [Required]
    public DateTime IssueDate { get; init; }

    [Required]
    public DateTime DueDate { get; init; }

    [Required]
    [EnumDataType(typeof(InvoicePaymentTerms))]
    public InvoicePaymentTerms PaymentTerms { get; init; }

    [EnumDataType(typeof(SaleDiscountType))]
    public SaleDiscountType? DiscountType { get; init; }

    [Range(0, double.MaxValue)]
    public decimal DiscountValue { get; init; }

    /// <summary>Tax/VAT rate as percentage (e.g., 7.5 for 7.5%).</summary>
    [Range(0, 100)]
    public decimal TaxAmount { get; init; } 

    [Required]
    [EnumDataType(typeof(SalePaymentMethod))]
    public SalePaymentMethod PaymentMethod { get; init; }

    [MaxLength(500)]
    public string? Notes { get; init; }

    [Required]
    [MinLength(1)]
    public List<CreateInvoiceItemRequest> Items { get; init; } = new();
}

public sealed class RecordInvoicePaymentRequest
{
    [Required]
    [Range(0.01, double.MaxValue)]
    public decimal AmountPaid { get; init; }

    [Required]
    [EnumDataType(typeof(SalePaymentMethod))]
    public SalePaymentMethod PaymentMethod { get; init; }
}

public sealed class MarkInvoiceAsSentRequest
{
    /// <summary>Optional invoice document file (PDF, etc.) to send to customer email.</summary>
    public IFormFile? InvoiceDocument { get; init; }
}
