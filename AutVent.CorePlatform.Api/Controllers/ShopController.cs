using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>AutShop's public side: a business's shop, its products, checkout and order status. No sign-in.</summary>
[Route("api/shop")]
[AllowAnonymous]
[ApiController]
public sealed class ShopController(IShopService shop) : ControllerBase
{
    [HttpGet("{slug}")]
    [ProducesResponseType(typeof(ApiResponse<PublicShopResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(string slug, CancellationToken cancellationToken)
    {
        var response = await shop.GetPublicShopAsync(slug, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("{slug}/products")]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<PublicShopProductResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Products(string slug, [FromQuery] string? search, [FromQuery] long? categoryId, [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 24, CancellationToken cancellationToken = default)
    {
        var response = await shop.ListPublicProductsAsync(slug, search, categoryId, pageNumber, pageSize, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("{slug}/products/{productId:long}")]
    [ProducesResponseType(typeof(ApiResponse<PublicShopProductResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Product(string slug, long productId, CancellationToken cancellationToken)
    {
        var response = await shop.GetPublicProductAsync(slug, productId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("{slug}/checkout")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(ApiResponse<ShopCheckoutResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Checkout(string slug, [FromBody] ShopCheckoutRequest request, CancellationToken cancellationToken)
    {
        var response = await shop.CheckoutAsync(slug, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("{slug}/quote")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(ApiResponse<ShopQuoteResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Quote(string slug, [FromBody] ShopQuoteRequest request, CancellationToken cancellationToken)
    {
        var response = await shop.QuoteAsync(slug, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Where the customer lands back from Paystack: checks the payment and records it if it went through.</summary>
    [HttpGet("order/{reference}")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(ApiResponse<PublicShopOrderResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Order(string reference, CancellationToken cancellationToken)
    {
        var (response, _) = await shop.ConfirmPaymentAsync(reference, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}

/// <summary>The owner's AutShop setup and orders.</summary>
[Route("api/shop-settings")]
[Authorize]
public sealed class ShopSettingsController(IShopService shop) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<ShopSettingsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var response = await shop.GetSettingsAsync(CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut]
    [ProducesResponseType(typeof(ApiResponse<ShopSettingsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Save([FromBody] SaveShopSettingsRequest request, CancellationToken cancellationToken)
    {
        var response = await shop.SaveSettingsAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("slug-check")]
    [ProducesResponseType(typeof(ApiResponse<ShopSlugCheckResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SlugCheck([FromQuery] string slug, CancellationToken cancellationToken)
    {
        var response = await shop.CheckSlugAsync(CurrentUserId, slug, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("banks")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyCollection<ShopBankOption>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Banks(CancellationToken cancellationToken)
    {
        var response = await shop.ListBanksAsync(CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("resolve-account")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(ApiResponse<ResolvedShopBankResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ResolveAccount([FromBody] ResolveShopBankRequest request, CancellationToken cancellationToken)
    {
        var response = await shop.ResolveBankAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("bank")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(ApiResponse<ShopSettingsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveBank([FromBody] SaveShopBankRequest request, CancellationToken cancellationToken)
    {
        var response = await shop.SaveBankAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("delivery")]
    [ProducesResponseType(typeof(ApiResponse<ShopSettingsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveDelivery([FromBody] SaveShopDeliveryRequest request, CancellationToken cancellationToken)
    {
        var response = await shop.SaveDeliveryAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("discounts")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyCollection<ShopDiscountResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Discounts(CancellationToken cancellationToken)
    {
        var response = await shop.ListDiscountsAsync(CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("discounts")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyCollection<ShopDiscountResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateDiscount([FromBody] CreateShopDiscountRequest request, CancellationToken cancellationToken)
    {
        var response = await shop.CreateDiscountAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPatch("discounts/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyCollection<ShopDiscountResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateDiscount(long id, [FromBody] UpdateShopDiscountRequest request, CancellationToken cancellationToken)
    {
        var response = await shop.ChangeDiscountAsync(CurrentUserId, id, request.IsActive, remove: false, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("discounts/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyCollection<ShopDiscountResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RemoveDiscount(long id, CancellationToken cancellationToken)
    {
        var response = await shop.ChangeDiscountAsync(CurrentUserId, id, isActive: false, remove: true, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("orders")]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<ShopOrderResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Orders([FromQuery] ShopOrderStatus? status, [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        var response = await shop.ListOrdersAsync(CurrentUserId, status, pageNumber, pageSize, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("orders/{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<ShopOrderResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Order(long id, CancellationToken cancellationToken)
    {
        var response = await shop.GetOrderAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPatch("orders/{id:long}/status")]
    [ProducesResponseType(typeof(ApiResponse<ShopOrderResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateStatus(long id, [FromBody] UpdateShopOrderStatusRequest request, CancellationToken cancellationToken)
    {
        var response = await shop.UpdateOrderStatusAsync(CurrentUserId, id, request.Status, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
