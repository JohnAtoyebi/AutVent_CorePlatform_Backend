using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;

namespace AutVent.CorePlatform.Api.Services;

public sealed class BusinessIndustrySeeder(IUnitOfWork unitOfWork)
{
    private const string SystemActor = "system";

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var industries = GetIndustries();
        
        foreach (var industryName in industries)
        {
            var existing = unitOfWork.Query<BusinessIndustry>()
                .FirstOrDefault(x => x.Name.ToLower() == industryName.ToLower());

            if (existing is not null && existing.Name != industryName)
            {
                // Same industry, new spelling (e.g. "Non-Profit" -> "Non-profit").
                existing.Name = industryName;
                existing.DateUpdated = DateTime.UtcNow;
                existing.UpdatedBy = SystemActor;
                unitOfWork.Update(existing);
            }

            if (existing is null)
            {
                var entity = new BusinessIndustry
                {
                    Name = industryName,
                    IsActive = true,
                    CreatedBy = SystemActor,
                    DateCreated = DateTime.UtcNow
                };

                await unitOfWork.CreateAsync(entity, cancellationToken);
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static IReadOnlyList<string> GetIndustries() =>
    [
        "Retail",
        "Wholesale & Distribution",
        "Manufacturing",
        "Restaurant & Food Service",
        "Fashion & Apparel",
        "Beauty & Cosmetics",
        "Electronics & Gadgets",
        "Pharmacy & Healthcare",
        "Logistics & Delivery",
        "Professional Services",
        "Education & Training",
        "Hospitality & Tourism",
        "Real Estate & Property Management",
        "Agriculture & Agribusiness",
        "Automotive",
        "Construction & Building Materials",
        "Home & Furniture",
        "Sports & Fitness",
        "Entertainment & Media",
        "E-commerce",
        "Technology & Software",
        "Financial Services",
        "Non-profit & NGO",
        "Religious Organization",
        "Others"
    ];
}
