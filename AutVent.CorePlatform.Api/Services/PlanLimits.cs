using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>What a workspace's plan allows. Null means unlimited.</summary>
public sealed record PlanLimits(string Plan, string PlanName, int? MaxStaff, int? MaxPeople, int? MaxVirtualAccounts, int? MaxRecurringDues)
{
    public static readonly PlanLimits Unlimited = new("", "", null, null, null, null);

    /// <summary>After a paid plan ends, its limits hold this long so a late renewal doesn't cut anyone off.</summary>
    public static readonly TimeSpan GracePeriod = TimeSpan.FromDays(3);

    /// <summary>Sort codes of the Paystack virtual accounts a workspace creates (giving, dues, donations, contributions).</summary>
    public const string VirtualAccountSortCodePrefix = "paystack-dva";

    /// <summary>
    /// The limits of the workspace's current plan. A paid plan whose period ended more than
    /// <see cref="GracePeriod"/> ago falls back to Starter: nothing is deleted, but nothing more can be added
    /// and team members beyond Starter's limit can't sign in until it's renewed.
    /// </summary>
    public static async Task<PlanLimits> ForBusinessAsync(IUnitOfWork unitOfWork, long businessId, CancellationToken cancellationToken)
    {
        var subscription = await unitOfWork.Query<BusinessSubscription>()
            .Where(x => x.BusinessId == businessId && x.IsActive && !x.IsDeleted)
            .OrderByDescending(x => x.Id)
            .Select(x => new
            {
                x.Status,
                x.TrialEndDate,
                x.PlanEndDate,
                Plan = x.SubscriptionPlan == null ? null : new
                {
                    x.SubscriptionPlan.Plan,
                    x.SubscriptionPlan.Name,
                    x.SubscriptionPlan.MaxStaff,
                    x.SubscriptionPlan.MaxPeople,
                    x.SubscriptionPlan.MaxVirtualAccounts,
                    x.SubscriptionPlan.MaxRecurringDues,
                },
            })
            .FirstOrDefaultAsync(cancellationToken);

        var starterKey = SubscriptionPlan.Starter.ToString();
        if (subscription?.Plan is { } plan)
        {
            var now = DateTime.UtcNow - GracePeriod;
            var ended = subscription.Status is SubscriptionStatus.Expired or SubscriptionStatus.Cancelled
                ? (subscription.PlanEndDate ?? subscription.TrialEndDate) <= now
                : subscription.Status == SubscriptionStatus.Trial
                    ? subscription.TrialEndDate <= now
                    : subscription.PlanEndDate is { } end && end <= now;

            if (!ended || string.Equals(plan.Plan, starterKey, StringComparison.OrdinalIgnoreCase))
            {
                return new PlanLimits(plan.Plan, plan.Name, plan.MaxStaff, plan.MaxPeople, plan.MaxVirtualAccounts, plan.MaxRecurringDues);
            }
        }

        // No plan, or a paid one that has run out: Starter's limits.
        var starter = await unitOfWork.Query<SubscriptionPlanDefinition>()
            .Where(x => x.Plan == starterKey && !x.IsDeleted)
            .Select(x => new PlanLimits(x.Plan, x.Name, x.MaxStaff, x.MaxPeople, x.MaxVirtualAccounts, x.MaxRecurringDues))
            .FirstOrDefaultAsync(cancellationToken);
        return starter ?? Unlimited;
    }

    /// <summary>Team members holding a seat: active ones, pending invites included, but not the owner.</summary>
    public static Task<int> CountStaffAsync(IUnitOfWork unitOfWork, Business business, CancellationToken cancellationToken) =>
        SeatedStaff(unitOfWork, business).CountAsync(cancellationToken);

    /// <summary>
    /// Team members who keep access when there are more than the plan allows: the longest-standing ones.
    /// The owner chooses differently by deactivating someone, which frees their seat for the next in line.
    /// Null when everyone fits.
    /// </summary>
    public static async Task<HashSet<long>?> StaffWithAccessAsync(IUnitOfWork unitOfWork, Business business, int maxStaff, CancellationToken cancellationToken)
    {
        var seated = await SeatedStaff(unitOfWork, business)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .Take(maxStaff + 1)
            .ToListAsync(cancellationToken);
        return seated.Count <= maxStaff ? null : seated.Take(maxStaff).ToHashSet();
    }

    private static IQueryable<Staff> SeatedStaff(IUnitOfWork unitOfWork, Business business) =>
        unitOfWork.Query<Staff>()
            .Where(x => x.BusinessId == business.Id && !x.IsDeleted && x.IsActive && (x.UserId == null || x.UserId != business.UserId));

    public static Task<int> CountPeopleAsync(IUnitOfWork unitOfWork, long businessId, CancellationToken cancellationToken) =>
        unitOfWork.Query<OrgPerson>()
            .CountAsync(x => x.BusinessId == businessId && !x.IsDeleted, cancellationToken);

    public static Task<int> CountVirtualAccountsAsync(IUnitOfWork unitOfWork, long businessId, CancellationToken cancellationToken) =>
        unitOfWork.Query<BusinessBankAccount>()
            .CountAsync(x => x.BusinessId == businessId && !x.IsDeleted
                && x.SortCode != null && x.SortCode.StartsWith(VirtualAccountSortCodePrefix), cancellationToken);

    public static string StaffLimitMessage(int max) =>
        $"Your plan allows {max:N0} team {(max == 1 ? "member" : "members")} besides the owner. Upgrade your plan to add more.";

    public static string PeopleLimitMessage(int max) =>
        $"Your plan allows up to {max:N0} {(max == 1 ? "person" : "people")}. Upgrade your plan to add more.";

    public static string RecurringDuesLimitMessage(int max) =>
        $"Your plan allows {max:N0} recurring dues {(max == 1 ? "schedule" : "schedules")} switched on at a time. Upgrade your plan for more, or pause one first.";

    public static string VirtualAccountLimitMessage(int max) =>
        $"Your plan allows {max:N0} virtual {(max == 1 ? "account" : "accounts")}. Upgrade your plan to add more.";
}
