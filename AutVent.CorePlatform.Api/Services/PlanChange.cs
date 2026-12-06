using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>What a confirmed plan payment did to the workspace's subscription.</summary>
public enum PlanChangeKind
{
    /// <summary>No paid plan running: the new one starts now.</summary>
    Started,
    /// <summary>Same plan again: the new period is added to the end of the current one.</summary>
    Renewed,
    /// <summary>A dearer plan: starts now, and the unused part of the current one is added as extra days.</summary>
    Upgraded,
    /// <summary>A cheaper plan: starts when the current one (and anything already queued) ends.</summary>
    Scheduled,
}

/// <param name="StartsAt">When the resulting subscription started (for a renewal, the original start).</param>
/// <param name="PaidFrom">When the time this payment bought starts (for a renewal, where the old period ended).</param>
public sealed record PlanChangeResult(PlanChangeKind Kind, DateTime StartsAt, DateTime EndsAt, int CreditDays, DateTime PaidFrom);

/// <summary>
/// Turns a paid plan into a subscription without anyone losing time they paid for. Nothing renews by itself:
/// every payment buys one month or one year.
/// </summary>
public static class PlanChange
{
    private const string SystemActor = "system";

    /// <summary>Adds the subscription for a verified payment. Doesn't save: the caller saves it with the transaction.</summary>
    public static async Task<PlanChangeResult> ApplyAsync(
        IUnitOfWork unitOfWork, BillingSubscriptionTransaction transaction, DateTime now, CancellationToken cancellationToken)
    {
        var businessId = transaction.BusinessId;
        var newPlan = transaction.SubscriptionPlan
            ?? await unitOfWork.Query<SubscriptionPlanDefinition>().FirstAsync(x => x.Id == transaction.SubscriptionPlanId, cancellationToken);
        var actor = businessId.ToString();

        var active = await unitOfWork.Query<BusinessSubscription>()
            .Include(x => x.SubscriptionPlan)
            .Where(x => x.BusinessId == businessId && x.IsActive && !x.IsDeleted)
            .OrderByDescending(x => x.Id)
            .ToListAsync(cancellationToken);
        var scheduled = await unitOfWork.Query<BusinessSubscription>()
            .Where(x => x.BusinessId == businessId && !x.IsDeleted && x.Status == SubscriptionStatus.Scheduled)
            .OrderBy(x => x.PlanStartDate)
            .ToListAsync(cancellationToken);

        // The paid period still running, if any (trials and Starter don't count: there's nothing to carry over).
        var current = active.FirstOrDefault(x =>
            x.Status == SubscriptionStatus.Active
            && x.PlanEndDate > now
            && x.SubscriptionPlan is { MonthlyPrice: > 0 });

        var kind = current is null ? PlanChangeKind.Started
            : current.SubscriptionPlanId == newPlan.Id ? PlanChangeKind.Renewed
            : newPlan.MonthlyPrice < current.SubscriptionPlan.MonthlyPrice ? PlanChangeKind.Scheduled
            : PlanChangeKind.Upgraded;

        if (kind == PlanChangeKind.Scheduled)
        {
            // Queue it behind the current plan and anything already queued.
            var startsAt = scheduled.Select(x => x.PlanEndDate ?? now).Append(current!.PlanEndDate!.Value).Max();
            var endsAt = AddPeriod(startsAt, transaction.BillingCycle);
            await unitOfWork.CreateAsync(NewSubscription(businessId, newPlan.Id, SubscriptionStatus.Scheduled, false, startsAt, endsAt, actor, now), cancellationToken);
            return new PlanChangeResult(kind, startsAt, endsAt, 0, startsAt);
        }

        var creditDays = 0;
        DateTime end;
        var paidFrom = kind == PlanChangeKind.Renewed ? current!.PlanEndDate!.Value : now;
        if (kind == PlanChangeKind.Renewed)
        {
            end = AddPeriod(current!.PlanEndDate!.Value, transaction.BillingCycle);
        }
        else
        {
            end = AddPeriod(now, transaction.BillingCycle);
            if (kind == PlanChangeKind.Upgraded)
            {
                // What's left of the current plan, in money, bought as days of the new one.
                var credit = await UnusedValueAsync(unitOfWork, current!, now, cancellationToken);
                var newPrice = transaction.Amount > 0 ? transaction.Amount : PriceFor(newPlan, transaction.BillingCycle);
                if (credit > 0 && newPrice > 0)
                {
                    var newPeriodDays = (end - now).TotalDays;
                    creditDays = (int)Math.Floor((double)(credit / newPrice) * newPeriodDays);
                    end = end.AddDays(creditDays);
                }
            }
        }

        foreach (var old in active)
        {
            old.IsActive = false;
            old.Status = SubscriptionStatus.Expired;
            old.DateUpdated = now;
            old.UpdatedBy = actor;
            unitOfWork.Update(old);
        }

        var startedAt = kind == PlanChangeKind.Renewed ? current!.PlanStartDate ?? now : now;
        await unitOfWork.CreateAsync(NewSubscription(businessId, newPlan.Id, SubscriptionStatus.Active, true, startedAt, end, actor, now), cancellationToken);

        // Anything queued moves so it still starts when this one ends, with its full length.
        var next = end;
        foreach (var queued in scheduled)
        {
            var length = (queued.PlanEndDate ?? next) - (queued.PlanStartDate ?? next);
            queued.PlanStartDate = next;
            queued.TrialStartDate = next;
            queued.TrialEndDate = next;
            queued.PlanEndDate = next + length;
            queued.DateUpdated = now;
            queued.UpdatedBy = actor;
            unitOfWork.Update(queued);
            next = queued.PlanEndDate.Value;
        }

        return new PlanChangeResult(kind, startedAt, end, creditDays, paidFrom);
    }

