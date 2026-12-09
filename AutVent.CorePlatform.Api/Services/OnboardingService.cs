using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Common.Security;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

public sealed class OnboardingService(IUnitOfWork unitOfWork, IEmailProvider emailProvider, IOptions<EmailOptions> emailOptions, IJwtTokenService jwtTokenService, IAuditLogService auditLogService, INotificationService notificationService, IConfiguration configuration) : IOnboardingService
{
    private const string SystemActor = "system";

    public async Task<ApiResponse<RegisterUserResponse>> RegisterAsync(RegisterUserRequest request, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = request.EmailAddress.Trim().ToLowerInvariant();
        var normalizedPhone = request.PhoneNumber.Trim();

        var emailExists = await unitOfWork.Query<User>()
            .AnyAsync(x => x.EmailAddress.ToLower() == normalizedEmail, cancellationToken);

        if (emailExists)
        {
            return ApiResponse<RegisterUserResponse>.Failed(
                StatusCodes.Status409Conflict,
                "A user with this email already exists",
                [new ApiError("DuplicateEmail", "Email address already exists", nameof(request.EmailAddress))]);
        }

        var phoneExists = await unitOfWork.Query<User>()
            .AnyAsync(x => x.PhoneNumber == normalizedPhone, cancellationToken);

        if (phoneExists)
        {
            return ApiResponse<RegisterUserResponse>.Failed(
                StatusCodes.Status409Conflict,
                "A user with this phone number already exists",
                [new ApiError("DuplicatePhone", "Phone number already exists", nameof(request.PhoneNumber))]);
        }

        if (!string.IsNullOrWhiteSpace(request.ReferralCode))
        {
            var referralCodeExists = await unitOfWork.Query<User>()
                .AnyAsync(x => x.ReferralCode == request.ReferralCode.Trim(), cancellationToken);

            if (!referralCodeExists)
            {
                return ApiResponse<RegisterUserResponse>.Failed(
                    StatusCodes.Status400BadRequest,
                    "Invalid referral code",
                    [new ApiError("InvalidReferralCode", "The referral code provided is not valid", nameof(request.ReferralCode))]);
            }
        }

        var utcNow = DateTime.UtcNow;
        var referralCode = await GenerateUniqueReferralCodeAsync(cancellationToken);

        User? referrer = null;
        if (!string.IsNullOrWhiteSpace(request.ReferralCode))
        {
            referrer = await unitOfWork.Query<User>()
                .FirstOrDefaultAsync(x => x.ReferralCode == request.ReferralCode.Trim(), cancellationToken);
        }

        var ownerRole = await unitOfWork.Query<Role>()
            .FirstOrDefaultAsync(x => x.Name.ToLower() == "owner" && x.BusinessId == null, cancellationToken);

        var user = new User
        {
            FullName = request.FullName.Trim(),
            EmailAddress = normalizedEmail,
            PhoneNumber = normalizedPhone,
            Password = PasswordHasher.Hash(request.Password),
            ReferralCode = referralCode,
            RoleId = ownerRole?.Id,
            IsActive = false,
            SignUpApp = EduLinks.IsEdu(request.App) ? EduLinks.App : null,
            CreatedBy = SystemActor,
            DateCreated = utcNow
        };

        await unitOfWork.CreateAsync(user, cancellationToken);

        if (referrer is not null)
        {
            var referralRecord = new ReferralRecord
            {
                ReferrerId = referrer.Id,
                ReferredUser = user,
                ReferralCode = referrer.ReferralCode!,
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = utcNow
            };
            await unitOfWork.CreateAsync(referralRecord, cancellationToken);
        }

        var (otp, plainCode) = await CreateAndTrackOtpAsync(normalizedEmail, cancellationToken);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            user.Id,
            AuditAction.UserProfileCreated,
            nameof(User),
            $"User '{user.EmailAddress}' profile created.",
            entityId: user.Id,
            cancellationToken: cancellationToken);

        await notificationService.CreateAsync(
            new CreateNotificationRequest
            {
                UserId = user.Id,
                Type = NotificationType.General,
                Title = "Profile Created",
                Message = "Your profile was created successfully.",
                ActionUrl = "/profile"
            },
            cancellationToken);

