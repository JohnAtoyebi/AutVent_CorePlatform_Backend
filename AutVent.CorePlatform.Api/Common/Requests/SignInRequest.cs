using System.ComponentModel.DataAnnotations;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class SignInRequest
{
    [Required]
    [EmailAddress]
    [MaxLength(200)]
    public string EmailAddress { get; init; } = string.Empty;

    [Required]
    public string Password { get; init; } = string.Empty;

    /// <summary>"edu" when the person is using AutVent Edu, so the code email looks like Edu. Empty otherwise.</summary>
    [MaxLength(20)]
    public string? App { get; init; }
}
