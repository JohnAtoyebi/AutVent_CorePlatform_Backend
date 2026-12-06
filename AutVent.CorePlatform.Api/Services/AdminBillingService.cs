using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public interface IAdminBillingService
{
    Task<ApiResponse<SubscriptionPaymentListResponse>> GetPaymentsAsync(
        SubscriptionPaymentQuery query, CancellationToken cancellationToken = default);
}

/// <summary>What workspaces paid AutVent for their plans, across every workspace. Admin only.</summary>
public sealed class AdminBillingService(IUnitOfWork unitOfWork) : IAdminBillingService
{
    public async Task<ApiResponse<SubscriptionPaymentListResponse>> GetPaymentsAsync(
        SubscriptionPaymentQuery query, CancellationToken cancellationToken = default)
    {
        var rows = unitOfWork.Query<BillingSubscriptionTransaction>().AsNoTracking().Where(x => !x.IsDeleted);

        if (query.BusinessId.HasValue) rows = rows.Where(x => x.BusinessId == query.BusinessId.Value);
        if (query.From.HasValue) rows = rows.Where(x => x.DateCreated >= query.From.Value);
        if (query.To.HasValue) rows = rows.Where(x => x.DateCreated < query.To.Value);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLower();
            rows = rows.Where(x =>
                x.TransactionReference.ToLower().Contains(term) ||
                (x.ProviderReference != null && x.ProviderReference.ToLower().Contains(term)) ||
                x.Business.BusinessName.ToLower().Contains(term) ||
                x.Business.User.FullName.ToLower().Contains(term) ||
                x.Business.User.EmailAddress.ToLower().Contains(term));
        }

        // Status tab counts and money figures cover the search and dates, not the status filter.
        var counts = await rows
            .GroupBy(x => x.VerificationStatus)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        int CountOf(TransactionVerificationStatus status) => counts.FirstOrDefault(c => c.Status == status)?.Count ?? 0;

        var paid = rows.Where(x => x.VerificationStatus == TransactionVerificationStatus.Verified);
        var paidAmount = await paid.SumAsync(x => (decimal?)x.Amount, cancellationToken) ?? 0m;
        var payingWorkspaces = await paid.Select(x => x.BusinessId).Distinct().CountAsync(cancellationToken);

        if (query.Status.HasValue) rows = rows.Where(x => x.VerificationStatus == query.Status.Value);

        var totalCount = await rows.CountAsync(cancellationToken);
        var page = Math.Max(1, query.PageNumber);
        var size = Math.Clamp(query.PageSize, 1, 200);

        var items = await rows
            .OrderByDescending(x => x.DateCreated)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * size)
            .Take(size)
            .Select(x => new
            {
                x.Id,
                x.TransactionReference,
                x.ProviderReference,
                x.BusinessId,
                x.Business.BusinessName,
                x.Business.OrganizationType,
                OwnerName = x.Business.User.FullName,
                OwnerEmail = x.Business.User.EmailAddress,
                PlanName = x.SubscriptionPlan.Name,
                x.BillingCycle,
                x.Amount,
                x.Currency,
                x.VerificationStatus,
                x.FailureReason,
                x.DateCreated,
                x.VerifiedAt,
                x.PeriodStart,
                x.PeriodEnd,
                x.PlanChange
            })
            .ToListAsync(cancellationToken);

        return ApiResponse<SubscriptionPaymentListResponse>.Ok(new SubscriptionPaymentListResponse
        {
            PageNumber = page,
            PageSize = size,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)size),
            Items = items.Select(x => new SubscriptionPaymentResponse
            {
                Id = x.Id,
                Reference = x.TransactionReference,
                ProviderReference = x.ProviderReference,
                BusinessId = x.BusinessId,
                BusinessName = x.BusinessName,
                OrganizationType = x.OrganizationType.ToString(),
                OwnerName = string.IsNullOrWhiteSpace(x.OwnerName) ? null : x.OwnerName,
                OwnerEmail = string.IsNullOrWhiteSpace(x.OwnerEmail) ? null : x.OwnerEmail,
                PlanName = x.PlanName,
                BillingCycle = x.BillingCycle.ToString(),
                Amount = x.Amount,
                Currency = x.Currency,
                Status = x.VerificationStatus.ToString(),
                FailureReason = x.FailureReason,
                CreatedAt = x.DateCreated,
                PaidAt = x.VerifiedAt,
                PeriodStart = x.PeriodStart,
                PeriodEnd = x.PeriodEnd,
                PlanChange = x.PlanChange
            }).ToList(),
            PaidAmount = paidAmount,
            PaidCount = CountOf(TransactionVerificationStatus.Verified),
            PendingCount = CountOf(TransactionVerificationStatus.Pending),
            FailedCount = CountOf(TransactionVerificationStatus.Failed),
            AbandonedCount = CountOf(TransactionVerificationStatus.Abandoned),
            PayingWorkspaces = payingWorkspaces
        });
    }
}
