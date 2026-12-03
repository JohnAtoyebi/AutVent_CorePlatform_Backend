using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

[Route("api/webhooks")]
[ApiController]
public sealed class WebhooksController(
    IOrgService orgService,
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
        var expected = configuration["Webhook:SharedSecret"]
            ?? configuration["ORG_WEBHOOK_SECRET"]
            ?? Environment.GetEnvironmentVariable("ORG_WEBHOOK_SECRET");

        if (string.IsNullOrWhiteSpace(expected) ||
            string.IsNullOrWhiteSpace(secret) ||
            !string.Equals(secret, expected, StringComparison.Ordinal))
        {
            return Unauthorized(new { message = "Invalid webhook secret" });
        }

        var response = await orgService.RecordInboundGivingByAccountAsync(request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
