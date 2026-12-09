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

    /// <summary>"edu" when the person is using AutVent Edu, so the code email looks like Edu. Empty otherwise.</summary>
    [MaxLength(20)]
    public string? App { get; init; }
}

public sealed class UpdateTwoFactorRequest
{
    public bool Enabled { get; init; }

    /// <summary>Needed to turn two-step sign-in off.</summary>
    public string? CurrentPassword { get; init; }
}
