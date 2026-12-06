using System.ComponentModel.DataAnnotations;
using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class CreateBusinessRequest
{
    [Required]
    [MaxLength(200)]
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Workspace organization type. Defaults to Business when omitted.
    /// </summary>
    public OrganizationType? OrganizationType { get; init; }

    /// <summary>
    /// Optional for non-commerce orgs; when omitted the first seeded industry is used.
    /// </summary>
    public int? IndustryId { get; init; }

    /// <summary>
    /// Optional for non-commerce orgs; when omitted the first seeded staff range is used.
    /// </summary>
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

    /// <summary>
    /// Module keys the owner ticked during onboarding (e.g. "members", "giving").
    /// Omit to use the organization type's defaults; send [] for none.
    /// </summary>
    [MaxLength(50)]
    public string[]? EnabledModules { get; init; }
}
