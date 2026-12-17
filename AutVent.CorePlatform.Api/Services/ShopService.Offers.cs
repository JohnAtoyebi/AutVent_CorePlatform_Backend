using System.Globalization;
using System.Text.RegularExpressions;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>What changes an online order's total besides the items: discount codes, pickup and delivery.</summary>
public sealed partial class ShopService
{
    private const int MaxDeliveryAreas = 50;
    private const decimal MaxDeliveryFee = 1_000_000m;

    /// <summary>Nigeria is an hour ahead of UTC all year.</summary>
    private static readonly TimeSpan NigeriaOffset = TimeSpan.FromHours(1);

    /// <summary>Orders that have used up their discount code. A cancelled order gives its use back.</summary>
    private static readonly List<ShopOrderStatus> CountsAsUsed = [ShopOrderStatus.Paid, ShopOrderStatus.Fulfilled, ShopOrderStatus.NeedsAttention];

    [GeneratedRegex("^[A-Z0-9][A-Z0-9-]{2,23}$")]
    private static partial Regex DiscountCodePattern();

    // ── Public ────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<ShopQuoteResponse>> QuoteAsync(string slug, ShopQuoteRequest request, CancellationToken cancellationToken = default)
    {
        var business = await FindOpenShopAsync(NormalizeSlug(slug), cancellationToken);
        if (business is null) return ShopNotFound<ShopQuoteResponse>();

        var lines = (request.Items ?? [])
            .Where(x => x.Quantity is > 0 and <= MaxQuantityPerLine)
            .GroupBy(x => x.ProductId)
            .Take(MaxLines)
            .ToDictionary(g => g.Key, g => g.Sum(x => Math.Min(x.Quantity, MaxQuantityPerLine)));
        var ids = lines.Keys.ToList();
        var products = (await ShopProducts(business.ShopStoreId!.Value)
                .Include(x => x.ProductCategory)
                .Where(x => ids.Contains(x.Id))
                .ToListAsync(cancellationToken))
            .Select(MapPublicProduct)
            .Where(x => x is not null)
            .Select(x => x!)
            .ToList();
        var subTotal = products.Sum(x => x.Price * Math.Min(lines[x.Id], Math.Max(0, x.Available)));

        var code = CleanCode(request.DiscountCode);
        ShopDiscountCode? discount = null;
        string? problem = null;
        if (code.Length > 0) (discount, problem) = await FindDiscountAsync(business.Id, code, subTotal, null, null, cancellationToken);

        return ApiResponse<ShopQuoteResponse>.Ok(new ShopQuoteResponse
        {
            Products = products,
            SubTotal = subTotal,
            DiscountCode = discount?.Code,
            DiscountAmount = DiscountOn(discount, subTotal),
            DiscountProblem = problem
        });
    }

    /// <summary>The code when it works for this cart, or why it doesn't. Email and phone are known only at checkout.</summary>
    private async Task<(ShopDiscountCode? Discount, string? Problem)> FindDiscountAsync(
        long businessId, string code, decimal subTotal, string? email, string? phone, CancellationToken cancellationToken)
    {
        var discount = await unitOfWork.Query<ShopDiscountCode>()
            .FirstOrDefaultAsync(x => x.BusinessId == businessId && x.Code == code && !x.IsDeleted, cancellationToken);
        if (discount is null || !discount.IsActive) return (null, "That discount code isn't valid.");
        if (discount.EndsAtUtc is { } ends && DateTime.UtcNow >= ends) return (null, "That discount code has ended.");
        if (discount.MinimumOrder is { } minimum && subTotal < minimum)
            return (null, $"That code works on orders of ₦{minimum:N0} or more.");

        var used = unitOfWork.Query<ShopOrder>()
            .Where(x => x.DiscountCodeId == discount.Id && !x.IsDeleted && CountsAsUsed.Contains(x.Status));
        if (discount.MaxUses is { } limit && await used.CountAsync(cancellationToken) >= limit)
            return (null, "That discount code has been used up.");

        if (discount.OncePerCustomer && email is not null && phone is not null)
        {
            // 0803…, +234 803… and 234803… are one customer.
            var digits = new string(phone.Where(char.IsDigit).ToArray());
            var ending = digits.Length > 10 ? digits[^10..] : digits;
            if (await used.AnyAsync(x => x.CustomerEmail == email ||
                                         x.CustomerPhone.Replace(" ", "").Replace("-", "").EndsWith(ending), cancellationToken))
                return (null, "You've already used that discount code.");
        }

        return (discount, null);
    }

    /// <summary>Comes off the items, never off delivery, and never more than the items cost.</summary>
    private static decimal DiscountOn(ShopDiscountCode? discount, decimal subTotal) => discount switch
    {
        null => 0m,
        { Type: SaleDiscountType.Percentage } => Math.Round(subTotal * Math.Min(discount.Value, 100m) / 100m, 2, MidpointRounding.AwayFromZero),
        _ => Math.Min(discount.Value, subTotal)
    };

