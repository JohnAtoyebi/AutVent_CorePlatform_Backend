using System.ComponentModel.DataAnnotations;
using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class CreateAdminOperatorRequest
{
    [Required]
    [MaxLength(200)]
    public string FullName { get; init; } = string.Empty;

    [Required]
    [EmailAddress]
    [MaxLength(200)]
    public string EmailAddress { get; init; } = string.Empty;

    [Required]
    [Phone]
    [MaxLength(20)]
    public string PhoneNumber { get; init; } = string.Empty;

    [MaxLength(100)]
    public string? Password { get; init; }

    /// <summary>BackOffice* role id. Defaults to BackOfficeAdmin when omitted.</summary>
    public long? RoleId { get; init; }

    /// <summary>Optional explicit ControlPlane permission ids (overrides role defaults when set).</summary>
    public IReadOnlyList<long>? PermissionIds { get; init; }
}

public sealed class UpdateAdminOperatorAccessRequest
{
    public long? RoleId { get; init; }

    /// <summary>When provided (including empty), replaces the operator's explicit permissions.</summary>
    public IReadOnlyList<long>? PermissionIds { get; init; }
}

public sealed class ProvisionMerchantRequest
{
    [Required]
    [MaxLength(200)]
    public string FullName { get; init; } = string.Empty;

    [Required]
    [EmailAddress]
    [MaxLength(200)]
    public string EmailAddress { get; init; } = string.Empty;

    [Required]
    [Phone]
    [MaxLength(20)]
    public string PhoneNumber { get; init; } = string.Empty;

    [MaxLength(100)]
    public string? Password { get; init; }

    [Required]
    [MaxLength(200)]
    public string BusinessName { get; init; } = string.Empty;

    public OrganizationType? OrganizationType { get; init; }

    public int? IndustryId { get; init; }

    public int? StaffRangeId { get; init; }

    [MaxLength(100)]
    public string? Country { get; init; }

    [MaxLength(500)]
    public string? Address { get; init; }
}