        await emailProvider.SendAsync(
            EduLinks.IsEdu(request.App)
                ? EmailTemplates.EduCode(normalizedEmail, user.FullName, plainCode, otp.DateExpired, signingIn: false, emailOptions)
                : EmailTemplates.OtpVerification(normalizedEmail, user.FullName, plainCode, otp.DateExpired, emailOptions),
            cancellationToken);

        var response = new RegisterUserResponse
        {
            UserId = user.Id,
            FullName = user.FullName,
            EmailAddress = user.EmailAddress,
            PhoneNumber = user.PhoneNumber,
            ReferralCode = user.ReferralCode,
            IsActive = user.IsActive,
            OtpExpiresAtUtc = otp.DateExpired
        };

        return ApiResponse<RegisterUserResponse>.Created(response, "User registered successfully. Please verify your email with the OTP.");
    }

    public async Task<ApiResponse<VerifyOtpResponse>> VerifyOtpAsync(VerifyOtpRequest request, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = request.EmailAddress.Trim().ToLowerInvariant();
        var now = DateTime.UtcNow;
        const int maxAttempts = 5;

        var user = await unitOfWork.Query<User>()
            .FirstOrDefaultAsync(x => x.EmailAddress.ToLower() == normalizedEmail, cancellationToken);

        // Avoid email enumeration — same message whether user exists or not.
        if (user is null)
        {
            return ApiResponse<VerifyOtpResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "Invalid OTP",
                [new ApiError("InvalidOtp", "OTP is invalid", nameof(request.Code))]);
        }

        var otp = await unitOfWork.Query<Otp>()
            .Where(x => x.EmailAddress.ToLower() == normalizedEmail && !x.IsExpired)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (otp is null)
        {
            return ApiResponse<VerifyOtpResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "Invalid OTP",
                [new ApiError("InvalidOtp", "OTP is invalid", nameof(request.Code))]);
        }

        if (otp.FailedAttempts >= maxAttempts)
        {
            otp.IsExpired = true;
            otp.DateUpdated = now;
            otp.UpdatedBy = SystemActor;
            unitOfWork.Update(otp);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            return ApiResponse<VerifyOtpResponse>.Failed(
                StatusCodes.Status429TooManyRequests,
                "Too many invalid attempts. Request a new OTP.",
                [new ApiError("OtpLocked", "OTP locked after too many attempts", nameof(request.Code))]);
        }

        var presented = SecretHasher.Hmac(request.Code.Trim(), OtpPepper());
        if (!SecretHasher.Equals(otp.Code, presented) && !SecretHasher.Equals(otp.Code, request.Code.Trim()))
        {
            otp.FailedAttempts += 1;
            otp.DateUpdated = now;
            otp.UpdatedBy = SystemActor;
            if (otp.FailedAttempts >= maxAttempts)
            {
                otp.IsExpired = true;
            }
            unitOfWork.Update(otp);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            return ApiResponse<VerifyOtpResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "Invalid OTP",
                [new ApiError("InvalidOtp", "OTP is invalid", nameof(request.Code))]);
        }

        if (otp.IsExpired || otp.DateExpired <= now)
        {
            otp.IsExpired = true;
            otp.DateUpdated = now;
            otp.UpdatedBy = SystemActor;
            unitOfWork.Update(otp);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            return ApiResponse<VerifyOtpResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "OTP has expired",
                [new ApiError("ExpiredOtp", "OTP has expired. Request a new one", nameof(request.Code))]);
        }

        user.IsActive = true;
        user.IsEmailVerified = true;
        user.DateUpdated = now;
        user.UpdatedBy = SystemActor;

        otp.IsExpired = true;
        otp.DateUpdated = now;
        otp.UpdatedBy = SystemActor;

        unitOfWork.Update(user);
        unitOfWork.Update(otp);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        var (accessToken, accessExpiresAt) = jwtTokenService.GenerateAccessTokenWithExpiry(user);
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
            DateCreated = now
        };

        await unitOfWork.CreateAsync(refreshToken, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var response = new VerifyOtpResponse
        {
            EmailAddress = normalizedEmail,
            IsVerified = true,
            AccessToken = accessToken,
            AccessTokenExpiresAtUtc = accessExpiresAt,
            RefreshToken = rawRefreshToken,
            RefreshTokenExpiresAtUtc = refreshExpiresAt
        };

        return ApiResponse<VerifyOtpResponse>.Ok(response, "Email verified successfully");
    }

    public async Task<ApiResponse<ResendOtpResponse>> ResendOtpAsync(ResendOtpRequest request, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = request.EmailAddress.Trim().ToLowerInvariant();
        var now = DateTime.UtcNow;
        const int resendCooldownSeconds = 60;

        var genericOk = new ResendOtpResponse
        {
            EmailAddress = normalizedEmail,
            ExpiresAtUtc = now.AddMinutes(10)
        };

        var user = await unitOfWork.Query<User>()
            .FirstOrDefaultAsync(x => x.EmailAddress.ToLower() == normalizedEmail, cancellationToken);

        // Same response whether or not the email exists / is already verified.
        if (user is null || user.IsEmailVerified)
        {
            return ApiResponse<ResendOtpResponse>.Ok(genericOk, "If an account needs verification, a new OTP has been sent.");
        }

        var latest = await unitOfWork.Query<Otp>()
            .Where(x => x.EmailAddress.ToLower() == normalizedEmail)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (latest is not null && latest.DateCreated.AddSeconds(resendCooldownSeconds) > now)
        {
            return ApiResponse<ResendOtpResponse>.Failed(
                StatusCodes.Status429TooManyRequests,
                "Please wait before requesting another OTP",
                [new ApiError("OtpCooldown", $"Wait {resendCooldownSeconds} seconds between OTP requests", nameof(request.EmailAddress))]);
        }

        var (otp, plainCode) = await CreateAndTrackOtpAsync(normalizedEmail, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await emailProvider.SendAsync(
            EduLinks.IsEdu(request.App)
                ? EmailTemplates.EduCode(normalizedEmail, user.FullName, plainCode, otp.DateExpired, signingIn: false, emailOptions)
                : EmailTemplates.OtpVerification(normalizedEmail, user.FullName, plainCode, otp.DateExpired, emailOptions),
            cancellationToken);

        var response = new ResendOtpResponse
        {
            EmailAddress = normalizedEmail,
            ExpiresAtUtc = otp.DateExpired
        };

        return ApiResponse<ResendOtpResponse>.Ok(response, "If an account needs verification, a new OTP has been sent.");
    }

    private async Task<(Otp Otp, string PlainCode)> CreateAndTrackOtpAsync(string normalizedEmail, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        var activeOtps = await unitOfWork.Query<Otp>()
            .Where(x => x.EmailAddress.ToLower() == normalizedEmail && !x.IsExpired)
            .ToListAsync(cancellationToken);

        foreach (var activeOtp in activeOtps)
        {
            activeOtp.IsExpired = true;
            activeOtp.DateUpdated = now;
            activeOtp.UpdatedBy = SystemActor;
            unitOfWork.Update(activeOtp);
        }

        var plainCode = GenerateOtpCode();
        var otp = new Otp
        {
            Code = SecretHasher.Hmac(plainCode, OtpPepper()),
            EmailAddress = normalizedEmail,
            IsExpired = false,
            FailedAttempts = 0,
            DateExpired = now.AddMinutes(10),
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };

        await unitOfWork.CreateAsync(otp, cancellationToken);
        return (otp, plainCode);
    }

    private string OtpPepper() =>
        configuration["Jwt:Key"]
        ?? throw new InvalidOperationException("JWT key is required to protect OTP codes.");

    private static string GenerateOtpCode() =>
        System.Security.Cryptography.RandomNumberGenerator.GetInt32(100000, 1000000).ToString();

    private async Task<string> GenerateUniqueReferralCodeAsync(CancellationToken cancellationToken)
    {
        string code;
        do
        {
            code = ReferralCodeGenerator.Generate();
        }
        while (await unitOfWork.Query<User>().AnyAsync(x => x.ReferralCode == code, cancellationToken));

        return code;
    }
}
