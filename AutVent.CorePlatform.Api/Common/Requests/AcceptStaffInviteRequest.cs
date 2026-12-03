using System.ComponentModel.DataAnnotations;

namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class AcceptStaffInviteRequest
{
    [Required, MinLength(8)]
    public string Password { get; init; } = string.Empty;

    [Required, MinLength(8)]
    public string ConfirmPassword { get; init; } = string.Empty;
}
