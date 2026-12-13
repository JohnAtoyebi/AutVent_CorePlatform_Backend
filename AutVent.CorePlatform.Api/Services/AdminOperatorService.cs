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

public sealed class AdminOperatorService(
    IUnitOfWork unitOfWork,
    IAccessContext accessContext,
    IEmailProvider emailProvider,
    IOptions<EmailOptions> emailOptions,
    IOptions<AppOptions> appOptions,
    IAdminProtectionService adminProtection) : IAdminOperatorService
{
    private const string SystemActor = "system";
    private const string DefaultOperatorRoleName = "BackOfficeAdmin";
    private const string ControlPlaneGroup = "ControlPlane";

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
            .Where(u => !u.IsDeleted && u.Role != null && u.Role.Name.StartsWith("BackOffice"))
            .OrderBy(u => u.FullName)
            .ToListAsync(cancellationToken);

        var result = new List<AdminOperatorResponse>(operators.Count);
        foreach (var user in operators)
        {
            result.Add(await MapOperatorAsync(user, temporaryPassword: null, cancellationToken));
        }

        return ApiResponse<IList<AdminOperatorResponse>>.Ok(result);
    }

    public async Task<ApiResponse<AdminOperatorAccessCatalogResponse>> GetAccessCatalogAsync(
        CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<AdminOperatorAccessCatalogResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "Access denied",
                [new ApiError("Forbidden", "Only platform admins can view the access catalog")]);
        }

        var roles = await unitOfWork.Query<Role>()
            .Where(r => !r.IsDeleted && r.IsActive && r.BusinessId == null && r.Name.StartsWith("BackOffice"))
            .OrderBy(r => r.Name)
            .ToListAsync(cancellationToken);

        var permissions = await unitOfWork.Query<Permission>()
            .Where(p => !p.IsDeleted && p.IsActive && p.Group == ControlPlaneGroup)
            .OrderBy(p => p.Name)
            .Select(p => new AdminPermissionOptionResponse
            {
                Id = p.Id,
                Name = p.Name,
                Description = p.Description,
                Group = p.Group
            })
            .ToListAsync(cancellationToken);

        var roleOptions = new List<AdminRoleOptionResponse>();
        foreach (var role in roles)
        {
            var defaults = await unitOfWork.Query<RolePermission>()
                .Where(rp =>
                    rp.RoleId == role.Id &&
                    rp.IsActive &&
                    !rp.IsDeleted &&
                    rp.Permission != null &&
                    rp.Permission.IsActive &&
                    !rp.Permission.IsDeleted)
                .Select(rp => rp.Permission.Name)
                .OrderBy(n => n)
                .ToListAsync(cancellationToken);

            roleOptions.Add(new AdminRoleOptionResponse
            {
                Id = role.Id,
                Name = role.Name,
                Description = role.Description,
                DefaultPermissions = defaults
            });
        }

        return ApiResponse<AdminOperatorAccessCatalogResponse>.Ok(new AdminOperatorAccessCatalogResponse
        {
            Roles = roleOptions,
            Permissions = permissions
        });
    }

    public async Task<ApiResponse<AdminOperatorResponse>> CreateAsync(
        CreateAdminOperatorRequest request,
        CancellationToken cancellationToken = default)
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

        // Users.PhoneNumber is unique; without this check a reused number surfaces as a 500.
        // Numbers are stored in mixed formats (0814…, +234814…), so match every common form.
        var phoneForms = PhoneLookupForms(request.PhoneNumber);
        var phoneExists = phoneForms.Length > 0 && await unitOfWork.Query<User>()
            .AnyAsync(u => phoneForms.Contains(u.PhoneNumber), cancellationToken);

        if (phoneExists)
        {
            return ApiResponse<AdminOperatorResponse>.Failed(
                StatusCodes.Status409Conflict,
                "This phone number is already used by another account",
                [new ApiError("DuplicatePhone", "This phone number is already used by another account", nameof(request.PhoneNumber))]);
        }

        var role = await ResolveBackOfficeRoleAsync(request.RoleId, cancellationToken);
        if (role is null)
        {
            return ApiResponse<AdminOperatorResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "Select a valid BackOffice role",
                [new ApiError("InvalidRole", "Role must be a BackOffice* platform role", nameof(request.RoleId))]);
        }

        var generatedPassword = string.IsNullOrWhiteSpace(request.Password);
        var password = generatedPassword
            ? GenerateTemporaryPassword()
            : request.Password!.Trim();

        var now = DateTime.UtcNow;
        var user = new User
        {
            FullName = request.FullName.Trim(),
            EmailAddress = normalizedEmail,
            PhoneNumber = request.PhoneNumber.Trim(),
            Password = PasswordHasher.Hash(password),
            IsEmailVerified = true,
            IsActive = true,
            RoleId = role.Id,
            CreatedBy = SystemActor,
            DateCreated = now
        };

        await unitOfWork.CreateAsync(user, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        if (request.PermissionIds is not null)
        {
            await ReplaceUserPermissionsAsync(user.Id, request.PermissionIds, SystemActor, cancellationToken);
        }

        user.Role = role;

        var temporaryPassword = generatedPassword ? password : null;
        if (!string.IsNullOrWhiteSpace(temporaryPassword))
        {
            var loginLink = string.IsNullOrWhiteSpace(appOptions.Value.AdminLoginUrl)
                ? "http://localhost:3001/admin/login"
                : appOptions.Value.AdminLoginUrl;

            try
            {
                await emailProvider.SendAsync(
                    EmailTemplates.OperatorInvite(
                        normalizedEmail,
                        user.FullName,
                        role.Name,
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

        return ApiResponse<AdminOperatorResponse>.Created(
            await MapOperatorAsync(user, temporaryPassword, cancellationToken),
            "Operator invited successfully");
    }

    public async Task<ApiResponse<AdminOperatorResponse>> UpdateAccessAsync(
        long id,
        UpdateAdminOperatorAccessRequest request,
        long actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<AdminOperatorResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "Access denied",
                [new ApiError("Forbidden", "Only platform admins can update operators")]);
        }

        var user = await unitOfWork.Query<User>()
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted, cancellationToken);

        if (user is null || user.Role is null || !user.Role.Name.StartsWith("BackOffice", StringComparison.Ordinal))
        {
            return ApiResponse<AdminOperatorResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Operator not found",
                [new ApiError("OperatorNotFound", "No BackOffice operator found for this id", nameof(id))]);
        }

        if (request.RoleId is long roleId)
        {
            var role = await ResolveBackOfficeRoleAsync(roleId, cancellationToken);
            if (role is null)
            {
                return ApiResponse<AdminOperatorResponse>.Failed(
                    StatusCodes.Status400BadRequest,
                    "Select a valid BackOffice role",
                    [new ApiError("InvalidRole", "Role must be a BackOffice* platform role", nameof(request.RoleId))]);
            }

            if (role.Id != user.RoleId && role.Name != AdminAccessService.SuperAdminRoleName)
            {
                var blocked = await adminProtection.BlockIfProtectedAsync<AdminOperatorResponse>(
                    user, "moved off the admin role", cancellationToken);
                if (blocked is not null) return blocked;
            }

            user.RoleId = role.Id;
            user.Role = role;
        }

        user.UpdatedBy = actorUserId.ToString();
        user.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(user);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        if (request.PermissionIds is not null)
        {
            await ReplaceUserPermissionsAsync(user.Id, request.PermissionIds, actorUserId.ToString(), cancellationToken);
        }

        return ApiResponse<AdminOperatorResponse>.Ok(
            await MapOperatorAsync(user, temporaryPassword: null, cancellationToken),
            "Operator access updated");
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

        if (user is null || user.Role is null || !user.Role.Name.StartsWith("BackOffice", StringComparison.Ordinal))
        {
            return ApiResponse<bool>.Failed(
                StatusCodes.Status404NotFound,
                "Operator not found",
                [new ApiError("OperatorNotFound", "No BackOffice operator found for this id", nameof(id))]);
        }

        if (user.IsActive == isActive)
        {
            return ApiResponse<bool>.Ok(true, $"Operator is already {(isActive ? "active" : "inactive")}");
        }

        if (!isActive)
        {
            var blocked = await adminProtection.BlockIfProtectedAsync<bool>(user, "suspended", cancellationToken);
            if (blocked is not null) return blocked;
        }

        user.IsActive = isActive;
        if (!isActive) user.DateSuspended = DateTime.UtcNow;
        else user.DateSuspended = null;
        user.UpdatedBy = actorUserId.ToString();
        user.DateUpdated = DateTime.UtcNow;

        unitOfWork.Update(user);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ApiResponse<bool>.Ok(true, $"Operator {(isActive ? "activated" : "deactivated")} successfully");
    }

    private async Task<Role?> ResolveBackOfficeRoleAsync(long? roleId, CancellationToken cancellationToken)
    {
        if (roleId is long id)
        {
            return await unitOfWork.Query<Role>()
                .FirstOrDefaultAsync(
                    r => r.Id == id && !r.IsDeleted && r.IsActive && r.BusinessId == null && r.Name.StartsWith("BackOffice"),
                    cancellationToken);
        }

        return await unitOfWork.Query<Role>()
            .FirstOrDefaultAsync(r => r.Name == DefaultOperatorRoleName && r.BusinessId == null && !r.IsDeleted, cancellationToken);
    }

    private async Task ReplaceUserPermissionsAsync(
        long userId,
        IReadOnlyList<long> permissionIds,
        string actor,
        CancellationToken cancellationToken)
    {
        var validIds = await unitOfWork.Query<Permission>()
            .Where(p =>
                permissionIds.Contains(p.Id) &&
                p.Group == ControlPlaneGroup &&
                p.IsActive &&
                !p.IsDeleted)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);

        // Removed rows stay in the table, and (UserId, PermissionId) is unique, so a section
        // ticked again must bring its old row back rather than insert a second one.
        var existing = await unitOfWork.Query<UserPermission>()
            .Where(up => up.UserId == userId)
            .ToListAsync(cancellationToken);

        var wanted = validIds.ToHashSet();
        var now = DateTime.UtcNow;

        foreach (var row in existing)
        {
            var keep = wanted.Remove(row.PermissionId);
            if (keep && row.IsActive && !row.IsDeleted) continue;
            if (!keep && row.IsDeleted) continue;

            row.IsActive = keep;
            row.IsDeleted = !keep;
            row.DateDeleted = keep ? null : now;
            row.UpdatedBy = actor;
            row.DateUpdated = now;
            unitOfWork.Update(row);
        }

        foreach (var permissionId in wanted)
        {
            await unitOfWork.CreateAsync(new UserPermission
            {
                UserId = userId,
                PermissionId = permissionId,
                IsActive = true,
                CreatedBy = actor,
                DateCreated = DateTime.UtcNow
            }, cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task<AdminOperatorResponse> MapOperatorAsync(
        User user,
        string? temporaryPassword,
        CancellationToken cancellationToken)
    {
        var permissions = await GetEffectivePermissionsAsync(user.Id, user.RoleId, cancellationToken);
        return new AdminOperatorResponse
        {
            Id = user.Id,
            FullName = user.FullName,
            EmailAddress = user.EmailAddress,
            PhoneNumber = user.PhoneNumber,
            IsActive = user.IsActive,
            CreatedAt = user.DateCreated,
            RoleId = user.RoleId,
            RoleName = user.Role?.Name ?? "",
            Permissions = permissions,
            TemporaryPassword = temporaryPassword
        };
    }

    private async Task<IReadOnlyList<string>> GetEffectivePermissionsAsync(
        long userId,
        long? roleId,
        CancellationToken cancellationToken)
    {
        var explicitPerms = await unitOfWork.Query<UserPermission>()
            .Where(up =>
                up.UserId == userId &&
                up.IsActive &&
                !up.IsDeleted &&
                up.Permission != null &&
                up.Permission.IsActive &&
                !up.Permission.IsDeleted)
            .Select(up => up.Permission.Name)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(cancellationToken);

        if (explicitPerms.Count > 0)
            return explicitPerms;

        if (roleId is null)
            return [];

        return await unitOfWork.Query<RolePermission>()
            .Where(rp =>
                rp.RoleId == roleId &&
                rp.IsActive &&
                !rp.IsDeleted &&
                rp.Permission != null &&
                rp.Permission.IsActive &&
                !rp.Permission.IsDeleted)
            .Select(rp => rp.Permission.Name)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// The stored forms a Nigerian number may take: the value as sent, plus +234…, 234…, 0… and
    /// the bare 10-digit subscriber number.
    /// </summary>
    private static string[] PhoneLookupForms(string? raw)
    {
        var trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.Length == 0) return [];

        var digits = new string(trimmed.Where(char.IsDigit).ToArray());
        if (digits.StartsWith("234")) digits = digits[3..];
        digits = digits.TrimStart('0');

        if (digits.Length == 0) return [trimmed];

        return new[] { trimmed, $"+234{digits}", $"234{digits}", $"0{digits}", digits }
            .Distinct()
            .ToArray();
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
