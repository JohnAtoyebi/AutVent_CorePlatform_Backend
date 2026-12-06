using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AutVent.CorePlatform.Api.Common.Security;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.IdentityModel.Tokens;

namespace AutVent.CorePlatform.Api.Services;

public sealed class JwtTokenService(IConfiguration configuration) : IJwtTokenService
{
    public string GenerateAccessToken(User user) => GenerateAccessTokenWithExpiry(user).Token;

    public const string ScopeClaim = "scope";
    public const string RealtimeScope = "realtime";

    public (string Token, DateTime ExpiresAt) GenerateRealtimeTicket(User user) =>
        Generate(user, TimeSpan.FromMinutes(2), RealtimeScope);

    public (string Token, DateTime ExpiresAt) GenerateAccessTokenWithExpiry(User user) => Generate(user, null, null);

    private (string Token, DateTime ExpiresAt) Generate(User user, TimeSpan? lifetime, string? scope)
    {
        var jwt = configuration.GetSection("Jwt").Get<JwtOptions>()
            ?? throw new InvalidOperationException("JWT settings are missing.");

        if (string.IsNullOrWhiteSpace(jwt.Key) || string.IsNullOrWhiteSpace(jwt.Issuer) || string.IsNullOrWhiteSpace(jwt.Audience))
            throw new InvalidOperationException("JWT settings are invalid.");

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var expiresAt = lifetime is { } span
            ? DateTime.UtcNow.Add(span)
            : DateTime.UtcNow.AddMinutes(jwt.ExpiryMinutes <= 0 ? 60 : jwt.ExpiryMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.EmailAddress),
            new(JwtRegisteredClaimNames.Name, user.FullName),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };

        // Only system roles go in the token. Workspace roles are checked against the database,
        // and their names are chosen by workspace owners, so they must never read as a
        // back-office role.
        if (!string.IsNullOrWhiteSpace(user.Role?.Name) && user.Role.BusinessId is null)
        {
            claims.Add(new Claim(ClaimTypes.Role, user.Role.Name));
        }

        if (scope is not null)
        {
            claims.Add(new Claim(ScopeClaim, scope));
        }

        var token = new JwtSecurityToken(
            issuer: jwt.Issuer,
            audience: jwt.Audience,
            claims: claims,
            expires: expiresAt,
            signingCredentials: credentials);

        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }

    public (string Token, DateTime ExpiresAt) GenerateRefreshToken()
    {
        var jwt = configuration.GetSection("Jwt").Get<JwtOptions>()
            ?? throw new InvalidOperationException("JWT settings are missing.");

        var expiryDays = jwt.RefreshTokenExpiryDays <= 0 ? 7 : jwt.RefreshTokenExpiryDays;
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        return (token, DateTime.UtcNow.AddDays(expiryDays));
    }
}
