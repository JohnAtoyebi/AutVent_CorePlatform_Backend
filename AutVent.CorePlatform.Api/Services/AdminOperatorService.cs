using System.Security.Cryptography;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Common.Security;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public sealed class AdminOperatorService(
    IUnitOfWork unitOfWork,
    IAccessContext accessContext) : IAdminOperatorService
{
    private const string SystemActor = "system";
    private const string OperatorRoleName = "BackOfficeAdmin";

    public async Task<ApiResponse<IList<AdminOperatorResponse>>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<IList<AdminOperatorResponse>>.Failed(
                StatusCodes.Status403Forbidden,
                "Access denied",
                [new ApiError("Forbidden", "Only platform admins can list operators")]);
        }

        var operators = await unitOfWork.Query<User>()
            .Include(u => u.Role)
            .Where(u => !u.IsDeleted && u.Role != null && u.Role.Name == OperatorRoleName)
            .OrderBy(u => u.FullName)
            .Select(u => new AdminOperatorResponse
            {
                Id = u.Id,
                FullName = u.FullName,
                EmailAddress = u.EmailAddress,
                PhoneNumber = u.PhoneNumber,
                IsActive = u.IsActive,
                CreatedAt = u.DateCreated
            })
            .ToListAsync(cancellationToken);

        return ApiResponse<IList<AdminOperatorResponse>>.Ok(operators);
    }

    public async Task<ApiResponse<AdminOperatorResponse>> CreateAsync(CreateAdminOperatorRequest request, CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<AdminOperatorResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "Access denied",
                [new ApiError("Forbidden", "Only platform admins can create operators")]);
        }

        var normalizedEmail = request.EmailAddress.Trim().ToLowerInvariant();
        var emailExists = await unitOfWork.Query<User>()
            .AnyAsync(u => u.EmailAddress.ToLower() == normalizedEmail, cancellationToken);

        if (emailExists)
        {
            return ApiResponse<AdminOperatorResponse>.Failed(
                StatusCodes.Status409Conflict,
                "A user with this email already exists",
                [new ApiError("DuplicateEmail", "Email address already exists", nameof(request.EmailAddress))]);
        }

        var operatorRole = await unitOfWork.Query<Role>()
            .FirstOrDefaultAsync(r => r.Name == OperatorRoleName, cancellationToken);

        if (operatorRole is null)
        {
            return ApiResponse<AdminOperatorResponse>.Failed(
                StatusCodes.Status500InternalServerError,
                "Operator role is not configured",
                [new ApiError("MissingRole", "BackOfficeAdmin role was not found. Run role seeding first.")]);
        }

        var password = string.IsNullOrWhiteSpace(request.Password)
            ? GenerateTemporaryPassword()
            : request.Password.Trim();

        var now = DateTime.UtcNow;
        var user = new User
        {
            FullName = request.FullName.Trim(),
            EmailAddress = normalizedEmail,
            PhoneNumber = request.PhoneNumber.Trim(),
            Password = PasswordHasher.Hash(password),
            IsEmailVerified = true,
            IsActive = true,
            RoleId = operatorRole.Id,
            CreatedBy = SystemActor,
            DateCreated = now
        };

        await unitOfWork.CreateAsync(user, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ApiResponse<AdminOperatorResponse>.Created(new AdminOperatorResponse
        {
            Id = user.Id,
            FullName = user.FullName,
            EmailAddress = user.EmailAddress,
            PhoneNumber = user.PhoneNumber,
            IsActive = user.IsActive,
            CreatedAt = user.DateCreated
        }, "Operator created successfully");
    }

    public async Task<ApiResponse<bool>> ActivateAsync(long id, long actorUserId, CancellationToken cancellationToken = default)
    {
        return await SetOperatorActiveAsync(id, true, actorUserId, cancellationToken);
    }

    public async Task<ApiResponse<bool>> DeactivateAsync(long id, long actorUserId, CancellationToken cancellationToken = default)
    {
        if (id == actorUserId)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status400BadRequest,
                "You cannot deactivate your own operator account",
                [new ApiError("SelfDeactivate", "Operators cannot deactivate themselves", nameof(id))]);
        }

        return await SetOperatorActiveAsync(id, false, actorUserId, cancellationToken);
    }

    private async Task<ApiResponse<bool>> SetOperatorActiveAsync(long id, bool isActive, long actorUserId, CancellationToken cancellationToken)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status403Forbidden,
                "Access denied",
                [new ApiError("Forbidden", "Only platform admins can update operators", nameof(id))]);
        }

        var user = await unitOfWork.Query<User>()
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted, cancellationToken);

        if (user is null || user.Role is null || !string.Equals(user.Role.Name, OperatorRoleName, StringComparison.Ordinal))
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status404NotFound,
                "Operator not found",
                [new ApiError("OperatorNotFound", "No BackOfficeAdmin user found for this id", nameof(id))]);
        }

        if (user.IsActive == isActive)
        {
            return ApiResponse<bool>.Ok(true, $"Operator is already {(isActive ? "active" : "inactive")}");
        }

        user.IsActive = isActive;
        user.UpdatedBy = actorUserId.ToString();
        user.DateUpdated = DateTime.UtcNow;

        unitOfWork.Update(user);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ApiResponse<bool>.Ok(true, $"Operator {(isActive ? "activated" : "deactivated")} successfully");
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