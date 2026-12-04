using System.Text.RegularExpressions;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

public interface ISubscriptionExtensionService
{
    Task<ApiResponse<SubscriptionExtensionResponse>> ExtendAsync(long businessId, ExtendSubscriptionRequest request, long actorUserId, CancellationToken cancellationToken = default);
    Task<ApiResponse<List<TrialCouponResponse>>> ListCouponsAsync(CancellationToken cancellationToken = default);
    Task<ApiResponse<TrialCouponResponse>> CreateCouponAsync(CreateTrialCouponRequest request, long actorUserId, CancellationToken cancellationToken = default);
    Task<ApiResponse<TrialCouponResponse>> UpdateCouponAsync(long id, UpdateTrialCouponRequest request, long actorUserId, CancellationToken cancellationToken = default);
    Task<ApiResponse<SubscriptionExtensionResponse>> RedeemCouponAsync(long userId, RedeemTrialCouponRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Gives workspaces more time: admins extend a trial or plan directly, or hand out coupon codes
/// that owners redeem for extra trial days.
/// </summary>
public sealed partial class SubscriptionExtensionService(
    IUnitOfWork unitOfWork,
    IEmailProvider emailProvider,
    IOptions<EmailOptions> emailOptions,
    IOptions<AppOptions> appOptions,
    IAuditLogService auditLogService,
    INotificationService notificationService,
    IAccessContext accessContext,
    ILogger<SubscriptionExtensionService> logger) : ISubscriptionExtensionService
{
    private const int MaxDays = 366;

    [GeneratedRegex("^[A-Z0-9-]{4,40}$")]
    private static partial Regex CodePattern();

    public async Task<ApiResponse<SubscriptionExtensionResponse>> ExtendAsync(
        long businessId,
        ExtendSubscriptionRequest request,
        long actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
            return Fail<SubscriptionExtensionResponse>(StatusCodes.Status403Forbidden, "Forbidden", "Only platform admins can extend subscriptions.");

        if (request.Days is null == request.NewEndDate is null)
            return Fail<SubscriptionExtensionResponse>(StatusCodes.Status400BadRequest, "InvalidExtension", "Send either a number of days or a new end date.");
        if (request.Days is < 1 or > MaxDays)
            return Fail<SubscriptionExtensionResponse>(StatusCodes.Status400BadRequest, "InvalidDays", $"Days must be between 1 and {MaxDays}.", nameof(request.Days));

        var now = DateTime.UtcNow;
        DateTime? exactEnd = request.NewEndDate is { } requested ? EndOfDayWat(requested) : null;
        if (exactEnd is not null && (exactEnd <= now || exactEnd > now.AddDays(MaxDays * 3)))
            return Fail<SubscriptionExtensionResponse>(StatusCodes.Status400BadRequest, "InvalidEndDate", "Pick a date in the future, within three years.", nameof(request.NewEndDate));

        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.Id == businessId && !x.IsDeleted, cancellationToken);
        if (business is null)
            return Fail<SubscriptionExtensionResponse>(StatusCodes.Status404NotFound, "BusinessNotFound", "Workspace not found.");

        var subscription = await LatestSubscriptionAsync(businessId, cancellationToken);
        if (subscription is null)
        {
            // Older workspaces may have no subscription row at all: start a Starter trial.
            var starter = await unitOfWork.Query<SubscriptionPlanDefinition>()
                .FirstAsync(x => x.Plan == nameof(SubscriptionPlan.Starter), cancellationToken);
            subscription = new BusinessSubscription
            {
                BusinessId = business.Id,
                SubscriptionPlanId = starter.Id,
                SubscriptionPlan = starter,
                Status = SubscriptionStatus.Trial,
                TrialStartDate = now,
                TrialEndDate = now,
                IsActive = true,
                CreatedBy = actorUserId.ToString(),
                DateCreated = now
            };
            await unitOfWork.CreateAsync(subscription, cancellationToken);
        }

        // A paid plan (now or before) is extended as a plan; anything else is a trial.
        var isPlan = subscription.Status == SubscriptionStatus.Active || subscription.PlanStartDate is not null;
        var previousEnd = isPlan ? subscription.PlanEndDate ?? now : subscription.TrialEndDate;
        var newEnd = exactEnd ?? Max(previousEnd, now).AddDays(request.Days!.Value);

        if (isPlan)
        {
            subscription.Status = SubscriptionStatus.Active;
            subscription.PlanEndDate = newEnd;
        }
        else
        {
            subscription.Status = SubscriptionStatus.Trial;
            subscription.TrialEndDate = newEnd;
        }
        subscription.IsActive = true;
        subscription.DateUpdated = now;
        subscription.UpdatedBy = actorUserId.ToString();
        if (subscription.Id > 0) unitOfWork.Update(subscription);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var daysAdded = Math.Max(0, (int)Math.Round((newEnd - Max(previousEnd, now)).TotalDays));
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note is { Length: > 300 }) note = note[..300];

        await auditLogService.LogAsync(
            actorUserId,
            AuditAction.SubscriptionExtended,
            nameof(BusinessSubscription),
            $"{(isPlan ? "Plan" : "Trial")} for '{business.BusinessName}' extended to {newEnd:yyyy-MM-dd}" +
            (note is null ? "." : $". Note: {note}"),
            businessId: business.Id,
            entityId: subscription.Id,
            cancellationToken: cancellationToken);

        var notified = false;
        if (request.NotifyCustomer)
        {
            notified = await NotifyOwnerAsync(business, isTrial: !isPlan, subscription.SubscriptionPlan.Name, daysAdded, newEnd, note, couponCode: null, cancellationToken);
        }

        return ApiResponse<SubscriptionExtensionResponse>.Ok(
            ToResponse(business.Id, subscription, isPlan, previousEnd, newEnd, daysAdded, notified),
            isPlan ? "Plan extended" : "Trial extended");
    }