    private async Task<List<ShopDeliveryAreaResponse>> DeliveryAreasAsync(long businessId, CancellationToken cancellationToken) =>
        await unitOfWork.Query<ShopDeliveryArea>()
            .Where(x => x.BusinessId == businessId && !x.IsDeleted)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Id)
            .Select(x => new ShopDeliveryAreaResponse { Id = x.Id, Name = x.Name, Fee = x.Fee })
            .ToListAsync(cancellationToken);

    private static string CleanCode(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    // ── Owner ─────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<ShopSettingsResponse>> SaveDeliveryAsync(long userId, SaveShopDeliveryRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await OwnerBusinessAsync<ShopSettingsResponse>(userId, cancellationToken);
        if (error is not null) return error;

        var wanted = (request.Areas ?? []).Select(x => (x.Id, Name: (x.Name ?? string.Empty).Trim(), x.Fee)).ToList();
        if (wanted.Count > MaxDeliveryAreas) return Invalid<ShopSettingsResponse>(nameof(request.Areas), $"You can add up to {MaxDeliveryAreas} delivery areas.");
        if (wanted.Any(x => x.Name.Length is 0 or > 80)) return Invalid<ShopSettingsResponse>(nameof(request.Areas), "Give every delivery area a name of up to 80 letters.");
        if (wanted.Any(x => x.Fee is < 0 or > MaxDeliveryFee)) return Invalid<ShopSettingsResponse>(nameof(request.Areas), $"A delivery price must be between ₦0 and ₦{MaxDeliveryFee:N0}.");
        if (wanted.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            return Invalid<ShopSettingsResponse>(nameof(request.Areas), "Two delivery areas have the same name.");

        var now = DateTime.UtcNow;
        var actor = userId.ToString(CultureInfo.InvariantCulture);
        var existing = await unitOfWork.Query<ShopDeliveryArea>()
            .Where(x => x.BusinessId == business.Id && !x.IsDeleted)
            .ToListAsync(cancellationToken);

        for (var i = 0; i < wanted.Count; i++)
        {
            var (id, name, fee) = wanted[i];
            var area = id is null ? null : existing.FirstOrDefault(x => x.Id == id);
            if (area is null)
            {
                await unitOfWork.CreateAsync(new ShopDeliveryArea
                {
                    BusinessId = business.Id,
                    Name = name,
                    Fee = Math.Round(fee, 2),
                    SortOrder = i,
                    IsActive = true,
                    CreatedBy = actor,
                    DateCreated = now
                }, cancellationToken);
                continue;
            }
            area.Name = name;
            area.Fee = Math.Round(fee, 2);
            area.SortOrder = i;
            area.DateUpdated = now;
            area.UpdatedBy = actor;
            unitOfWork.Update(area);
        }

        foreach (var area in existing.Where(x => wanted.All(w => w.Id != x.Id)))
        {
            area.IsDeleted = true;
            area.DateDeleted = now;
            area.UpdatedBy = actor;
            unitOfWork.Update(area);
        }

        business.ShopPickupEnabled = request.PickupEnabled;
        business.ShopPickupNote = Trimmed(request.PickupNote, 300);
        business.DateUpdated = now;
        business.UpdatedBy = actor;
        unitOfWork.Update(business);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ApiResponse<ShopSettingsResponse>.Ok(await MapSettingsAsync(business, cancellationToken), "Pickup and delivery saved");
    }

    public async Task<ApiResponse<IReadOnlyCollection<ShopDiscountResponse>>> ListDiscountsAsync(long userId, CancellationToken cancellationToken = default)
    {
        var (business, error) = await OwnerBusinessAsync<IReadOnlyCollection<ShopDiscountResponse>>(userId, cancellationToken);
        if (error is not null) return error;
        return ApiResponse<IReadOnlyCollection<ShopDiscountResponse>>.Ok(await DiscountsAsync(business.Id, cancellationToken));
    }

    public async Task<ApiResponse<IReadOnlyCollection<ShopDiscountResponse>>> CreateDiscountAsync(long userId, CreateShopDiscountRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await OwnerBusinessAsync<IReadOnlyCollection<ShopDiscountResponse>>(userId, cancellationToken);
        if (error is not null) return error;

        var code = CleanCode(request.Code);
        if (!DiscountCodePattern().IsMatch(code)) return InvalidDiscount(nameof(request.Code), "Use 3 to 24 letters, numbers and hyphens for the code.");
        if (!Enum.IsDefined(request.Type)) return InvalidDiscount(nameof(request.Type), "Choose a percentage or an amount.");
        if (request.Type == SaleDiscountType.Percentage && (request.Value <= 0 || request.Value > 100))
            return InvalidDiscount(nameof(request.Value), "Enter a percentage between 1 and 100.");
        if (request.Value is <= 0 or > MaximumOrder) return InvalidDiscount(nameof(request.Value), "Enter how much to take off.");
        if (request.MinimumOrder is < 0 or > MaximumOrder) return InvalidDiscount(nameof(request.MinimumOrder), "Enter a smallest order of ₦0 or more.");
        if (request.MaxUses is < 1) return InvalidDiscount(nameof(request.MaxUses), "The number of uses must be 1 or more.");
        var today = DateOnly.FromDateTime(DateTime.UtcNow + NigeriaOffset);
        if (request.LastDay < today) return InvalidDiscount(nameof(request.LastDay), "The last day can't be in the past.");

        if (await unitOfWork.Query<ShopDiscountCode>().AnyAsync(x => x.BusinessId == business.Id && x.Code == code && !x.IsDeleted, cancellationToken))
            return InvalidDiscount(nameof(request.Code), "You already have that code.");

        await unitOfWork.CreateAsync(new ShopDiscountCode
        {
            BusinessId = business.Id,
            Code = code,
            Type = request.Type,
            Value = Math.Round(request.Value, 2),
            MinimumOrder = request.MinimumOrder is > 0 ? Math.Round(request.MinimumOrder.Value, 2) : null,
            MaxUses = request.MaxUses,
            OncePerCustomer = request.OncePerCustomer,
            EndsAtUtc = request.LastDay is { } last
                ? DateTime.SpecifyKind(last.AddDays(1).ToDateTime(TimeOnly.MinValue) - NigeriaOffset, DateTimeKind.Utc)
                : null,
            IsActive = true,
            CreatedBy = userId.ToString(CultureInfo.InvariantCulture),
            DateCreated = DateTime.UtcNow
        }, cancellationToken);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            logger.LogInformation(ex, "Discount code {Code} was added twice at once.", code);
            return InvalidDiscount(nameof(request.Code), "You already have that code.");
        }
        return ApiResponse<IReadOnlyCollection<ShopDiscountResponse>>.Ok(await DiscountsAsync(business.Id, cancellationToken), "Discount code added");
    }

    /// <summary>Switches a code on or off, or removes it. Orders that used it keep their discount.</summary>
    public async Task<ApiResponse<IReadOnlyCollection<ShopDiscountResponse>>> ChangeDiscountAsync(
        long userId, long id, bool isActive, bool remove, CancellationToken cancellationToken = default)
    {
        var (business, error) = await OwnerBusinessAsync<IReadOnlyCollection<ShopDiscountResponse>>(userId, cancellationToken);
        if (error is not null) return error;
        var discount = await unitOfWork.Query<ShopDiscountCode>()
            .FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (discount is null)
        {
            return ApiResponse<IReadOnlyCollection<ShopDiscountResponse>>.Failed(StatusCodes.Status404NotFound, "Discount code not found",
                [new ApiError("DiscountNotFound", "No discount code with this id", nameof(id))]);
        }

        var now = DateTime.UtcNow;
        discount.IsActive = isActive && !remove;
        discount.IsDeleted = remove;
        if (remove) discount.DateDeleted = now;
        discount.DateUpdated = now;
        discount.UpdatedBy = userId.ToString(CultureInfo.InvariantCulture);
        unitOfWork.Update(discount);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ApiResponse<IReadOnlyCollection<ShopDiscountResponse>>.Ok(await DiscountsAsync(business.Id, cancellationToken));
    }

    private async Task<IReadOnlyCollection<ShopDiscountResponse>> DiscountsAsync(long businessId, CancellationToken cancellationToken)
    {
        var codes = await unitOfWork.Query<ShopDiscountCode>()
            .AsNoTracking()
            .Where(x => x.BusinessId == businessId && !x.IsDeleted)
            .OrderByDescending(x => x.Id)
            .ToListAsync(cancellationToken);
        var used = await unitOfWork.Query<ShopOrder>()
            .Where(x => x.BusinessId == businessId && x.DiscountCodeId != null && !x.IsDeleted && CountsAsUsed.Contains(x.Status))
            .GroupBy(x => x.DiscountCodeId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count(), Amount = g.Sum(x => x.DiscountAmount) })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var now = DateTime.UtcNow;
        return codes.Select(x => new ShopDiscountResponse
        {
            Id = x.Id,
            Code = x.Code,
            Type = x.Type.ToString(),
            Value = x.Value,
            MinimumOrder = x.MinimumOrder,
            MaxUses = x.MaxUses,
            OncePerCustomer = x.OncePerCustomer,
            LastDay = x.EndsAtUtc is { } ends ? DateOnly.FromDateTime(ends + NigeriaOffset).AddDays(-1) : null,
            IsActive = x.IsActive,
            Expired = x.EndsAtUtc <= now,
            TimesUsed = used.GetValueOrDefault(x.Id)?.Count ?? 0,
            TotalDiscounted = used.GetValueOrDefault(x.Id)?.Amount ?? 0m
        }).ToList();
    }

    private static ApiResponse<IReadOnlyCollection<ShopDiscountResponse>> InvalidDiscount(string field, string message) =>
        Invalid<IReadOnlyCollection<ShopDiscountResponse>>(field, message);
}
