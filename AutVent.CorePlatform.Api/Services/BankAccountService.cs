using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public sealed class BankAccountService(
    IUnitOfWork unitOfWork,
    IAccessContext accessContext,
    IPermissionAccessService permissionAccess) : IBankAccountService
{
    private const string SystemActor = "system";

    /// <summary>Owners always pass; team members need this permission to add or change accounts.</summary>
    public const string ManagePermission = "org.virtual_accounts";

    public async Task<ApiResponse<IList<BankAccountResponse>>> GetAllAsync(long userId, CancellationToken cancellationToken = default)
    {
        var business = await ResolveBusinessAsync(userId, cancellationToken);
        if (business is null)
            return ApiResponse<IList<BankAccountResponse>>.Failed(StatusCodes.Status404NotFound, "Business not found",
                [new ApiError("BusinessNotFound", "Create a business before managing bank accounts", "userId")]);

        var accounts = await unitOfWork.Query<BusinessBankAccount>()
            .Where(b => b.BusinessId == business.Id && !b.IsDeleted)
            .OrderByDescending(b => b.IsDefault)
            .ThenBy(b => b.Id)
            .Select(b => new BankAccountResponse
            {
                Id = b.Id,
                BankName = b.BankName,
                AccountNumber = b.AccountNumber,
                AccountName = b.AccountName,
                SortCode = b.SortCode,
                UnitId = b.UnitId,
                EventId = b.EventId,
                IsDefault = b.IsDefault,
                IsActive = b.IsActive,
                BusinessId = b.BusinessId
            })
            .ToListAsync(cancellationToken);

        return ApiResponse<IList<BankAccountResponse>>.Ok(accounts);
    }

    public async Task<ApiResponse<BankAccountResponse>> CreateAsync(CreateBankAccountRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var business = await ResolveBusinessAsync(userId, cancellationToken);
        if (business is null)
            return ApiResponse<BankAccountResponse>.Failed(StatusCodes.Status404NotFound, "Business not found",
                [new ApiError("BusinessNotFound", "Create a business before managing bank accounts", "userId")]);

        if (!await CanManageAsync(userId, business.Id, cancellationToken))
            return Denied<BankAccountResponse>();

        var limitError = await VirtualAccountLimitErrorAsync(request.SortCode, business.Id, cancellationToken);
        if (limitError is not null) return limitError;

        if (request.UnitId.HasValue && request.EventId.HasValue)
        {
            return ApiResponse<BankAccountResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "A virtual account cannot link to both a unit and an event",
                [new ApiError("ScopeConflict", "Provide either unitId or eventId, not both", "unitId")]);
        }

        if (request.UnitId.HasValue)
        {
            var unitOk = await unitOfWork.Query<OrgUnit>()
                .AnyAsync(x => x.Id == request.UnitId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
            if (!unitOk)
            {
                return ApiResponse<BankAccountResponse>.Failed(
                    StatusCodes.Status404NotFound,
                    "Unit not found",
                    [new ApiError("UnitNotFound", "Unit not found for this organization", "unitId")]);
            }

            var unitTaken = await unitOfWork.Query<BusinessBankAccount>()
                .AnyAsync(
                    x => x.BusinessId == business.Id && x.UnitId == request.UnitId && !x.IsDeleted,
                    cancellationToken);
            if (unitTaken)
            {
                return ApiResponse<BankAccountResponse>.Failed(
                    StatusCodes.Status409Conflict,
                    "This unit already has a virtual account",
                    [new ApiError("UnitAccountExists", "This unit already has a virtual account", "unitId")]);
            }
        }

        if (request.EventId.HasValue)
        {
            var eventOk = await unitOfWork.Query<OrgEvent>()
                .AnyAsync(x => x.Id == request.EventId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
            if (!eventOk)
            {
                return ApiResponse<BankAccountResponse>.Failed(
                    StatusCodes.Status404NotFound,
                    "Event not found",
                    [new ApiError("EventNotFound", "Event not found for this organization", "eventId")]);
            }

            var eventTaken = await unitOfWork.Query<BusinessBankAccount>()
                .AnyAsync(
                    x => x.BusinessId == business.Id && x.EventId == request.EventId && !x.IsDeleted,
                    cancellationToken);
            if (eventTaken)
            {
                return ApiResponse<BankAccountResponse>.Failed(
                    StatusCodes.Status409Conflict,
                    "This event already has a virtual account",
                    [new ApiError("EventAccountExists", "This event already has a virtual account", "eventId")]);
            }
        }

        var now = DateTime.UtcNow;

        // If this is the first account or caller requests default, clear existing default
        if (request.IsDefault)
            await ClearDefaultAsync(business.Id, cancellationToken);

        var account = new BusinessBankAccount
        {
            BusinessId = business.Id,
            BankName = request.BankName.Trim(),
            AccountNumber = request.AccountNumber.Trim(),
            AccountName = request.AccountName.Trim(),
            SortCode = request.SortCode?.Trim(),
            UnitId = request.UnitId,
            EventId = request.EventId,
            IsDefault = request.IsDefault,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };

        // Auto-set default if it's the only account
        var hasAny = await unitOfWork.Query<BusinessBankAccount>()
            .AnyAsync(b => b.BusinessId == business.Id && !b.IsDeleted, cancellationToken);
        if (!hasAny) account.IsDefault = true;

        await unitOfWork.CreateAsync(account, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ApiResponse<BankAccountResponse>.Created(Map(account), "Bank account added successfully");
    }

    public async Task<ApiResponse<BankAccountResponse>> UpdateAsync(long id, CreateBankAccountRequest request, long userId, CancellationToken cancellationToken = default)
    {
        var (account, err) = await ResolveAccountAsync<BankAccountResponse>(id, userId, cancellationToken);
        if (err is not null) return err;

        if (request.IsDefault && !account!.IsDefault)
            await ClearDefaultAsync(account.BusinessId, cancellationToken);

        account!.BankName = request.BankName.Trim();
        account.AccountNumber = request.AccountNumber.Trim();
        account.AccountName = request.AccountName.Trim();
        account.SortCode = request.SortCode?.Trim();
        account.IsDefault = request.IsDefault;
        account.UpdatedBy = SystemActor;
        account.DateUpdated = DateTime.UtcNow;

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ApiResponse<BankAccountResponse>.Ok(Map(account), "Bank account updated successfully");
    }

    public async Task<ApiResponse<bool>> DeleteAsync(long id, long userId, CancellationToken cancellationToken = default)
    {
        var (account, err) = await ResolveAccountAsync<bool>(id, userId, cancellationToken);
        if (err is not null) return err;

        unitOfWork.Delete(account!);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        // Auto-promote the oldest remaining account to default if the deleted one was default
        if (account!.IsDefault)
        {
            var next = await unitOfWork.Query<BusinessBankAccount>()
                .Where(b => b.BusinessId == account.BusinessId && !b.IsDeleted)
                .OrderBy(b => b.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (next is not null)
            {
                next.IsDefault = true;
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
        }

        return ApiResponse<bool>.Ok(true, "Bank account deleted successfully");
    }

    public async Task<ApiResponse<BankAccountResponse>> SetDefaultAsync(long id, long userId, CancellationToken cancellationToken = default)
    {
        var (account, err) = await ResolveAccountAsync<BankAccountResponse>(id, userId, cancellationToken);
        if (err is not null) return err;

        await ClearDefaultAsync(account!.BusinessId, cancellationToken);
        account!.IsDefault = true;
        account.UpdatedBy = SystemActor;
        account.DateUpdated = DateTime.UtcNow;

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ApiResponse<BankAccountResponse>.Ok(Map(account), "Default bank account updated");
    }

    public async Task<ApiResponse<IList<BankAccountResponse>>> GetByBusinessIdAsync(long businessId, CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
        {
            return ApiResponse<IList<BankAccountResponse>>.Failed(
                StatusCodes.Status403Forbidden,
                "Access denied",
                [new ApiError("Forbidden", "Only platform admins can list accounts by business", nameof(businessId))]);
        }

        var businessExists = await unitOfWork.Query<Business>()
            .AnyAsync(b => b.Id == businessId && !b.IsDeleted, cancellationToken);

        if (!businessExists)
        {
            return ApiResponse<IList<BankAccountResponse>>.Failed(
                StatusCodes.Status404NotFound,
                "Business not found",
                [new ApiError("BusinessNotFound", "No business found for this id", nameof(businessId))]);
        }

        var accounts = await unitOfWork.Query<BusinessBankAccount>()
            .Where(b => b.BusinessId == businessId && !b.IsDeleted)
            .OrderByDescending(b => b.IsDefault)
            .ThenBy(b => b.Id)
            .Select(b => new BankAccountResponse
            {
                Id = b.Id,
                BankName = b.BankName,
                AccountNumber = b.AccountNumber,
                AccountName = b.AccountName,
                SortCode = b.SortCode,
                UnitId = b.UnitId,
                EventId = b.EventId,
                IsDefault = b.IsDefault,
                IsActive = b.IsActive,
                BusinessId = b.BusinessId
            })
            .ToListAsync(cancellationToken);

        return ApiResponse<IList<BankAccountResponse>>.Ok(accounts);
    }

    public async Task<ApiResponse<BankAccountResponse>> SetActiveAsync(long id, bool isActive, long actorUserId, CancellationToken cancellationToken = default)
    {
        var (account, err) = await ResolveAccountAsync<BankAccountResponse>(id, actorUserId, cancellationToken);
        if (err is not null) return err;

        if (account!.IsActive == isActive)
        {
            return ApiResponse<BankAccountResponse>.Ok(
                Map(account),
                $"Bank account is already {(isActive ? "active" : "inactive")}");
        }

        account.IsActive = isActive;
        account.UpdatedBy = actorUserId.ToString();
        account.DateUpdated = DateTime.UtcNow;

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ApiResponse<BankAccountResponse>.Ok(Map(account), $"Bank account {(isActive ? "activated" : "deactivated")} successfully");
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    // The owner's business, or the one the user works in as active staff.
    /// <summary>Paystack virtual accounts count against the plan; ordinary bank accounts don't.</summary>
    private async Task<ApiResponse<BankAccountResponse>?> VirtualAccountLimitErrorAsync(string? sortCode, long businessId, CancellationToken ct)
    {
        if (sortCode is null || !sortCode.Trim().StartsWith(PlanLimits.VirtualAccountSortCodePrefix, StringComparison.Ordinal)) return null;

        var max = (await PlanLimits.ForBusinessAsync(unitOfWork, businessId, ct)).MaxVirtualAccounts;
        if (max is null || await PlanLimits.CountVirtualAccountsAsync(unitOfWork, businessId, ct) < max) return null;

        var message = PlanLimits.VirtualAccountLimitMessage(max.Value);
        return ApiResponse<BankAccountResponse>.Failed(StatusCodes.Status409Conflict, message,
            [new ApiError("VirtualAccountLimitExceeded", message, "sortCode")]);
    }

    private Task<Business?> ResolveBusinessAsync(long userId, CancellationToken ct) =>
        permissionAccess.ResolveBusinessAsync(userId, ct);

    private Task<bool> CanManageAsync(long userId, long businessId, CancellationToken ct) =>
        permissionAccess.HasPermissionAsync(userId, businessId, ManagePermission, ct);

    private static ApiResponse<T> Denied<T>() =>
        ApiResponse<T>.Failed(StatusCodes.Status403Forbidden,
            "Only the owner or someone with permission to manage virtual accounts can do this.",
            [new ApiError("PermissionDenied", $"Missing permission: {ManagePermission}", "permission")]);

    private async Task<(BusinessBankAccount? account, ApiResponse<T>? error)> ResolveAccountAsync<T>(long id, long userId, CancellationToken ct)
    {
        var account = await unitOfWork.Query<BusinessBankAccount>()
            .Include(b => b.Business)
            .FirstOrDefaultAsync(b => b.Id == id && !b.IsDeleted, ct);

        if (account is null)
            return (null, ApiResponse<T>.Failed(StatusCodes.Status404NotFound, "Bank account not found",
                [new ApiError("NotFound", "Bank account not found", nameof(id))]));

        if (!accessContext.IsPlatformAdmin)
        {
            var business = await ResolveBusinessAsync(userId, ct);
            if (business is null || business.Id != account.BusinessId)
                return (null, ApiResponse<T>.Failed(StatusCodes.Status403Forbidden, "Access denied",
                    [new ApiError("Forbidden", "This bank account does not belong to your business", nameof(id))]));

            if (!await CanManageAsync(userId, business.Id, ct))
                return (null, Denied<T>());
        }

        return (account, null);
    }

    private async Task ClearDefaultAsync(long businessId, CancellationToken ct)
    {
        var current = await unitOfWork.Query<BusinessBankAccount>()
            .Where(b => b.BusinessId == businessId && b.IsDefault && !b.IsDeleted)
            .ToListAsync(ct);

        foreach (var b in current) b.IsDefault = false;
    }

    private static BankAccountResponse Map(BusinessBankAccount b) => new()
    {
        Id = b.Id,
        BankName = b.BankName,
        AccountNumber = b.AccountNumber,
        AccountName = b.AccountName,
        SortCode = b.SortCode,
        UnitId = b.UnitId,
        EventId = b.EventId,
        IsDefault = b.IsDefault,
        IsActive = b.IsActive,
        BusinessId = b.BusinessId
    };
}
