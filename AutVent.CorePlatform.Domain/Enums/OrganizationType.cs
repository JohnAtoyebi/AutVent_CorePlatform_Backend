namespace AutVent.CorePlatform.Domain.Enums;

/// <summary>
/// Tenant organization shape. Stored on <see cref="Entities.Business"/> so all
/// existing BusinessId FKs keep working while the frontend can open type-specific workspaces.
/// </summary>
public enum OrganizationType
{
    Business = 1,
    Company = 2,
    School = 3,
    Church = 4,
    Ngo = 5,
    Association = 6
}