    public async Task<ApiResponse<List<TrialCouponResponse>>> ListCouponsAsync(CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
            return Fail<List<TrialCouponResponse>>(StatusCodes.Status403Forbidden, "Forbidden", "Only platform admins can view coupons.");

        var coupons = await unitOfWork.Query<TrialCoupon>()
            .AsNoTracking()
            .Where(x => !x.IsDeleted)
            .OrderByDescending(x => x.Id)
            .ToListAsync(cancellationToken);

        var now = DateTime.UtcNow;
        return ApiResponse<List<TrialCouponResponse>>.Ok(coupons.Select(c => ToResponse(c, now)).ToList());
    }

    public async Task<ApiResponse<TrialCouponResponse>> CreateCouponAsync(
        CreateTrialCouponRequest request,
        long actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
            return Fail<TrialCouponResponse>(StatusCodes.Status403Forbidden, "Forbidden", "Only platform admins can create coupons.");

        var code = NormalizeCode(request.Code);
        if (!CodePattern().IsMatch(code))
            return Fail<TrialCouponResponse>(StatusCodes.Status400BadRequest, "InvalidCode", "Use 4 to 40 letters, numbers or dashes.", nameof(request.Code));
        if (request.ExtraDays is < 1 or > MaxDays)
            return Fail<TrialCouponResponse>(StatusCodes.Status400BadRequest, "InvalidDays", $"Extra days must be between 1 and {MaxDays}.", nameof(request.ExtraDays));
        if (request.MaxRedemptions is < 1)
            return Fail<TrialCouponResponse>(StatusCodes.Status400BadRequest, "InvalidLimit", "The limit must be at least 1, or left empty for no limit.", nameof(request.MaxRedemptions));

        var expires = request.ExpiresAtUtc is { } e ? EndOfDayWat(e) : (DateTime?)null;
        if (expires is not null && expires <= DateTime.UtcNow)
            return Fail<TrialCouponResponse>(StatusCodes.Status400BadRequest, "InvalidExpiry", "The expiry date must be in the future.", nameof(request.ExpiresAtUtc));

        if (await unitOfWork.Query<TrialCoupon>().AnyAsync(x => x.Code == code, cancellationToken))
            return Fail<TrialCouponResponse>(StatusCodes.Status409Conflict, "CodeTaken", "A coupon with this code already exists.", nameof(request.Code));

        var now = DateTime.UtcNow;
        var coupon = new TrialCoupon
        {
            Code = code,
            Description = Trim(request.Description, 300),
            ExtraDays = request.ExtraDays,
            MaxRedemptions = request.MaxRedemptions,
            ExpiresAtUtc = expires,
            IsActive = true,
            CreatedBy = actorUserId.ToString(),
            DateCreated = now
        };
        await unitOfWork.CreateAsync(coupon, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            actorUserId,
            AuditAction.TrialCouponCreated,
            nameof(TrialCoupon),
            $"Coupon {code} created ({coupon.ExtraDays} days).",
            entityId: coupon.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<TrialCouponResponse>.Created(ToResponse(coupon, now), "Coupon created");
    }

    public async Task<ApiResponse<TrialCouponResponse>> UpdateCouponAsync(
        long id,
        UpdateTrialCouponRequest request,
        long actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (!accessContext.IsPlatformAdmin)
            return Fail<TrialCouponResponse>(StatusCodes.Status403Forbidden, "Forbidden", "Only platform admins can change coupons.");

        var coupon = await unitOfWork.Query<TrialCoupon>()
            .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (coupon is null)
            return Fail<TrialCouponResponse>(StatusCodes.Status404NotFound, "CouponNotFound", "Coupon not found.");

        if (request.MaxRedemptions is { } max && max < Math.Max(1, coupon.RedemptionCount))
            return Fail<TrialCouponResponse>(StatusCodes.Status400BadRequest, "InvalidLimit",
                $"The limit can't be below the {coupon.RedemptionCount:N0} times it has already been used.", nameof(request.MaxRedemptions));

        if (request.Description is not null) coupon.Description = Trim(request.Description, 300);
        if (request.ClearMaxRedemptions) coupon.MaxRedemptions = null;
        else if (request.MaxRedemptions is not null) coupon.MaxRedemptions = request.MaxRedemptions;
        if (request.ClearExpiry) coupon.ExpiresAtUtc = null;
        else if (request.ExpiresAtUtc is { } e) coupon.ExpiresAtUtc = EndOfDayWat(e);
        if (request.IsActive is { } active) coupon.IsActive = active;

        var now = DateTime.UtcNow;
        coupon.DateUpdated = now;
        coupon.UpdatedBy = actorUserId.ToString();
        unitOfWork.Update(coupon);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            actorUserId,
            AuditAction.TrialCouponUpdated,
            nameof(TrialCoupon),
            $"Coupon {coupon.Code} updated ({(coupon.IsActive ? "on" : "paused")}).",
            entityId: coupon.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<TrialCouponResponse>.Ok(ToResponse(coupon, now), "Coupon updated");
    }

    public async Task<ApiResponse<SubscriptionExtensionResponse>> RedeemCouponAsync(
        long userId,
        RedeemTrialCouponRequest request,
        CancellationToken cancellationToken = default)
    {
        // Only the owner can change billing for the workspace.
        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, cancellationToken);
        if (business is null)
            return Fail<SubscriptionExtensionResponse>(StatusCodes.Status403Forbidden, "OwnerOnly", "Only the workspace owner can redeem a code.");

        var code = NormalizeCode(request.Code);
        var now = DateTime.UtcNow;
        var coupon = string.IsNullOrEmpty(code)
            ? null
            : await unitOfWork.Query<TrialCoupon>().FirstOrDefaultAsync(x => x.Code == code && !x.IsDeleted, cancellationToken);

        // One message for unknown, paused and expired codes, so codes can't be probed.
        if (coupon is null || !coupon.IsActive || coupon.ExpiresAtUtc <= now)
            return Fail<SubscriptionExtensionResponse>(StatusCodes.Status400BadRequest, "InvalidCoupon", "That code isn't valid. Check it and try again.", nameof(request.Code));
        if (coupon.MaxRedemptions is { } max && coupon.RedemptionCount >= max)
            return Fail<SubscriptionExtensionResponse>(StatusCodes.Status400BadRequest, "CouponUsedUp", "That code has already been fully used.", nameof(request.Code));

        if (await unitOfWork.Query<TrialCouponRedemption>().AnyAsync(x => x.TrialCouponId == coupon.Id && x.BusinessId == business.Id, cancellationToken))
            return Fail<SubscriptionExtensionResponse>(StatusCodes.Status409Conflict, "AlreadyRedeemed", "You've already used this code.", nameof(request.Code));

        var subscription = await LatestSubscriptionAsync(business.Id, cancellationToken);
        if (subscription is null || subscription.Status == SubscriptionStatus.Active || subscription.PlanStartDate is not null)
            return Fail<SubscriptionExtensionResponse>(StatusCodes.Status400BadRequest, "TrialOnly", "This code extends free trials, and your workspace is on a paid plan.", nameof(request.Code));

        var previousEnd = subscription.TrialEndDate;
        var newEnd = Max(previousEnd, now).AddDays(coupon.ExtraDays);

        subscription.Status = SubscriptionStatus.Trial;
        subscription.TrialEndDate = newEnd;
        subscription.IsActive = true;
        subscription.DateUpdated = now;
        subscription.UpdatedBy = userId.ToString();
        unitOfWork.Update(subscription);

        coupon.RedemptionCount += 1;
        coupon.DateUpdated = now;
        unitOfWork.Update(coupon);

        await unitOfWork.CreateAsync(new TrialCouponRedemption
        {
            TrialCouponId = coupon.Id,
            BusinessId = business.Id,
            RedeemedByUserId = userId,
            DaysAdded = coupon.ExtraDays,
            PreviousEndDate = previousEnd,
            NewEndDate = newEnd,
            RedeemedAtUtc = now,
            IsActive = true,
            CreatedBy = userId.ToString(),
            DateCreated = now
        }, cancellationToken);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Unique (coupon, workspace) index: a double-click raced us.
            return Fail<SubscriptionExtensionResponse>(StatusCodes.Status409Conflict, "AlreadyRedeemed", "You've already used this code.", nameof(request.Code));
        }

