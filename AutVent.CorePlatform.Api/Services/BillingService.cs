using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Payments;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public sealed class BillingService(IUnitOfWork unitOfWork, IAuditLogService auditLogService, INotificationService notificationService, IAccessContext accessContext, IPaystackClient paystack, ILogger<BillingService> logger) : IBillingService
{
    public async Task<ApiResponse<BillingTransactionResponse>> CreateAsync(
        long userId,
        CreateBillingTransactionRequest request,
        CancellationToken cancellationToken = default)
    {
        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, cancellationToken);

        if (business is null)
            return ApiResponse<BillingTransactionResponse>.Failed(
                StatusCodes.Status404NotFound, "Business not found for this user.");

        var plan = await unitOfWork.Query<SubscriptionPlanDefinition>()
            .FirstOrDefaultAsync(x => x.Id == request.SubscriptionPlanId && !x.IsDeleted, cancellationToken);

        if (plan is null)
            return ApiResponse<BillingTransactionResponse>.Failed(
                StatusCodes.Status404NotFound, "Subscription plan not found.");

        var price = request.BillingCycle == BillingCycle.Annual ? plan.AnnualPrice : plan.MonthlyPrice;
        if (price < 0.01m)
            return ApiResponse<BillingTransactionResponse>.Failed(
                StatusCodes.Status400BadRequest, $"{plan.Name} has no price yet, so it can't be bought.");

        var duplicate = await unitOfWork.Query<BillingSubscriptionTransaction>()
            .AnyAsync(x => x.TransactionReference == request.TransactionReference, cancellationToken);

        if (duplicate)
            return ApiResponse<BillingTransactionResponse>.Failed(
                StatusCodes.Status409Conflict, "A transaction with this reference already exists.");

        var transaction = new BillingSubscriptionTransaction
        {
            BusinessId = business.Id,
            SubscriptionPlanId = request.SubscriptionPlanId,
            TransactionReference = request.TransactionReference,
            ProviderReference = request.ProviderReference,
            // Priced on the server from the plan; the browser's amount is ignored so a
            // checkout can't be started for less than the plan costs.
            Amount = price,
            Currency = "NGN",
            BillingCycle = request.BillingCycle,
            VerificationStatus = TransactionVerificationStatus.Pending,
            IsActive = true,
            CreatedBy = business.Id.ToString(),
            DateCreated = DateTime.UtcNow
        };

        await unitOfWork.CreateAsync(transaction, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ApiResponse<BillingTransactionResponse>.Ok(MapToResponse(transaction, plan.Name));
    }

    /// <summary>
    /// Merchant reports how a Paystack checkout ended. A claimed success is checked with Paystack
    /// (status, amount and currency) before the plan is granted; the browser's word is never enough.
    /// </summary>
    public async Task<ApiResponse<BillingTransactionResponse>> ConfirmPaymentAsync(
        long userId,
        VerifyBillingTransactionRequest request,
        CancellationToken cancellationToken = default)
    {
        var transaction = await unitOfWork.Query<BillingSubscriptionTransaction>()
            .Include(x => x.SubscriptionPlan)
            .Include(x => x.Business)
            .FirstOrDefaultAsync(x => x.TransactionReference == request.TransactionReference && !x.IsDeleted, cancellationToken);

        if (transaction is null || transaction.Business.UserId != userId)
            return ApiResponse<BillingTransactionResponse>.Failed(
                StatusCodes.Status404NotFound, "Transaction not found.");

        // Already settled: report it as it stands (a double-submit shouldn't look like an error).
        if (transaction.VerificationStatus == TransactionVerificationStatus.Verified)
            return ApiResponse<BillingTransactionResponse>.Ok(MapToResponse(transaction, transaction.SubscriptionPlan.Name), "Payment already confirmed.");
        if (transaction.VerificationStatus != TransactionVerificationStatus.Pending)
            return ApiResponse<BillingTransactionResponse>.Failed(
                StatusCodes.Status409Conflict, "This checkout has already ended. Start a new one to try again.");

        if (request.VerificationStatus != TransactionVerificationStatus.Verified)
        {
            // The popup closes the same way whether the customer gave up, the bank declined the card,
            // or they paid and then closed it. Paystack knows which, so its final answer wins.
            if (paystack.IsConfigured)
            {
                var (paystackResponse, retry) = await ConfirmWithPaystackAsync(transaction, cancellationToken);
                if (!retry) return paystackResponse;
            }
            // Closing or failing a checkout grants nothing, so the merchant's word is fine here.
            return await VerifyAsync(request, cancellationToken);
        }

        var (response, _) = await ConfirmWithPaystackAsync(transaction, cancellationToken);
        return response;
    }

    /// <summary>
    /// Paystack's webhook told us a plan payment succeeded. Paystack is asked again (the webhook body is
    /// only a hint), so this grants nothing the browser path wouldn't. Unlike the browser path it also
    /// rescues checkouts marked abandoned or failed: a bank transfer or USSD payment can finish after
    /// the customer closed the popup.
    /// </summary>
    public async Task<WebhookConfirmResult> ConfirmPaymentFromWebhookAsync(
        string transactionReference,
        CancellationToken cancellationToken = default)
    {
        var transaction = await unitOfWork.Query<BillingSubscriptionTransaction>()
            .Include(x => x.SubscriptionPlan)
            .Include(x => x.Business)
            .FirstOrDefaultAsync(x => x.TransactionReference == transactionReference && !x.IsDeleted, cancellationToken);

        if (transaction is null)
            return new WebhookConfirmResult(ApiResponse<BillingTransactionResponse>.Failed(
                StatusCodes.Status404NotFound, "Transaction not found."), Retry: false);

        if (transaction.VerificationStatus == TransactionVerificationStatus.Verified)
            return new WebhookConfirmResult(ApiResponse<BillingTransactionResponse>.Ok(
                MapToResponse(transaction, transaction.SubscriptionPlan.Name), "Payment already confirmed."), Retry: false);

        var (response, retry) = await ConfirmWithPaystackAsync(transaction, cancellationToken);
        if (response.StatusCode < 300)
            logger.LogInformation("Plan payment {Reference} confirmed from the Paystack webhook.", transactionReference);
        return new WebhookConfirmResult(response, retry);
    }

    /// <summary>
    /// Asks Paystack about the transaction and grants the plan only for a successful charge that covers the
    /// price. Retry is true when the answer may change later (Paystack unreachable or still processing).
    /// </summary>
    private async Task<(ApiResponse<BillingTransactionResponse> Response, bool Retry)> ConfirmWithPaystackAsync(
        BillingSubscriptionTransaction transaction,
        CancellationToken cancellationToken)
    {
        if (!paystack.IsConfigured)
        {
            logger.LogError("Paystack secret key is missing; cannot confirm payment {Reference}.", transaction.TransactionReference);
            return (ApiResponse<BillingTransactionResponse>.Failed(
                StatusCodes.Status503ServiceUnavailable, "We couldn't confirm your payment right now. If you were charged, contact support and we'll sort it out."), true);
        }

        PaystackTransaction? result;
        try
        {
            result = await paystack.VerifyTransactionAsync(transaction.TransactionReference, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Paystack verify failed for {Reference}.", transaction.TransactionReference);
            return (ApiResponse<BillingTransactionResponse>.Failed(
                StatusCodes.Status502BadGateway, "We couldn't reach Paystack to confirm your payment. Refresh in a minute; if you were charged, it will show up."), true);
        }

        var expectedMinor = (long)Math.Round(transaction.Amount * 100m, MidpointRounding.AwayFromZero);
        var paid = result is not null
                   && string.Equals(result.Status, "success", StringComparison.OrdinalIgnoreCase)
                   // Paystack may add its fee on top when the customer bears it, so compare the price we asked
                   // for (requested_amount) and accept any charge that covers it; never accept less.
                   && (result.RequestedAmountMinor ?? result.AmountMinor) >= expectedMinor
                   && result.AmountMinor >= expectedMinor
                   && string.Equals(result.Currency, transaction.Currency, StringComparison.OrdinalIgnoreCase);

        if (paid)
        {
            return (await VerifyAsync(new VerifyBillingTransactionRequest
            {
                TransactionReference = transaction.TransactionReference,
                VerificationStatus = TransactionVerificationStatus.Verified
            }, cancellationToken), false);
        }

        var status = result?.Status?.ToLowerInvariant();
        if (status is "failed" or "abandoned" or "reversed")
        {
            await VerifyAsync(new VerifyBillingTransactionRequest
            {
                TransactionReference = transaction.TransactionReference,
                VerificationStatus = status == "abandoned" ? TransactionVerificationStatus.Abandoned : TransactionVerificationStatus.Failed,
                FailureReason = result?.GatewayResponse ?? $"Paystack reported {status}."
            }, cancellationToken);
            var message = status switch
            {
                "abandoned" => "Checkout cancelled. You haven't been charged.",
                "failed" => string.IsNullOrWhiteSpace(result?.GatewayResponse)
                    ? "Your payment was declined. You haven't been charged or upgraded."
                    : $"Your payment was declined ({result.GatewayResponse.Trim().TrimEnd('.')}). You haven't been charged or upgraded.",
                _ => "Paystack says this payment didn't go through. You haven't been upgraded.",
            };
            return (ApiResponse<BillingTransactionResponse>.Failed(StatusCodes.Status402PaymentRequired, message), false);
        }

        if (result is not null && string.Equals(result.Status, "success", StringComparison.OrdinalIgnoreCase))
        {
            // Paid, but not what the plan costs: never grant the plan; flag it for a person to look at.
            logger.LogWarning("Payment {Reference} amount/currency mismatch: paid {Paid} {Currency}, expected {Expected} {ExpectedCurrency}.",
                transaction.TransactionReference, result.AmountMinor, result.Currency, expectedMinor, transaction.Currency);
            return (ApiResponse<BillingTransactionResponse>.Failed(
                StatusCodes.Status409Conflict, "The amount paid doesn't match the plan price. Contact support and we'll sort it out."), false);
        }

        // Not found yet or still processing: leave it pending so a retry can confirm it.
        return (ApiResponse<BillingTransactionResponse>.Failed(
            StatusCodes.Status409Conflict, "Your payment is still processing. Refresh in a minute."), true);
    }

    public async Task<ApiResponse<BillingTransactionResponse>> VerifyAsync(
        VerifyBillingTransactionRequest request,
        CancellationToken cancellationToken = default)
    {
        var transaction = await unitOfWork.Query<BillingSubscriptionTransaction>()
            .Include(x => x.SubscriptionPlan)
            .FirstOrDefaultAsync(x => x.TransactionReference == request.TransactionReference, cancellationToken);

        User? businessOwner = null;
        Business? business = null;
        PlanChangeResult? change = null;

        if (transaction is null)
            return ApiResponse<BillingTransactionResponse>.Failed(
                StatusCodes.Status404NotFound, "Transaction not found.");

        if (transaction.VerificationStatus == TransactionVerificationStatus.Verified)
            return ApiResponse<BillingTransactionResponse>.Failed(
                StatusCodes.Status409Conflict, "Transaction has already been verified.");

        var now = DateTime.UtcNow;

        if (request.VerificationStatus == TransactionVerificationStatus.Verified)
        {
            // Claim the transaction in one UPDATE so two confirmations at once (browser + webhook)
            // can't both create a subscription. The loser just reports the payment as confirmed.
            var claimed = await unitOfWork.Query<BillingSubscriptionTransaction>()
                .Where(x => x.Id == transaction.Id && x.VerificationStatus != TransactionVerificationStatus.Verified)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(x => x.VerificationStatus, TransactionVerificationStatus.Verified)
                    .SetProperty(x => x.VerifiedAt, now), cancellationToken);
            if (claimed == 0)
                return ApiResponse<BillingTransactionResponse>.Ok(
                    MapToResponse(transaction, transaction.SubscriptionPlan.Name), "Payment already confirmed.");
        }

        transaction.VerificationStatus = request.VerificationStatus;
        transaction.FailureReason = request.FailureReason;
        transaction.VerifiedAt = request.VerificationStatus == TransactionVerificationStatus.Verified
            ? now
            : null;
        transaction.DateUpdated = now;
        transaction.UpdatedBy = transaction.BusinessId.ToString();

        unitOfWork.Update(transaction);

        if (request.VerificationStatus == TransactionVerificationStatus.Verified)
        {
            business = await unitOfWork.Query<Business>()
                .FirstOrDefaultAsync(x => x.Id == transaction.BusinessId && !x.IsDeleted, cancellationToken);

            if (business is not null)
            {
                businessOwner = await unitOfWork.Query<User>()
                    .FirstOrDefaultAsync(x => x.Id == business.UserId && !x.IsDeleted, cancellationToken);
            }

            change = await PlanChange.ApplyAsync(unitOfWork, transaction, now, cancellationToken);
            transaction.PeriodStart = change.PaidFrom;
            transaction.PeriodEnd = change.EndsAt;
            transaction.PlanChange = change.Kind.ToString();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        if (request.VerificationStatus == TransactionVerificationStatus.Verified && business is not null && businessOwner is not null)
        {
            await auditLogService.LogAsync(
                businessOwner.Id,
                AuditAction.SubscriptionPaymentMade,
                nameof(BillingSubscriptionTransaction),
                $"Subscription payment verified for business '{business.BusinessName}'.",
                businessId: business.Id,
                entityId: transaction.Id,
                cancellationToken: cancellationToken);

            await notificationService.CreateAsync(
                new CreateNotificationRequest
                {
                    UserId = businessOwner.Id,
                    BusinessId = business.Id,
                    Type = NotificationType.SubscriptionUpgraded,
                    Title = "Subscription Payment Successful",
                    Message = PlanChangeMessage(transaction.SubscriptionPlan.Name, change),
                    ActionUrl = "/billing/businesses/" + business.Id + "/subscriptions/active"
                },
                cancellationToken);
        }

        return change is null
            ? ApiResponse<BillingTransactionResponse>.Ok(MapToResponse(transaction, transaction.SubscriptionPlan.Name))
            : ApiResponse<BillingTransactionResponse>.Ok(MapToResponse(transaction, transaction.SubscriptionPlan.Name),
                PlanChangeMessage(transaction.SubscriptionPlan.Name, change));
    }

    /// <summary>Says what the payment did, in the owner's terms.</summary>
    private static string PlanChangeMessage(string planName, PlanChangeResult? change) => change?.Kind switch
    {
        PlanChangeKind.Scheduled =>
            $"Payment received. Your current plan carries on until {change.StartsAt:d MMMM yyyy}; {planName} starts then and runs to {change.EndsAt:d MMMM yyyy}.",
        PlanChangeKind.Renewed =>
            $"Payment received. {planName} is renewed to {change.EndsAt:d MMMM yyyy}.",
        PlanChangeKind.Upgraded when change.CreditDays > 0 =>
            $"You're on {planName} now. The unused part of your old plan added {change.CreditDays} {(change.CreditDays == 1 ? "day" : "days")}, so it runs to {change.EndsAt:d MMMM yyyy}.",
        PlanChangeKind.Upgraded or PlanChangeKind.Started =>
            $"You're on {planName} now, until {change.EndsAt:d MMMM yyyy}.",
        _ => $"Payment for the {planName} plan was successful.",
    };

    public async Task<ApiResponse<BillingTransactionResponse>> GetByIdAsync(
        long id,
        CancellationToken cancellationToken = default)
    {
        var transaction = await unitOfWork.Query<BillingSubscriptionTransaction>()
            .Include(x => x.SubscriptionPlan)
            .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);

        if (transaction is null)
            return ApiResponse<BillingTransactionResponse>.Failed(
                StatusCodes.Status404NotFound, "Transaction not found.");

        return ApiResponse<BillingTransactionResponse>.Ok(
            MapToResponse(transaction, transaction.SubscriptionPlan.Name));
    }

    public async Task<ApiResponse<PagedResponse<BillingTransactionResponse>>> GetAllAsync(
        long userId,
        PagedQueryRequest request,
        CancellationToken cancellationToken = default)
    {
        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, cancellationToken);

        if (business is null)
            return ApiResponse<PagedResponse<BillingTransactionResponse>>.Failed(
                StatusCodes.Status404NotFound,
                "Business not found for this user.");

        var query = unitOfWork.Query<BillingSubscriptionTransaction>()
            .Include(x => x.SubscriptionPlan)
            .Where(x => x.BusinessId == business.Id && !x.IsDeleted);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim().ToLower();
            query = query.Where(x =>
                x.TransactionReference.ToLower().Contains(search) ||
                (x.ProviderReference != null && x.ProviderReference.ToLower().Contains(search)));
        }

        if (request.Filters is not null &&
            request.Filters.TryGetValue("verificationStatus", out var statusFilter) &&
            Enum.TryParse<TransactionVerificationStatus>(statusFilter, ignoreCase: true, out var parsedStatus))
        {
            query = query.Where(x => x.VerificationStatus == parsedStatus);
        }

        if (request.Filters is not null &&
            request.Filters.TryGetValue("billingCycle", out var cycleFilter) &&
            Enum.TryParse<BillingCycle>(cycleFilter, ignoreCase: true, out var parsedCycle))
        {
            query = query.Where(x => x.BillingCycle == parsedCycle);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        query = request.SortBy?.ToLower() switch
        {
            "oldest" => query.OrderBy(x => x.Id),
            _ => query.OrderByDescending(x => x.Id)
        };

        var items = await query
            .Skip((request.PageNumber - 1) * request.PageSize)
            .Take(request.PageSize)
            .Select(x => MapToResponse(x, x.SubscriptionPlan.Name))
            .ToListAsync(cancellationToken);

        var paged = new PagedResponse<BillingTransactionResponse>
        {
            PageNumber = request.PageNumber,
            PageSize = request.PageSize,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)request.PageSize),
            Items = items
        };

        return ApiResponse<PagedResponse<BillingTransactionResponse>>.Ok(paged);
    }

    public async Task<ApiResponse<PagedResponse<BusinessSubscriptionResponse>>> GetSubscriptionsByBusinessIdAsync(
        long businessId,
        long userId,
        PagedQueryRequest request,
        CancellationToken cancellationToken = default)
    {
        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.Id == businessId && !x.IsDeleted, cancellationToken);

        if (business is null)
            return ApiResponse<PagedResponse<BusinessSubscriptionResponse>>.Failed(
                StatusCodes.Status404NotFound,
                "Business not found.");

        if (!accessContext.IsPlatformAdmin && business.UserId != userId)
            return ApiResponse<PagedResponse<BusinessSubscriptionResponse>>.Failed(
                StatusCodes.Status403Forbidden,
                "You do not have access to this business subscriptions.");

        var query = unitOfWork.Query<BusinessSubscription>()
            .Include(x => x.SubscriptionPlan)
            .Where(x => x.BusinessId == businessId && !x.IsDeleted);

        if (request.Filters is not null &&
            request.Filters.TryGetValue("status", out var statusFilter) &&
            Enum.TryParse<SubscriptionStatus>(statusFilter, ignoreCase: true, out var parsedStatus))
        {
            query = query.Where(x => x.Status == parsedStatus);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        query = request.SortBy?.ToLower() switch
        {
            "oldest" => query.OrderBy(x => x.Id),
            _ => query.OrderByDescending(x => x.Id)
        };

        var items = await query
            .Skip((request.PageNumber - 1) * request.PageSize)
            .Take(request.PageSize)
            .Select(x => MapToResponse(x, x.SubscriptionPlan.Name))
            .ToListAsync(cancellationToken);

        var paged = new PagedResponse<BusinessSubscriptionResponse>
        {
            PageNumber = request.PageNumber,
            PageSize = request.PageSize,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)request.PageSize),
            Items = items
        };

        return ApiResponse<PagedResponse<BusinessSubscriptionResponse>>.Ok(paged);
    }

    public async Task<ApiResponse<BusinessSubscriptionResponse>> GetActiveSubscriptionByBusinessIdAsync(
        long businessId,
        long userId,
        CancellationToken cancellationToken = default)
    {
        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.Id == businessId && !x.IsDeleted, cancellationToken);

        if (business is null)
            return ApiResponse<BusinessSubscriptionResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Business not found.");

        if (!accessContext.IsPlatformAdmin && business.UserId != userId)
            return ApiResponse<BusinessSubscriptionResponse>.Failed(
                StatusCodes.Status403Forbidden,
                "You do not have access to this business subscriptions.");

        var activeSubscription = await unitOfWork.Query<BusinessSubscription>()
            .Include(x => x.SubscriptionPlan)
            .Where(x => x.BusinessId == businessId && x.IsActive && !x.IsDeleted)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (activeSubscription is null)
            return ApiResponse<BusinessSubscriptionResponse>.Failed(
                StatusCodes.Status404NotFound,
                "Active subscription not found for this business.");

        var next = await unitOfWork.Query<BusinessSubscription>()
            .Where(x => x.BusinessId == businessId && !x.IsDeleted && x.Status == SubscriptionStatus.Scheduled)
            .OrderBy(x => x.PlanStartDate)
            .Select(x => new { x.SubscriptionPlan.Name, x.PlanStartDate })
            .FirstOrDefaultAsync(cancellationToken);

        return ApiResponse<BusinessSubscriptionResponse>.Ok(
            MapToResponse(activeSubscription, activeSubscription.SubscriptionPlan.Name, next?.Name, next?.PlanStartDate));
    }

    private static BillingTransactionResponse MapToResponse(BillingSubscriptionTransaction t, string planName) =>
        new()
        {
            Id = t.Id,
            BusinessId = t.BusinessId,
            SubscriptionPlanId = t.SubscriptionPlanId,
            SubscriptionPlanName = planName,
            TransactionReference = t.TransactionReference,
            ProviderReference = t.ProviderReference,
            Amount = t.Amount,
            Currency = t.Currency,
            BillingCycle = t.BillingCycle.ToString(),
            VerificationStatus = t.VerificationStatus.ToString(),
            FailureReason = t.FailureReason,
            VerifiedAt = t.VerifiedAt,
            DateCreated = t.DateCreated,
            DateUpdated = t.DateUpdated
        };

    private static BusinessSubscriptionResponse MapToResponse(
        BusinessSubscription s, string planName, string? nextPlanName = null, DateTime? nextPlanStartDate = null) =>
        new()
        {
            Id = s.Id,
            BusinessId = s.BusinessId,
            SubscriptionPlanId = s.SubscriptionPlanId,
            SubscriptionPlanName = planName,
            Status = s.Status.ToString(),
            TrialStartDate = s.TrialStartDate,
            TrialEndDate = s.TrialEndDate,
            PlanStartDate = s.PlanStartDate,
            PlanEndDate = s.PlanEndDate,
            NextPlanName = nextPlanName,
            NextPlanStartDate = nextPlanStartDate,
            DateCreated = s.DateCreated,
            DateUpdated = s.DateUpdated
        };
}

/// <summary>Outcome of a webhook confirmation; Retry tells the caller to let Paystack send it again.</summary>
public sealed record WebhookConfirmResult(ApiResponse<BillingTransactionResponse> Response, bool Retry);
