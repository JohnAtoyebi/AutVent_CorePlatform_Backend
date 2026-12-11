using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Services;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>What shops and traders are doing: sales, stock, AutShop setup, online orders and fees.</summary>
[Route("api/admin/business-insight")]
[Authorize(Policy = "PlatformAdminOnly")]
[RequireAdminPermission("admin.overview", "admin.workspaces", "admin.payouts")]
public sealed class AdminBusinessInsightController(IAdminBusinessInsightService insight) : ApiControllerBase
{
    [HttpGet("summary")]
    [ProducesResponseType(typeof(ApiResponse<BusinessInsightSummaryResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Summary([FromQuery] int days = 30, CancellationToken cancellationToken = default)
    {
        var response = await insight.GetSummaryAsync(days, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("businesses")]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<BusinessInsightRowResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Businesses(
        [FromQuery] int days = 30, [FromQuery] string? search = null, [FromQuery] string? sort = null,
        [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        var response = await insight.ListBusinessesAsync(days, search, sort, pageNumber, pageSize, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("orders")]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<BusinessInsightOrderResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Orders(
        [FromQuery] ShopOrderStatus? status = null, [FromQuery] long? businessId = null,
        [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        var response = await insight.ListOrdersAsync(status, businessId, pageNumber, pageSize, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
