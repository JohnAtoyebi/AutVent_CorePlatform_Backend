using System.Security.Cryptography;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Common.Security;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

public sealed class AdminMerchantService(
    IUnitOfWork unitOfWork,
    IBusinessService businessService,
    IAccessContext accessContext,
    IEmailProvider emailProvider,
    IOptions<EmailOptions> emailOptions,
    IOptions<AppOptions> appOptions) : IAdminMerchantService
{
    public async Task<ApiResponse<ProvisionMerchantResponse>> ProvisionAsync(
        ProvisionMerchantRequest request,
        long actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<ProvisionMerchantResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "Access denied",
                [new ApiError("Forbidden", "Only platform admins can provision merchants")]);
        }

        var normalizedEmail = request.EmailAddress.Trim().ToLowerInvariant();
        var normalizedPhone = request.PhoneNumber.Trim();

        var existingUser = await unitOfWork.Query<User>()
            .FirstOrDefaultAsync(u => u.EmailAddress.ToLower() == normalizedEmail, cancellationToken);

        long userId;
        string? temporaryPassword = null;
        if (existingUser is null)
        {
            var ownerRole = await unitOfWork.Query<Role>()
                .FirstOrDefaultAsync(r => r.Name.ToLower() == "owner" && r.BusinessId == null, cancellationToken);

            var generated = string.IsNullOrWhiteSpace(request.Password);
            var password = generated
                ? GenerateTemporaryPassword()
                : request.Password!.Trim();
            if (generated)
            {
                temporaryPassword = password;
            }

            var now = DateTime.UtcNow;
            var user = new User
            {
                FullName = request.FullName.Trim(),
                EmailAddress = normalizedEmail,
                PhoneNumber = normalizedPhone,
                Password = PasswordHasher.Hash(password),
                ReferralCode = await GenerateUniqueReferralCodeAsync(cancellationToken),
                RoleId = ownerRole?.Id,
                IsEmailVerified = true,
                IsActive = true,
                CreatedBy = actorUserId.ToString(),
                DateCreated = now
            };

            await unitOfWork.CreateAsync(user, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            userId = user.Id;
        }
        else
        {
            var hasBusiness = await unitOfWork.Query<Business>()
                .AnyAsync(b => b.UserId == existingUser.Id, cancellationToken);

            if (hasBusiness)
            {
                return ApiResponse<ProvisionMerchantResponse>.Failed(
                    StatusCodes.Status409Conflict,
                    "This user already has a business",
                    [new ApiError("DuplicateBusiness", "User already has an associated business", nameof(request.EmailAddress))]);
            }

            userId = existingUser.Id;

            if (!existingUser.IsEmailVerified || !existingUser.IsActive)
            {
                existingUser.IsEmailVerified = true;
                existingUser.IsActive = true;
                existingUser.UpdatedBy = actorUserId.ToString();
                existingUser.DateUpdated = DateTime.UtcNow;
                unitOfWork.Update(existingUser);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
        }

        var createBusinessRequest = new CreateBusinessRequest
        {
            Name = request.BusinessName.Trim(),
            OrganizationType = request.OrganizationType,
            IndustryId = request.IndustryId,
            StaffRangeId = request.StaffRangeId,
            Email = normalizedEmail,
            PhoneNumber = normalizedPhone,
            Address = request.Address?.Trim(),
            Country = request.Country?.Trim()
        };

        var createResult = await businessService.CreateAsync(createBusinessRequest, userId, cancellationToken);
        if (!createResult.Success || createResult.Data is null)
        {
            return ApiResponse<ProvisionMerchantResponse>.Failed(
                createResult.StatusCode,
                createResult.Message ?? "Failed to create business",
                createResult.Errors);
        }

        if (!string.IsNullOrWhiteSpace(temporaryPassword))
        {
            var loginLink = string.IsNullOrWhiteSpace(appOptions.Value.AutVentLoginUrl)
                ? "http://localhost:3000/"
                : appOptions.Value.AutVentLoginUrl;

            try
            {
                await emailProvider.SendAsync(
                    EmailTemplates.MerchantCredentials(
                        normalizedEmail,
                        request.FullName.Trim(),
                        createResult.Data.Name,
                        temporaryPassword,
                        loginLink,
                        emailOptions),
                    cancellationToken);
            }
            catch
            {
                if (emailOptions.Value.FailOnError) throw;
            }
        }

        return ApiResponse<ProvisionMerchantResponse>.Created(new ProvisionMerchantResponse
        {
            UserId = userId,
            BusinessId = createResult.Data.BusinessId,
            BusinessName = createResult.Data.Name,
            Email = normalizedEmail,
            TemporaryPassword = temporaryPassword
        }, "Merchant provisioned successfully");
    }

    private async Task<string> GenerateUniqueReferralCodeAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
            var exists = await unitOfWork.Query<User>()
                .AnyAsync(u => u.ReferralCode == code, cancellationToken);
            if (!exists)
            {
                return code;
            }
        }

        return Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
    }

    private static string GenerateTemporaryPassword()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%";
        var bytes = RandomNumberGenerator.GetBytes(16);
        var password = new char[16];
        for (var i = 0; i < password.Length; i++)
        {
            password[i] = chars[bytes[i] % chars.Length];
        }

        return new string(password);
    }
}