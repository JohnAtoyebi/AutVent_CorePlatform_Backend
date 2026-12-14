using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;

namespace AutVent.CorePlatform.Api.Services;

public sealed class SubscriptionPlanSeeder(IUnitOfWork unitOfWork)
{
    private const string SystemActor = "system";

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        // Naira (billing charges NGN through Paystack). Only used when a plan doesn't exist yet;
        // live prices are edited in the admin panel's Plans page.
        var plans = new[]
        {
            (
                Plan: SubscriptionPlan.Starter,
                Name: "Starter",
                Description: "For small organizations getting started.",
                MonthlyPrice: 0m,
                AnnualPrice: 0m,
                MaxStores: 1,
                MaxStaff: 1,
                MaxProducts: 100,
                MaxPeople: 5,
                MaxVirtualAccounts: 1,
                MaxRecurringDues: 1
            ),
            (
                Plan: SubscriptionPlan.Growth,
                Name: "Growth",
                Description: "For growing organizations with more people and a bigger team.",
                MonthlyPrice: 15_000m,
                AnnualPrice: 150_000m,
                MaxStores: 5,
                MaxStaff: 5,
                MaxProducts: 1000,
                MaxPeople: 100,
                MaxVirtualAccounts: 5,
                MaxRecurringDues: 3
            ),
            (
                Plan: SubscriptionPlan.Enterprise,
                Name: "Enterprise",
                Description: "Unlimited people and team for large organizations.",
                MonthlyPrice: 45_000m,
                AnnualPrice: 450_000m,
                MaxStores: (int?)null,
                MaxStaff: (int?)null,
                MaxProducts: (int?)null,
                MaxPeople: (int?)null,
                MaxVirtualAccounts: (int?)null,
                MaxRecurringDues: (int?)null
            )
        };

        foreach (var p in plans)
        {
            var planKey = p.Plan.ToString();
            var exists = unitOfWork.Query<SubscriptionPlanDefinition>()
                .Any(x => x.Plan == planKey);

            if (!exists)
            {
                await unitOfWork.CreateAsync(new SubscriptionPlanDefinition
                {
                    Plan = planKey,
                    Name = p.Name,
                    Description = p.Description,
                    MonthlyPrice = p.MonthlyPrice,
                    AnnualPrice = p.AnnualPrice,
                    MaxStores = p.MaxStores,
                    MaxStaff = p.MaxStaff,
                    MaxProducts = p.MaxProducts,
                    MaxPeople = p.MaxPeople,
                    MaxVirtualAccounts = p.MaxVirtualAccounts,
                    MaxRecurringDues = p.MaxRecurringDues,
                    IsActive = true,
                    CreatedBy = SystemActor,
                    DateCreated = DateTime.UtcNow
                }, cancellationToken);
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
