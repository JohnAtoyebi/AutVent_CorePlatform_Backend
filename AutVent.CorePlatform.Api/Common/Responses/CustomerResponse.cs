namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class CustomerResponse
{
    public long CustomerId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string PhoneNumber { get; init; } = string.Empty;
    public string? Email { get; init; }
    public string? Address { get; init; }
    public long StoreId { get; init; }

    // From all their sales. Filled on the customer list; null elsewhere.
    public decimal? TotalSpent { get; set; }
    public int? OrderCount { get; set; }
    public decimal? OutstandingBalance { get; set; }
    public DateTime? LastPurchaseAt { get; set; }
}