    /// <summary>
    /// Starts queued plans whose time has come. The plan they follow has ended by then, so it's closed.
    /// Returns how many started; doesn't save.
    /// </summary>
    public static async Task<int> StartDueAsync(IUnitOfWork unitOfWork, DateTime now, CancellationToken cancellationToken)
    {
        var due = await unitOfWork.Query<BusinessSubscription>()
            .Where(x => !x.IsDeleted && x.Status == SubscriptionStatus.Scheduled && x.PlanStartDate <= now)
            .OrderBy(x => x.PlanStartDate)
            .ToListAsync(cancellationToken);

        foreach (var group in due.GroupBy(x => x.BusinessId))
        {
            var latest = group.Last();
            var previous = await unitOfWork.Query<BusinessSubscription>()
                .Where(x => x.BusinessId == group.Key && x.IsActive && !x.IsDeleted)
                .ToListAsync(cancellationToken);
            foreach (var old in previous)
            {
                old.IsActive = false;
                old.Status = SubscriptionStatus.Expired;
                old.DateUpdated = now;
                old.UpdatedBy = SystemActor;
                unitOfWork.Update(old);
            }

            // Several due at once (nobody ran this for a while): the earlier ones are already over.
            foreach (var sub in group)
            {
                var isLatest = ReferenceEquals(sub, latest);
                sub.Status = isLatest ? SubscriptionStatus.Active : SubscriptionStatus.Expired;
                sub.IsActive = isLatest;
                sub.DateUpdated = now;
                sub.UpdatedBy = SystemActor;
                unitOfWork.Update(sub);
            }
        }

        return due.Count;
    }

    /// <summary>
    /// The unspent value of the current plan: the days left, at the daily rate of the last payment for it
    /// (or its list price if we can't find one).
    /// </summary>
    private static async Task<decimal> UnusedValueAsync(IUnitOfWork unitOfWork, BusinessSubscription current, DateTime now, CancellationToken cancellationToken)
    {
        var left = (current.PlanEndDate!.Value - now).TotalDays;
        if (left <= 0) return 0;

        var payment = await unitOfWork.Query<BillingSubscriptionTransaction>()
            .Where(x => x.BusinessId == current.BusinessId
                        && x.SubscriptionPlanId == current.SubscriptionPlanId
                        && x.VerificationStatus == TransactionVerificationStatus.Verified)
            .OrderByDescending(x => x.VerifiedAt)
            .Select(x => new { x.Amount, x.BillingCycle })
            .FirstOrDefaultAsync(cancellationToken);

        var cycle = payment?.BillingCycle ?? BillingCycle.Monthly;
        var amount = payment?.Amount ?? PriceFor(current.SubscriptionPlan, cycle);
        var cycleDays = cycle == BillingCycle.Annual ? 365.0 : 30.0;
        var paidDays = Math.Min(left, cycleDays * 2); // a ceiling, in case an admin stretched the dates by hand

        return Math.Round(amount * (decimal)(paidDays / cycleDays), 2);
    }

    private static decimal PriceFor(SubscriptionPlanDefinition plan, BillingCycle cycle) =>
        cycle == BillingCycle.Annual ? plan.AnnualPrice : plan.MonthlyPrice;

    private static DateTime AddPeriod(DateTime from, BillingCycle cycle) =>
        cycle == BillingCycle.Annual ? from.AddYears(1) : from.AddMonths(1);

    private static BusinessSubscription NewSubscription(
        long businessId, long planId, SubscriptionStatus status, bool isActive, DateTime start, DateTime end, string actor, DateTime now) => new()
    {
        BusinessId = businessId,
        SubscriptionPlanId = planId,
        Status = status,
        TrialStartDate = start,
        TrialEndDate = start,
        PlanStartDate = start,
        PlanEndDate = end,
        IsActive = isActive,
        CreatedBy = actor,
        DateCreated = now,
    };
}
