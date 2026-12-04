using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

internal static class RefreshTokenRevocation
{
    private const string SystemActor = "system";

    public static async Task RevokeAllForUserAsync(
        IUnitOfWork unitOfWork,
        long userId,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var tokens = await unitOfWork.Query<RefreshToken>()
            .Where(x =>
                x.UserId == userId &&
                !x.IsRevoked &&
                !x.IsUsed &&
                x.IsActive)
            .ToListAsync(cancellationToken);

        foreach (var token in tokens)
        {
            token.IsRevoked = true;
            token.IsActive = false;
            token.DateUpdated = now;
            token.UpdatedBy = SystemActor;
            unitOfWork.Update(token);
        }
    }
}
