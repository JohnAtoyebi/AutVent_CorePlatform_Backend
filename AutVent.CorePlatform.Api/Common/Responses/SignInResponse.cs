using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class SignInResponse
{
    public long UserId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string EmailAddress { get; init; } = string.Empty;
    public string AccessToken { get; init; } = string.Empty;
    public DateTime AccessTokenExpiresAtUtc { get; init; }
    public string RefreshToken { get; init; } = string.Empty;
    public DateTime RefreshTokenExpiresAtUtc { get; init; }
    public bool IsBusinessCreated { get; init; }
    /// <summary>Present when the user already created an organization tenant.</summary>
    public OrganizationType? OrganizationType { get; init; }

    /// <summary>
    /// True when the password was right but an emailed code is still needed. No tokens are
    /// returned then: send <see cref="TwoFactorToken"/> and the code to verify-two-factor.
    /// </summary>
    public bool RequiresTwoFactor { get; init; }
    public string? TwoFactorToken { get; init; }
    public DateTime? TwoFactorExpiresAtUtc { get; init; }
}
