using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

[Authorize]
[Route("api/billing")]
public sealed class BillingController(IBillingService billingService) : ApiControllerBase
{
    [HttpPost("transactions")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(
        [FromBody] CreateBillingTransactionRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await billingService.CreateAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>Owner redeems a coupon code for extra free-trial days.</summary>
    [HttpPost("coupons/redeem")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RedeemCoupon(
        [FromBody] RedeemTrialCouponRequest request,
        [FromServices] ISubscriptionExtensionService extensions,
        CancellationToken cancellationToken = default)
    {
        var result = await extensions.RedeemCouponAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut("transactions/verify")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Verify(
        [FromBody] VerifyBillingTransactionRequest request,
        CancellationToken cancellationToken = default)
    {
        // Merchants can't mark their own payments as paid: Paystack is asked first.
        var result = await billingService.ConfirmPaymentAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("transactions/{id:long}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(
        long id,
        CancellationToken cancellationToken = default)
    {
        var result = await billingService.GetByIdAsync(id, cancellationToken);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("transactions")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll(
        [FromQuery] PagedQueryRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await billingService.GetAllAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("businesses/{businessId:long}/subscriptions")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetBusinessSubscriptions(
        long businessId,
        [FromQuery] PagedQueryRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await billingService.GetSubscriptionsByBusinessIdAsync(businessId, CurrentUserId, request, cancellationToken);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("businesses/{businessId:long}/subscriptions/active")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetActiveBusinessSubscription(
        long businessId,
        CancellationToken cancellationToken = default)
    {
        var result = await billingService.GetActiveSubscriptionByBusinessIdAsync(businessId, CurrentUserId, cancellationToken);
        return StatusCode(result.StatusCode, result);
    }
}
