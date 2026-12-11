using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

[Route("api/webhooks")]
[ApiController]
public sealed class WebhooksController(
    IOrgService orgService,
    IBillingService billingService,
    IReconciliationService reconciliationService,
    IJoinLinkService joinLinkService,
    IDonationLinkService donationLinkService,
    IShopService shopService,
    AutVent.CorePlatform.Api.Services.School.SchoolService schoolService,
    AutVent.CorePlatform.Api.Services.Edu.EduService eduService,
    IConfiguration configuration) : ControllerBase
{
    /// <summary>
    /// Records giving from a Paystack dedicated virtual account transfer.
    /// Protected by shared secret header (not end-user JWT).
    /// </summary>
    [AllowAnonymous]
    [HttpPost("inbound-giving")]
    public async Task<IActionResult> InboundGiving(
        [FromHeader(Name = "X-AutVent-Webhook-Secret")] string? secret,
        [FromBody] InboundGivingRequest request,
        CancellationToken cancellationToken)
    {
        if (!SecretMatches(secret))
            return Unauthorized(new { message = "Invalid webhook secret" });

        var response = await orgService.RecordInboundGivingByAccountAsync(request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>
    /// A Paystack charge.success for a plan checkout (reference AUTVENT…), forwarded by the merchant app
    /// after it checked Paystack's signature. Answers 503 when Paystack should send the event again.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("subscription-payment")]
    public async Task<IActionResult> SubscriptionPayment(
        [FromHeader(Name = "X-AutVent-Webhook-Secret")] string? secret,
        [FromBody] SubscriptionPaymentWebhookRequest request,
        CancellationToken cancellationToken)
    {
        if (!SecretMatches(secret))
            return Unauthorized(new { message = "Invalid webhook secret" });

        if (string.IsNullOrWhiteSpace(request.Reference))
            return BadRequest(new { message = "Reference is required." });

        var result = await billingService.ConfirmPaymentFromWebhookAsync(request.Reference.Trim(), cancellationToken);
        return result.Retry
            ? StatusCode(StatusCodes.Status503ServiceUnavailable, result.Response)
            : StatusCode(result.Response.StatusCode, result.Response);
    }

    /// <summary>
    /// A Paystack transfer.success / transfer.failed / transfer.reversed for one of our payouts,
    /// forwarded by the merchant app. We ask Paystack for the status rather than trusting the body.
    /// 404 means the reference isn't ours; 503 means try again later.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("payout-status")]
    public async Task<IActionResult> PayoutStatus(
        [FromHeader(Name = "X-AutVent-Webhook-Secret")] string? secret,
        [FromBody] PayoutWebhookRequest request,
        CancellationToken cancellationToken)
    {
        if (!SecretMatches(secret))
            return Unauthorized(new { message = "Invalid webhook secret" });

        // Edu withdrawals (avedu_wd_…) are sent by Paystack transfer too.
        if (request.Reference?.StartsWith(AutVent.CorePlatform.Api.Services.Edu.EduService.WithdrawalReferencePrefix, StringComparison.Ordinal) == true)
        {
            var edu = await eduService.RefreshWithdrawalAsync(request.Reference, cancellationToken);
            return StatusCode(edu.StatusCode, edu);
        }

        var response = await reconciliationService.SyncPayoutFromWebhookAsync(request.Reference, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>
    /// A Paystack charge.success for a join-link fee (reference avjoin_…), forwarded by the merchant app.
    /// We verify with Paystack ourselves. 404: not ours. 503: try again later.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("join-payment")]
    public async Task<IActionResult> JoinPayment(
        [FromHeader(Name = "X-AutVent-Webhook-Secret")] string? secret,
        [FromBody] JoinPaymentWebhookRequest request,
        CancellationToken cancellationToken)
    {
        if (!SecretMatches(secret))
            return Unauthorized(new { message = "Invalid webhook secret" });

        // Donation-link gifts (avdon_…) arrive here too when the merchant app forwards every charge.
        if (request.Reference?.StartsWith(DonationLinkService.ReferencePrefix, StringComparison.Ordinal) == true)
        {
            var (donation, donationRetry) = await donationLinkService.ConfirmPaymentAsync(request.Reference, cancellationToken);
            return donationRetry
                ? StatusCode(StatusCodes.Status503ServiceUnavailable, donation)
                : StatusCode(donation.StatusCode, donation);
        }

        var (response, retry) = await joinLinkService.ConfirmPaymentAsync(request.Reference, cancellationToken);
        return retry
            ? StatusCode(StatusCodes.Status503ServiceUnavailable, response)
            : StatusCode(response.StatusCode, response);
    }

    /// <summary>A Paystack charge.success for a donation link (reference avdon_…). Verified with Paystack.</summary>
    [AllowAnonymous]
    [HttpPost("donation-payment")]
    public async Task<IActionResult> DonationPayment(
        [FromHeader(Name = "X-AutVent-Webhook-Secret")] string? secret,
        [FromBody] JoinPaymentWebhookRequest request,
        CancellationToken cancellationToken)
    {
        if (!SecretMatches(secret))
            return Unauthorized(new { message = "Invalid webhook secret" });

        var (response, retry) = await donationLinkService.ConfirmPaymentAsync(request.Reference, cancellationToken);
        return retry
            ? StatusCode(StatusCodes.Status503ServiceUnavailable, response)
            : StatusCode(response.StatusCode, response);
    }

    /// <summary>
    /// A Paystack charge.success for an AutShop order (reference avshop_…), forwarded by the merchant app.
    /// Verified with Paystack, then recorded as a sale once. 404: not ours. 503: try again later.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("shop-payment")]
    public async Task<IActionResult> ShopPayment(
        [FromHeader(Name = "X-AutVent-Webhook-Secret")] string? secret,
        [FromBody] JoinPaymentWebhookRequest request,
        CancellationToken cancellationToken)
    {
        if (!SecretMatches(secret))
            return Unauthorized(new { message = "Invalid webhook secret" });

        var (response, retry) = await shopService.ConfirmPaymentAsync(request.Reference, cancellationToken);
        return retry
            ? StatusCode(StatusCodes.Status503ServiceUnavailable, response)
            : StatusCode(response.StatusCode, response);
    }

    /// <summary>Paystack charge.success for an online school-fee payment (avsch_…), forwarded by the frontend.</summary>
    [HttpPost("school-payment")]
    public async Task<IActionResult> SchoolPayment(
        [FromHeader(Name = "X-AutVent-Webhook-Secret")] string? secret,
        [FromBody] JoinPaymentWebhookRequest request,
        CancellationToken cancellationToken)
    {
        if (!SecretMatches(secret))
            return Unauthorized(new { message = "Invalid webhook secret" });

        var (response, retry) = await schoolService.ConfirmFeePaymentAsync(request.Reference, cancellationToken);
        return retry
            ? StatusCode(StatusCodes.Status503ServiceUnavailable, response)
            : StatusCode(response.StatusCode, response);
    }

    /// <summary>Paystack charge.success for an AutVent Edu plan (avedu_…), forwarded by the frontend.</summary>
    [HttpPost("edu-payment")]
    public async Task<IActionResult> EduPayment(
        [FromHeader(Name = "X-AutVent-Webhook-Secret")] string? secret,
        [FromBody] JoinPaymentWebhookRequest request,
        CancellationToken cancellationToken)
    {
        if (!SecretMatches(secret))
            return Unauthorized(new { message = "Invalid webhook secret" });

        var (response, retry) = await eduService.ConfirmPaymentAsync(request.Reference, cancellationToken);
        return retry
            ? StatusCode(StatusCodes.Status503ServiceUnavailable, response)
            : StatusCode(response.StatusCode, response);
    }

    private bool SecretMatches(string? secret)
    {
        var expected = configuration["Webhook:SharedSecret"]
            ?? configuration["ORG_WEBHOOK_SECRET"]
            ?? Environment.GetEnvironmentVariable("ORG_WEBHOOK_SECRET");

        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(secret))
            return false;

        // Constant-time compare so the secret can't be guessed from response timing.
        var a = System.Text.Encoding.UTF8.GetBytes(secret);
        var b = System.Text.Encoding.UTF8.GetBytes(expected);
        return a.Length == b.Length && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(a, b);
    }
}

public sealed class SubscriptionPaymentWebhookRequest
{
    public string Reference { get; set; } = string.Empty;
}
