using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>What is happening on the platform: emails sent and scheduled, new accounts, the audit trail.</summary>
[Route("api/admin/activity")]
[Authorize(Policy = "PlatformAdminOnly")]
[RequireAdminPermission("admin.overview", "admin.support", "admin.users")]
public sealed class AdminActivityController(IAdminActivityService activityService) : ApiControllerBase
{
    [HttpGet("summary")]
    [ProducesResponseType(typeof(ApiResponse<ActivitySummaryResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSummary(CancellationToken cancellationToken)
    {
        var response = await activityService.GetSummaryAsync(cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("emails")]
    [ProducesResponseType(typeof(ApiResponse<EmailDeliveryPageResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetEmails([FromQuery] EmailDeliveryQuery query, CancellationToken cancellationToken)
    {
        var response = await activityService.GetEmailsAsync(query, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("emails/scheduled")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyCollection<ScheduledEmailResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetScheduledEmails([FromQuery] int days = 30, CancellationToken cancellationToken = default)
    {
        var response = await activityService.GetScheduledEmailsAsync(days, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("accounts")]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<NewAccountResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAccounts([FromQuery] NewAccountQuery query, CancellationToken cancellationToken)
    {
        var response = await activityService.GetAccountsAsync(query, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("feed")]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<ActivityEventResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetFeed([FromQuery] ActivityFeedQuery query, CancellationToken cancellationToken)
    {
        var response = await activityService.GetFeedAsync(query, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
