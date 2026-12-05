using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;

namespace AutVent.CorePlatform.Api.Services;

public sealed class SubscriptionPlanSeeder(IUnitOfWork unitOfWork)
{
    private const string SystemActor = "system";

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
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
                MaxVirtualAccounts: 1
            ),
            (
                Plan: SubscriptionPlan.Growth,
                Name: "Growth",
                Description: "For growing organizations with more people and a bigger team.",
                MonthlyPrice: 29.99m,
                AnnualPrice: 299.99m,
                MaxStores: 5,
                MaxStaff: 5,
                MaxProducts: 1000,
                MaxPeople: 100,
                MaxVirtualAccounts: 5
            ),
            (
                Plan: SubscriptionPlan.Enterprise,
                Name: "Enterprise",
                Description: "Unlimited people and team for large organizations.",
                MonthlyPrice: 99.99m,
                AnnualPrice: 999.99m,
                MaxStores: (int?)null,
                MaxStaff: (int?)null,
                MaxProducts: (int?)null,
                MaxPeople: (int?)null,
                MaxVirtualAccounts: (int?)null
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
                    IsActive = true,
                    CreatedBy = SystemActor,
                    DateCreated = DateTime.UtcNow
                }, cancellationToken);
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
