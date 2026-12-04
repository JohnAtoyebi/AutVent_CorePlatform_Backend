using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;

namespace AutVent.CorePlatform.Api.Services;

public sealed class RoleSeeder(IUnitOfWork unitOfWork)
{
    private const string SystemActor = "system";

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var defaultRoles = new[]
        {
            ("Owner", "Full access to all business operations and settings", true),
            ("Admin", "Manages store operations, staff, and configurations", true),
            ("Staff", "Handles day-to-day store activities such as sales and inventory", true),
            ("Viewer", "Read-only access to store data and reports", true),
            // People who joined with a workspace join link: a login, but no access to workspace records.
            ("Member", "Joined with a workspace link; can sign in but sees no workspace records", false),
            ("BackOfficeAdmin", "Full AutVent control-plane access", false),
            ("BackOfficeSupport", "Support and tenant operations without operator management", false),
            ("BackOfficeAnalyst", "Read-focused control-plane access for reporting", false)
        };

        foreach (var (name, description, isDefault) in defaultRoles)
        {
            var exists = unitOfWork.Query<Role>()
                .Any(x => x.Name.ToLower() == name.ToLower());

            if (!exists)
            {
                await unitOfWork.CreateAsync(new Role
                {
                    Name = name,
                    Description = description,
                    IsDefault = isDefault,
                    IsActive = true,
                    CreatedBy = SystemActor,
                    DateCreated = DateTime.UtcNow
                }, cancellationToken);
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
