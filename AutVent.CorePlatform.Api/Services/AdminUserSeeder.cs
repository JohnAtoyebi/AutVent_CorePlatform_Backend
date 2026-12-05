using AutVent.CorePlatform.Api.Common.Security;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public sealed class AdminUserSeeder(IUnitOfWork unitOfWork, IConfiguration configuration)
{
    private const string SystemActor = "system";

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var adminRole = await unitOfWork.Query<Role>()
            .FirstOrDefaultAsync(x => x.Name == "BackOfficeAdmin" && x.BusinessId == null, cancellationToken);

        if (adminRole is null)
        {
            throw new InvalidOperationException("BackOfficeAdmin role is missing. Run role seeding first.");
        }

        var adminEmail = configuration["AdminSeed:Email"]?.Trim().ToLowerInvariant()
            ?? "hello@autvent.com";
        var adminPassword = configuration["AdminSeed:Password"];

        var existing = await unitOfWork.Query<User>()
            .FirstOrDefaultAsync(x => x.EmailAddress.ToLower() == adminEmail, cancellationToken);

        // Never overwrite an existing admin password on every boot.
        if (existing is not null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(adminPassword))
        {
            // Skip creating a default admin in environments without an explicit seed password.
            return;
        }

        var adminPhone = configuration["AdminSeed:Phone"]?.Trim() ?? "08000000000";
        var phoneTaken = await unitOfWork.Query<User>()
            .AnyAsync(x => x.PhoneNumber == adminPhone, cancellationToken);
        if (phoneTaken)
        {
            throw new InvalidOperationException(
                $"AdminSeed:Phone is already used by another user. Set a unique AdminSeed:Phone to seed admin '{adminEmail}'.");
        }

        var now = DateTime.UtcNow;
        var adminUser = new User
        {
            FullName = "System Admin",
            EmailAddress = adminEmail,
            PhoneNumber = adminPhone,
            Password = PasswordHasher.Hash(adminPassword),
            IsEmailVerified = true,
            IsActive = true,
            RoleId = adminRole.Id,
            CreatedBy = SystemActor,
            DateCreated = now
        };

        await unitOfWork.CreateAsync(adminUser, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
