using System.ComponentModel.DataAnnotations;
using AutVent.CorePlatform.Api.Common.Validation;
using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Common.Requests;

/// <summary>
/// Partial update: a null field keeps the saved value; a blank optional field clears it.
/// </summary>
public sealed class UpdateBusinessRequest
{
    [MaxLength(200)]
    public string? Name { get; init; }

    public OrganizationType? OrganizationType { get; init; }

    public int? IndustryId { get; init; }

    public int? StaffRangeId { get; init; }

    [MaxLength(1000)]
    public string? LogoUrl { get; init; }

    [OptionalEmailAddress]
    [MaxLength(200)]
    public string? Email { get; init; }

    [OptionalPhone]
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
