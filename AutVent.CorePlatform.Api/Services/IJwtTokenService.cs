using AutVent.CorePlatform.Domain.Entities;

namespace AutVent.CorePlatform.Api.Services;

public interface IJwtTokenService
{
    string GenerateAccessToken(User user);
    (string Token, DateTime ExpiresAt) GenerateAccessTokenWithExpiry(User user);
    (string Token, DateTime ExpiresAt) GenerateRefreshToken();

    /// <summary>
    /// A two-minute token that only opens the live-update hubs. The browser can't read the real
    /// access token (it's in an httpOnly cookie), so the web app asks for one of these instead.
    /// </summary>
    (string Token, DateTime ExpiresAt) GenerateRealtimeTicket(User user);
}
