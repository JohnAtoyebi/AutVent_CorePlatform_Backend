using System.ComponentModel.DataAnnotations;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class UpsertSubscriptionPlanRequest
{
    /// <summary>Optional catalogue key. Auto-derived from Name when omitted on create.</summary>
    [MaxLength(50)]
    public string? Plan { get; init; }

    [Required]
    [MaxLength(100)]
    public string Name { get; init; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; init; }

    [Range(0, double.MaxValue)]
    public decimal MonthlyPrice { get; init; }

    [Range(0, double.MaxValue)]
    public decimal AnnualPrice { get; init; }

    [Range(0, int.MaxValue)]
    public int? MaxStores { get; init; }

    [Range(0, int.MaxValue)]
    public int? MaxStaff { get; init; }

    [Range(0, int.MaxValue)]
    public int? MaxProducts { get; init; }

    [Range(0, int.MaxValue)]
    public int? MaxPeople { get; init; }

    [Range(0, int.MaxValue)]
    public int? MaxVirtualAccounts { get; init; }

    [Range(0, int.MaxValue)]
    public int? MaxRecurringDues { get; init; }

    public bool IsActive { get; init; } = true;
}
