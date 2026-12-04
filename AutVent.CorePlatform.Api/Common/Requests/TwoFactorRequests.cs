using System.ComponentModel.DataAnnotations;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class VerifyTwoFactorRequest
{
    [Required]
    [MaxLength(200)]
    public string ChallengeToken { get; init; } = string.Empty;

    [Required]
    [MaxLength(12)]
    public string Code { get; init; } = string.Empty;
}

public sealed class ResendTwoFactorRequest
{
    [Required]
    [MaxLength(200)]
    public string ChallengeToken { get; init; } = string.Empty;
}

public sealed class UpdateTwoFactorRequest
{
    public bool Enabled { get; init; }

    /// <summary>Needed to turn two-step sign-in off.</summary>
    public string? CurrentPassword { get; init; }
}
