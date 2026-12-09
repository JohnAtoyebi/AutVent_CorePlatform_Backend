using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Common.Security;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

public sealed class AuthenticationService(
    IUnitOfWork unitOfWork,
    IConfiguration configuration,
    IEmailProvider emailProvider,
    IOptions<EmailOptions> emailOptions,
    IOptions<AppOptions> appOptions,
    IJwtTokenService jwtTokenService,
    IAuditLogService auditLogService,
    AttemptThrottle throttle,
    IHttpContextAccessor httpContextAccessor) : IAuthenticationService
{
    private const string SystemActor = "system";

    private string EduBase() => EduLinks.Base(configuration, appOptions.Value.FrontendBaseUrl);

    /// <summary>Hash of a random throwaway value, verified against when the email is unknown.</summary>
    private static readonly string TimingDummyHash =
        PasswordHasher.Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

    public async Task<ApiResponse<SignInResponse>> SignInAsync(SignInRequest request, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = request.EmailAddress.Trim().ToLowerInvariant();

        // Same answer whether or not the account exists.
        var address = ClientAddressMiddleware.Key(httpContextAccessor.HttpContext);
        if (!throttle.TryPassword(normalizedEmail, address))
        {
            const string message = "Too many wrong passwords. Wait 15 minutes, or reset your password.";
            return ApiResponse<SignInResponse>.Failed(
                StatusCodes.Status429TooManyRequests, message, [new ApiError("TooManyPasswordTries", message)]);
        }

        var user = await unitOfWork.Query<User>()
            .Include(x => x.Role)
            .FirstOrDefaultAsync(x => x.EmailAddress.ToLower() == normalizedEmail, cancellationToken);

        // Always run a full hash check so response time doesn't reveal whether the email exists.
        var passwordOk = PasswordHasher.Verify(user?.Password ?? TimingDummyHash, request.Password, out var needsRehash)
            && user is not null;

        if (user is null || !passwordOk)
        {
            return ApiResponse<SignInResponse>.Failed(
                StatusCodes.Status401Unauthorized,
                "Invalid credentials",
                [new ApiError("InvalidCredentials", "Email or password is incorrect")]);
        }

        throttle.PasswordAccepted(normalizedEmail, address);

        // Suspend checks before email verification so merchants never get a
        // misleading "verify your email" prompt after admin deactivation.
        // A new sign-up stays inactive until it verifies its email; that isn't a
        // suspension, so let it through to the verify-email answer below.
        var awaitingVerification = !user.IsEmailVerified && user.DateSuspended is null;
        if (user.DateSuspended is not null || (!user.IsActive && !awaitingVerification))
        {
            return ApiResponse<SignInResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "Account suspended",
                [new ApiError("AccountSuspended", "This account has been suspended. Contact support.", nameof(request.EmailAddress))]);
        }

        var business = await WorkspaceOfAsync(user.Id, cancellationToken);


        if (!user.IsEmailVerified)
        {
            return ApiResponse<SignInResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "Email is not verified",
                [new ApiError("EmailNotVerified", "Verify your email before signing in", nameof(request.EmailAddress))]);
        }

        if (needsRehash)
        {
            // Transparently upgrade legacy unsalted SHA-256 hashes on successful sign-in.
            user.Password = PasswordHasher.Hash(request.Password);
            user.DateUpdated = DateTime.UtcNow;
            user.UpdatedBy = SystemActor;
            unitOfWork.Update(user);
        }

        if (user.TwoFactorEnabled)
        {
            return await StartTwoFactorAsync(user, request.App, cancellationToken);
        }

        var session = await IssueSessionAsync(user, business, cancellationToken);
        return ApiResponse<SignInResponse>.Ok(session, "Sign in successful");
    }

    private const int TwoFactorCodeMinutes = 10;
    private const int TwoFactorMaxAttempts = 5;
    private const int TwoFactorMaxSends = 5;
    private const int TwoFactorResendCooldownSeconds = 30;
    private static readonly TimeSpan TwoFactorChallengeLifetime = TimeSpan.FromMinutes(30);

    /// <summary>Password was right: email a code and hand back a challenge token instead of a session.</summary>
    private async Task<ApiResponse<SignInResponse>> StartTwoFactorAsync(User user, string? app, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        // One open challenge per user: a new sign-in attempt replaces older ones.
        var open = await unitOfWork.Query<SignInChallenge>()
            .Where(x => x.UserId == user.Id && !x.IsUsed)
            .ToListAsync(cancellationToken);
        foreach (var old in open)
        {
            old.IsUsed = true;
            old.DateUpdated = now;
            old.UpdatedBy = SystemActor;
            unitOfWork.Update(old);
        }

        var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var code = GenerateTwoFactorCode();

        var challenge = new SignInChallenge
        {
            UserId = user.Id,
            TokenHash = SecretHasher.Sha256(rawToken),
            CodeHash = SecretHasher.Hmac(code, TwoFactorPepper()),
            DateExpired = now.AddMinutes(TwoFactorCodeMinutes),
            LastSentAt = now,
            SendCount = 1,
            FailedAttempts = 0,
            IsUsed = false,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };

        await unitOfWork.CreateAsync(challenge, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        if (!await TrySendTwoFactorCodeAsync(user, code, challenge.DateExpired, app, cancellationToken))
        {
            return ApiResponse<SignInResponse>.Failed(
                StatusCodes.Status503ServiceUnavailable,
                "We couldn't email your sign-in code. Try again in a minute.",
                [new ApiError("TwoFactorEmailFailed", "We couldn't email your sign-in code. Try again in a minute.")]);
        }

        return ApiResponse<SignInResponse>.Ok(new SignInResponse
        {
            UserId = user.Id,
            FullName = user.FullName,
            EmailAddress = user.EmailAddress,
            RequiresTwoFactor = true,
            TwoFactorToken = rawToken,
            TwoFactorExpiresAtUtc = challenge.DateExpired
        }, "Enter the code we emailed you");
    }

    public async Task<ApiResponse<SignInResponse>> VerifyTwoFactorAsync(VerifyTwoFactorRequest request, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var challenge = await FindOpenChallengeAsync(request.ChallengeToken, cancellationToken);

        if (challenge is null || challenge.DateCreated.Add(TwoFactorChallengeLifetime) <= now)
        {
            return ApiResponse<SignInResponse>.Failed(
                StatusCodes.Status401Unauthorized,
                "This sign-in has expired. Sign in again.",
                [new ApiError("TwoFactorExpired", "This sign-in has expired. Sign in again.")]);
        }

        if (challenge.FailedAttempts >= TwoFactorMaxAttempts)
        {
            return ApiResponse<SignInResponse>.Failed(
                StatusCodes.Status429TooManyRequests,
                "Too many wrong codes. Send a new code or sign in again.",
                [new ApiError("TwoFactorLocked", "Too many wrong codes. Send a new code or sign in again.", nameof(request.Code))]);
        }

        var presented = SecretHasher.Hmac(new string(request.Code.Where(char.IsDigit).ToArray()), TwoFactorPepper());
        if (!SecretHasher.Equals(challenge.CodeHash, presented))
        {
            challenge.FailedAttempts += 1;
            challenge.DateUpdated = now;
            challenge.UpdatedBy = SystemActor;
            unitOfWork.Update(challenge);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            return ApiResponse<SignInResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "That code isn't right. Check the latest email and try again.",
                [new ApiError("InvalidTwoFactorCode", "That code isn't right. Check the latest email and try again.", nameof(request.Code))]);
        }

        if (challenge.DateExpired <= now)
        {
            return ApiResponse<SignInResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "This code has expired. Send a new one.",
                [new ApiError("TwoFactorCodeExpired", "This code has expired. Send a new one.", nameof(request.Code))]);
        }

        // Single use, even if two requests race with the same code.
        var claimed = await unitOfWork.Query<SignInChallenge>()
            .Where(x => x.Id == challenge.Id && !x.IsUsed)
            .ExecuteUpdateAsync(set => set
                .SetProperty(x => x.IsUsed, true)
                .SetProperty(x => x.DateUpdated, now)
                .SetProperty(x => x.UpdatedBy, SystemActor), cancellationToken);
        if (claimed == 0)
        {
            return ApiResponse<SignInResponse>.Failed(
                StatusCodes.Status401Unauthorized,
                "This sign-in has expired. Sign in again.",
                [new ApiError("TwoFactorExpired", "This sign-in has expired. Sign in again.")]);
        }

        // Role is needed: the access token carries it (admin routes check for BackOffice roles).
        var user = await unitOfWork.Query<User>()
            .Include(x => x.Role)
            .FirstOrDefaultAsync(x => x.Id == challenge.UserId, cancellationToken);
        if (user is null || !user.IsActive || user.DateSuspended is not null)
        {
            return ApiResponse<SignInResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "Account suspended",
                [new ApiError("AccountSuspended", "This account has been suspended. Contact support.")]);
        }

        var business = await WorkspaceOfAsync(user.Id, cancellationToken);

        var session = await IssueSessionAsync(user, business, cancellationToken);
        return ApiResponse<SignInResponse>.Ok(session, "Sign in successful");
    }

    public async Task<ApiResponse<ResendTwoFactorResponse>> ResendTwoFactorAsync(ResendTwoFactorRequest request, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var challenge = await FindOpenChallengeAsync(request.ChallengeToken, cancellationToken);

        if (challenge is null || challenge.DateCreated.Add(TwoFactorChallengeLifetime) <= now)
        {
            return ApiResponse<ResendTwoFactorResponse>.Failed(
                StatusCodes.Status401Unauthorized,
                "This sign-in has expired. Sign in again.",
                [new ApiError("TwoFactorExpired", "This sign-in has expired. Sign in again.")]);
        }

        var wait = TwoFactorResendCooldownSeconds - (int)(now - challenge.LastSentAt).TotalSeconds;
        if (wait > 0)
        {
            return ApiResponse<ResendTwoFactorResponse>.Failed(
                StatusCodes.Status429TooManyRequests,
                $"Wait {wait} seconds before asking for another code.",
                [new ApiError("TwoFactorCooldown", $"Wait {wait} seconds before asking for another code.")]);
        }

        if (challenge.SendCount >= TwoFactorMaxSends)
        {
            return ApiResponse<ResendTwoFactorResponse>.Failed(
                StatusCodes.Status429TooManyRequests,
                "Too many codes sent. Sign in again.",
                [new ApiError("TwoFactorTooManySends", "Too many codes sent. Sign in again.")]);
        }

        var user = await unitOfWork.Query<User>()
            .FirstOrDefaultAsync(x => x.Id == challenge.UserId, cancellationToken);
        if (user is null)
        {
            return ApiResponse<ResendTwoFactorResponse>.Failed(
                StatusCodes.Status401Unauthorized,
                "This sign-in has expired. Sign in again.",
                [new ApiError("TwoFactorExpired", "This sign-in has expired. Sign in again.")]);
        }

        var code = GenerateTwoFactorCode();
        challenge.CodeHash = SecretHasher.Hmac(code, TwoFactorPepper());
        challenge.DateExpired = now.AddMinutes(TwoFactorCodeMinutes);
        challenge.LastSentAt = now;
        challenge.SendCount += 1;
        challenge.FailedAttempts = 0;
        challenge.DateUpdated = now;
        challenge.UpdatedBy = SystemActor;
        unitOfWork.Update(challenge);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        if (!await TrySendTwoFactorCodeAsync(user, code, challenge.DateExpired, request.App, cancellationToken))
        {
            return ApiResponse<ResendTwoFactorResponse>.Failed(
                StatusCodes.Status503ServiceUnavailable,
                "We couldn't email your sign-in code. Try again in a minute.",
                [new ApiError("TwoFactorEmailFailed", "We couldn't email your sign-in code. Try again in a minute.")]);
        }

        return ApiResponse<ResendTwoFactorResponse>.Ok(
            new ResendTwoFactorResponse { TwoFactorExpiresAtUtc = challenge.DateExpired },
            "We sent a new code");
    }

    private Task<SignInChallenge?> FindOpenChallengeAsync(string rawToken, CancellationToken cancellationToken)
    {
        var tokenHash = SecretHasher.Sha256(rawToken.Trim());
        return unitOfWork.Query<SignInChallenge>()
            .FirstOrDefaultAsync(x => x.TokenHash == tokenHash && !x.IsUsed, cancellationToken);
    }

    private async Task<bool> TrySendTwoFactorCodeAsync(User user, string code, DateTime expiresAtUtc, string? app, CancellationToken cancellationToken)
    {
        try
        {
            await emailProvider.SendAsync(
                EduLinks.IsEdu(app)
                    ? EmailTemplates.EduCode(user.EmailAddress, user.FullName, code, expiresAtUtc, signingIn: true, emailOptions)
                    : EmailTemplates.SignInCode(user.EmailAddress, user.FullName, code, expiresAtUtc, emailOptions),
                cancellationToken);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private string TwoFactorPepper() =>
        configuration["Jwt:Key"]
        ?? throw new InvalidOperationException("JWT key is required to protect sign-in codes.");

    private static string GenerateTwoFactorCode() =>
        RandomNumberGenerator.GetInt32(100000, 1000000).ToString();

    /// <summary>
    /// The workspace the person owns, else the one they're active staff in (same rule as the
    /// access checks), so invited staff land in their workspace instead of onboarding.
    /// </summary>
    private async Task<Business?> WorkspaceOfAsync(long userId, CancellationToken cancellationToken)
    {
        var owned = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, cancellationToken);
        if (owned is not null) return owned;

        return await unitOfWork.Query<Staff>()
            .Where(x => x.UserId == userId && !x.IsDeleted && x.IsActive && x.Business != null && !x.Business.IsDeleted)
            .OrderBy(x => x.Id)
            .Select(x => x.Business)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Issues access and refresh tokens and records the sign-in.</summary>
    private async Task<SignInResponse> IssueSessionAsync(User user, Business? business, CancellationToken cancellationToken)
    {
        var (rawRefreshToken, refreshExpiresAt) = jwtTokenService.GenerateRefreshToken();

        var refreshToken = new RefreshToken
        {
            UserId = user.Id,
            Token = SecretHasher.Sha256(rawRefreshToken),
            DateExpired = refreshExpiresAt,
            IsUsed = false,
            IsRevoked = false,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow
        };

        await unitOfWork.CreateAsync(refreshToken, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            user.Id,
            AuditAction.UserSignedIn,
            nameof(User),
            $"User '{user.EmailAddress}' signed in.",
            entityId: user.Id,
            cancellationToken: cancellationToken);

        var (accessToken, accessExpiresAt) = jwtTokenService.GenerateAccessTokenWithExpiry(user);

        return new SignInResponse
        {
            UserId = user.Id,
            FullName = user.FullName,
            EmailAddress = user.EmailAddress,
            AccessToken = accessToken,
            AccessTokenExpiresAtUtc = accessExpiresAt,
            RefreshToken = rawRefreshToken,
            RefreshTokenExpiresAtUtc = refreshExpiresAt,
            IsBusinessCreated = business is not null,
            OrganizationType = business?.OrganizationType
        };
    }

    public async Task<ApiResponse<ForgotPasswordResponse>> SendResetLinkAsync(ForgotPasswordRequest request, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = request.EmailAddress.Trim().ToLowerInvariant();
        var now = DateTime.UtcNow;

        var resetBaseUrl = appOptions.Value.PasswordResetBaseUrl;

        if (string.IsNullOrWhiteSpace(resetBaseUrl))
        {
            throw new InvalidOperationException("PasswordResetBaseUrl is not configured.");
        }

        // Same answer whether or not the account exists.
        if (!throttle.TryResetLink(normalizedEmail))
        {
            const string message = "Too many reset links asked for. Check your inbox and spam, or try again in 15 minutes.";
            return ApiResponse<ForgotPasswordResponse>.Failed(
                StatusCodes.Status429TooManyRequests, message, [new ApiError("TooManyResetLinks", message)]);
        }

        var user = await unitOfWork.Query<User>()
            .FirstOrDefaultAsync(x => x.EmailAddress.ToLower() == normalizedEmail, cancellationToken);

        var silentResponse = new ForgotPasswordResponse { EmailAddress = normalizedEmail };

        if (user is null || !user.IsActive)
        {
            return ApiResponse<ForgotPasswordResponse>.Ok(silentResponse, "If that email is registered, a reset link has been sent");
        }

        var activeTokens = await unitOfWork.Query<PasswordResetToken>()
            .Where(x => x.UserId == user.Id && !x.IsUsed)
            .ToListAsync(cancellationToken);

        foreach (var active in activeTokens)
        {
            active.IsUsed = true;
            active.IsActive = false;
            active.DateUpdated = now;
            active.UpdatedBy = SystemActor;
            unitOfWork.Update(active);
        }

        var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        var expiresAt = now.AddMinutes(appOptions.Value.PasswordResetExpiryMinutes);

        var resetToken = new PasswordResetToken
        {
            UserId = user.Id,
            Token = SecretHasher.Sha256(rawToken),
            DateExpired = expiresAt,
            IsUsed = false,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };

        await unitOfWork.CreateAsync(resetToken, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var forEdu = EduLinks.IsEdu(request.App);
        if (forEdu) resetBaseUrl = $"{EduBase()}/reset-password";
        var resetLink = $"{resetBaseUrl.TrimEnd('/')}?token={Uri.EscapeDataString(rawToken)}";

        await emailProvider.SendAsync(
            forEdu
                ? EmailTemplates.EduForgotPassword(normalizedEmail, user.FullName, resetLink, expiresAt, emailOptions)
                : EmailTemplates.ForgotPassword(normalizedEmail, user.FullName, resetLink, expiresAt, emailOptions),
            cancellationToken);

        var response = new ForgotPasswordResponse
        {
            EmailAddress = normalizedEmail,
            TokenExpiresAtUtc = expiresAt
        };

        return ApiResponse<ForgotPasswordResponse>.Ok(response, "If that email is registered, a reset link has been sent");
    }

    public Task<ApiResponse<ForgotPasswordResponse>> ResendResetLinkAsync(ForgotPasswordRequest request, CancellationToken cancellationToken = default)
        => SendResetLinkAsync(request, cancellationToken);

    public async Task<ApiResponse<ResetPasswordResponse>> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        var resetHash = SecretHasher.Sha256(request.Token);
        var resetToken = await unitOfWork.Query<PasswordResetToken>()
            .Include(x => x.User)
            .FirstOrDefaultAsync(x => x.Token == resetHash || x.Token == request.Token, cancellationToken);

        if (resetToken is null)
        {
            return ApiResponse<ResetPasswordResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "Invalid reset token",
                [new ApiError("InvalidToken", "The reset token is invalid", nameof(request.Token))]);
        }

        if (resetToken.IsUsed || resetToken.DateExpired <= now)
        {
            resetToken.IsUsed = true;
            resetToken.DateUpdated = now;
            resetToken.UpdatedBy = SystemActor;
            unitOfWork.Update(resetToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            return ApiResponse<ResetPasswordResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "Reset token has expired or already been used",
                [new ApiError("ExpiredToken", "Request a new password reset link", nameof(request.Token))]);
        }

        var user = resetToken.User;
        if (PasswordHasher.Verify(user.Password, request.NewPassword))
        {
            return ApiResponse<ResetPasswordResponse>.Failed(
                StatusCodes.Status409Conflict,
                "New password cannot be the same as old password",
                [new ApiError("PasswordReuse", "Use a different password", nameof(request.NewPassword))]);
        }

        user.Password = PasswordHasher.Hash(request.NewPassword);
        user.MustChangePassword = false;
        user.UpdatedBy = SystemActor;
        user.DateUpdated = now;

        resetToken.IsUsed = true;
        resetToken.DateUpdated = now;
        resetToken.UpdatedBy = SystemActor;

        unitOfWork.Update(user);
        unitOfWork.Update(resetToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        // Sign every device out: whoever prompted the reset may still be signed in somewhere.
        await unitOfWork.Query<RefreshToken>()
            .Where(x => x.UserId == user.Id && !x.IsRevoked)
            .ExecuteUpdateAsync(set => set
                .SetProperty(x => x.IsRevoked, true)
                .SetProperty(x => x.DateUpdated, now)
                .SetProperty(x => x.UpdatedBy, SystemActor), cancellationToken);
        throttle.PasswordReset(user.EmailAddress.ToLowerInvariant(), ClientAddressMiddleware.Key(httpContextAccessor.HttpContext));

        await emailProvider.SendAsync(
            EduLinks.IsEdu(request.App)
                ? EmailTemplates.EduPasswordReset(user.EmailAddress, user.FullName, $"{EduBase()}/sign-in", emailOptions)
                : EmailTemplates.PasswordReset(user.EmailAddress, user.FullName, appOptions.Value.AutVentLoginUrl, emailOptions),
            cancellationToken);

        var response = new ResetPasswordResponse
        {
            EmailAddress = user.EmailAddress,
            PasswordReset = true
        };

        return ApiResponse<ResetPasswordResponse>.Ok(response, "Password reset successful");
    }

    /// <summary>How long a just-rotated refresh token may still be used by requests already in flight.</summary>
    private static readonly TimeSpan ReuseGrace = TimeSpan.FromSeconds(30);

    public async Task<ApiResponse<RefreshTokenResponse>> RefreshTokenAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        // Refresh tokens are stored hashed. Older rows written by this method held the raw
        // value, so match either until those expire.
        var rawToken = request.RefreshToken?.Trim() ?? string.Empty;
        var tokenHash = SecretHasher.Sha256(rawToken);
        var storedToken = await unitOfWork.Query<RefreshToken>()
            .Include(x => x.User)
                .ThenInclude(x => x.Role)
            .FirstOrDefaultAsync(x => x.Token == tokenHash || x.Token == rawToken, cancellationToken);

        if (storedToken is null)
        {
            return ApiResponse<RefreshTokenResponse>.Failed(
                StatusCodes.Status401Unauthorized,
                "Invalid refresh token",
                [new ApiError("InvalidRefreshToken", "The refresh token is invalid", nameof(request.RefreshToken))]);
        }

        // A page often fires several requests at once, and each may try to refresh with the same
        // token. Let a token that was rotated a moment ago be used again, so those don't sign the
        // user out; anything older, or revoked, is refused.
        var justRotated = storedToken.IsUsed && !storedToken.IsRevoked
            && storedToken.DateUpdated is { } usedAt && now - usedAt <= ReuseGrace;
        if ((storedToken.IsUsed && !justRotated) || storedToken.IsRevoked || storedToken.DateExpired <= now)
        {
            return ApiResponse<RefreshTokenResponse>.Failed(
                StatusCodes.Status401Unauthorized,
                "Refresh token has expired or already been used",
                [new ApiError("ExpiredRefreshToken", "Please sign in again", nameof(request.RefreshToken))]);
        }

        var refreshUser = storedToken.User;
        if (refreshUser is null || !refreshUser.IsActive || refreshUser.DateSuspended is not null || !refreshUser.IsEmailVerified)
        {
            storedToken.IsRevoked = true;
            storedToken.IsActive = false;
            storedToken.DateUpdated = now;
            storedToken.UpdatedBy = SystemActor;
            unitOfWork.Update(storedToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            return ApiResponse<RefreshTokenResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "Account suspended",
                [new ApiError("AccountSuspended", "This account has been suspended. Please sign in again.", nameof(request.RefreshToken))]);
        }


        if (!justRotated)
        {
            storedToken.IsUsed = true;
            storedToken.IsActive = false;
            storedToken.DateUpdated = now;
            storedToken.UpdatedBy = SystemActor;
            unitOfWork.Update(storedToken);
        }

        var (rawRefreshToken, refreshExpiresAt) = jwtTokenService.GenerateRefreshToken();

        var newRefreshToken = new RefreshToken
        {
            UserId = storedToken.UserId,
            Token = SecretHasher.Sha256(rawRefreshToken),
            DateExpired = refreshExpiresAt,
            IsUsed = false,
            IsRevoked = false,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };

        await unitOfWork.CreateAsync(newRefreshToken, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var response = new RefreshTokenResponse
        {
            AccessToken = GenerateAccessToken(storedToken.User),
            RefreshToken = rawRefreshToken,
            RefreshTokenExpiresAtUtc = refreshExpiresAt
        };

        return ApiResponse<RefreshTokenResponse>.Ok(response, "Token refreshed successfully");
    }

    private string GenerateAccessToken(User user) => jwtTokenService.GenerateAccessToken(user);
}
