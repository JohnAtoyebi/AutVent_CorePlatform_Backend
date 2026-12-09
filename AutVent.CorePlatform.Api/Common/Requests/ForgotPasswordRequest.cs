using System.ComponentModel.DataAnnotations;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class ForgotPasswordRequest
{
    [Required]
    [EmailAddress]
    [MaxLength(200)]
    public string EmailAddress { get; init; } = string.Empty;

    /// <summary>"edu" when asked from AutVent Edu, so the emails and links stay inside Edu. Empty otherwise.</summary>
    [MaxLength(20)]
    public string? App { get; init; }
}