        await auditLogService.LogAsync(
            userId,
            AuditAction.TrialCouponRedeemed,
            nameof(TrialCoupon),
            $"Coupon {coupon.Code} redeemed: trial extended to {newEnd:yyyy-MM-dd}.",
            businessId: business.Id,
            entityId: coupon.Id,
            cancellationToken: cancellationToken);

        await notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = userId,
            BusinessId = business.Id,
            Type = NotificationType.General,
            Title = "Trial extended",
            Message = $"Code {coupon.Code} added {coupon.ExtraDays} days to your free trial.",
            ActionUrl = "/settings/billing"
        }, cancellationToken);

        var plan = await unitOfWork.Query<SubscriptionPlanDefinition>()
            .Where(x => x.Id == subscription.SubscriptionPlanId)
            .Select(x => x.Name)
            .FirstAsync(cancellationToken);
        var notified = await NotifyOwnerAsync(business, isTrial: true, plan, coupon.ExtraDays, newEnd, note: null, coupon.Code, cancellationToken);

        return ApiResponse<SubscriptionExtensionResponse>.Ok(
            new SubscriptionExtensionResponse
            {
                BusinessId = business.Id,
                Status = subscription.Status.ToString(),
                PlanName = plan,
                Extended = "trial",
                PreviousEndDate = previousEnd,
                NewEndDate = newEnd,
                DaysAdded = coupon.ExtraDays,
                CustomerNotified = notified
            },
            $"{coupon.ExtraDays} days added to your free trial.");
    }

    private async Task<BusinessSubscription?> LatestSubscriptionAsync(long businessId, CancellationToken cancellationToken) =>
        await unitOfWork.Query<BusinessSubscription>()
            .Include(x => x.SubscriptionPlan)
            .Where(x => x.BusinessId == businessId && !x.IsDeleted)
            .OrderByDescending(x => x.IsActive)
            .ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);

    private async Task<bool> NotifyOwnerAsync(
        Business business,
        bool isTrial,
        string planName,
        int daysAdded,
        DateTime newEnd,
        string? note,
        string? couponCode,
        CancellationToken cancellationToken)
    {
        try
        {
            var owner = await unitOfWork.Query<User>()
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == business.UserId, cancellationToken);
            if (owner is null || string.IsNullOrWhiteSpace(owner.EmailAddress)) return false;

            var billingLink = (appOptions.Value.FrontendBaseUrl ?? string.Empty).TrimEnd('/') + "/settings/billing";
            await emailProvider.SendAsync(
                EmailTemplates.SubscriptionExtended(
                    owner.EmailAddress, owner.FullName, business.BusinessName, isTrial, planName,
                    daysAdded, newEnd, note, couponCode, billingLink, emailOptions),
                cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Extension email for business {BusinessId} could not be sent.", business.Id);
            return false;
        }
    }

    /// <summary>A date picked in the admin means "through the end of that day" in Nigeria (UTC+1).</summary>
    private static DateTime EndOfDayWat(DateTime value) =>
        DateTime.SpecifyKind(value.Date.AddDays(1).AddHours(-1).AddSeconds(-1), DateTimeKind.Utc);

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    private static string NormalizeCode(string? code) =>
        (code ?? string.Empty).Trim().Replace(" ", string.Empty).ToUpperInvariant();

    private static string? Trim(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length > max ? trimmed[..max] : trimmed;
    }

    private static SubscriptionExtensionResponse ToResponse(
        long businessId, BusinessSubscription s, bool isPlan, DateTime previousEnd, DateTime newEnd, int daysAdded, bool notified) =>
        new()
        {
            BusinessId = businessId,
            Status = s.Status.ToString(),
            PlanName = s.SubscriptionPlan?.Name ?? string.Empty,
            Extended = isPlan ? "plan" : "trial",
            PreviousEndDate = previousEnd,
            NewEndDate = newEnd,
            DaysAdded = daysAdded,
            CustomerNotified = notified
        };

    private static TrialCouponResponse ToResponse(TrialCoupon c, DateTime now) =>
        new()
        {
            Id = c.Id,
            Code = c.Code,
            Description = c.Description,
            ExtraDays = c.ExtraDays,
            MaxRedemptions = c.MaxRedemptions,
            RedemptionCount = c.RedemptionCount,
            ExpiresAtUtc = c.ExpiresAtUtc,
            IsActive = c.IsActive,
            State = !c.IsActive ? "paused"
                : c.ExpiresAtUtc <= now ? "expired"
                : c.MaxRedemptions is { } max && c.RedemptionCount >= max ? "used up"
                : "active",
            DateCreated = c.DateCreated
        };

    private static ApiResponse<T> Fail<T>(int status, string code, string message, string? field = null) =>
        ApiResponse<T>.Failed(status, message, [new ApiError(code, message, field)]);
}
