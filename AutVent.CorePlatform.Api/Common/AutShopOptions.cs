namespace AutVent.CorePlatform.Api.Common;

/// <summary>
/// AutShop settings (section "AutShop"). AutVent's fee per order is
/// min(FeeCapNaira, FeeFlatNaira + Total × FeePercent / 100), taken by Paystack as the transaction charge;
/// the rest settles straight to the business's subaccount. AutVent never holds shop money.
/// </summary>
public sealed class AutShopOptions
{
    public const string SectionName = "AutShop";

    public decimal FeePercent { get; init; } = 1.0m;
    public decimal FeeFlatNaira { get; init; }
    /// <summary>0 means no cap.</summary>
    public decimal FeeCapNaira { get; init; } = 1000m;
    /// <summary>Who pays Paystack's own fee: "subaccount" (the business) or "account" (AutVent).</summary>
    public string PaystackFeeBearer { get; init; } = "subaccount";
    /// <summary>
    /// Base URL customers see, e.g. https://shop.autvent.com. Paystack returns them to
    /// {PublicBaseUrl}/{slug}/order/{reference}. Empty means {App:FrontendBaseUrl}/shop.
    /// </summary>
    public string PublicBaseUrl { get; init; } = string.Empty;
}
