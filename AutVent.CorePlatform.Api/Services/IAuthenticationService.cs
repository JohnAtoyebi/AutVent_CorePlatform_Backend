using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;

namespace AutVent.CorePlatform.Api.Services;

public interface IAuthenticationService
{
    Task<ApiResponse<SignInResponse>> SignInAsync(SignInRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<SignInResponse>> VerifyTwoFactorAsync(VerifyTwoFactorRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<ResendTwoFactorResponse>> ResendTwoFactorAsync(ResendTwoFactorRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<ForgotPasswordResponse>> SendResetLinkAsync(ForgotPasswordRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<ForgotPasswordResponse>> ResendResetLinkAsync(ForgotPasswordRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<ResetPasswordResponse>> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<RefreshTokenResponse>> RefreshTokenAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default);
}
