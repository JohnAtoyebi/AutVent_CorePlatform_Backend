using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AutVent.CorePlatform.Api.Controllers;

[Route("api/[controller]")]
[ApiController]
[AllowAnonymous]
[EnableRateLimiting("auth")]
public class AuthenticationController(IAuthenticationService authenticationService) : ControllerBase
{
    [HttpPost("sign-in")]
    [ProducesResponseType(typeof(ApiResponse<SignInResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<SignInResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<SignInResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<SignInResponse>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SignIn([FromBody] SignInRequest request, CancellationToken cancellationToken)
    {
        var response = await authenticationService.SignInAsync(request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Second sign-in step: the challenge token from sign-in plus the emailed code.</summary>
    [HttpPost("verify-two-factor")]
    [ProducesResponseType(typeof(ApiResponse<SignInResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<SignInResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<SignInResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<SignInResponse>), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> VerifyTwoFactor([FromBody] VerifyTwoFactorRequest request, CancellationToken cancellationToken)
    {
        var response = await authenticationService.VerifyTwoFactorAsync(request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("resend-two-factor")]
    [ProducesResponseType(typeof(ApiResponse<ResendTwoFactorResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<ResendTwoFactorResponse>), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ResendTwoFactor([FromBody] ResendTwoFactorRequest request, CancellationToken cancellationToken)
    {
        var response = await authenticationService.ResendTwoFactorAsync(request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("send-reset-link")]
    [ProducesResponseType(typeof(ApiResponse<ForgotPasswordResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SendResetLink([FromBody] ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        var response = await authenticationService.SendResetLinkAsync(request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("resend-reset-link")]
    [ProducesResponseType(typeof(ApiResponse<ForgotPasswordResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ResendResetLink([FromBody] ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        var response = await authenticationService.ResendResetLinkAsync(request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("reset-password")]
    [ProducesResponseType(typeof(ApiResponse<ResetPasswordResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<ResetPasswordResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<ResetPasswordResponse>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        var response = await authenticationService.ResetPasswordAsync(request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("refresh-token")]
    [EnableRateLimiting("refresh")]
    [ProducesResponseType(typeof(ApiResponse<RefreshTokenResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<RefreshTokenResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> RefreshToken([FromBody] RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        var response = await authenticationService.RefreshTokenAsync(request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
