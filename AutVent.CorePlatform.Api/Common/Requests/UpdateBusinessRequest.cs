using System.ComponentModel.DataAnnotations;
using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class UpdateBusinessRequest
{
    [MaxLength(200)]
    public string? Name { get; init; }

    public OrganizationType? OrganizationType { get; init; }

    public int? IndustryId { get; init; }

    public int? StaffRangeId { get; init; }

    [MaxLength(1000)]
    public string? LogoUrl { get; init; }

    [EmailAddress]
    [MaxLength(200)]
    public string? Email { get; init; }

    [Phone]
    [MaxLength(20)]
    public string? PhoneNumber { get; init; }

    [MaxLength(500)]
    public string? Website { get; init; }

    [MaxLength(500)]
    public string? Address { get; init; }

    [MaxLength(100)]
    public string? City { get; init; }

    [MaxLength(100)]
    public string? State { get; init; }

    [MaxLength(100)]
    public string? Country { get; init; }

    /// <summary>
    /// A church's denomination, an NGO's focus or an association's category. Free text.
    /// </summary>
    [MaxLength(120)]
    public string? Category { get; init; }
}
