using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>Subscription payments from every workspace. Money, so it needs admin.payouts.</summary>
[Route("api/admin/billing")]
[Authorize(Policy = "PlatformAdminOnly")]
[RequireAdminPermission("admin.payouts")]
public sealed class AdminBillingController(IAdminBillingService adminBillingService) : ApiControllerBase
{
    [HttpGet("payments")]
    [ProducesResponseType(typeof(ApiResponse<SubscriptionPaymentListResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPayments([FromQuery] SubscriptionPaymentQuery query, CancellationToken cancellationToken)
    {
        var response = await adminBillingService.GetPaymentsAsync(query, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
