using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>AutVent's side of the chat with workspace owners. Needs the Support section.</summary>
[Route("api/admin/support-chat")]
[Authorize(Policy = "PlatformAdminOnly")]
[RequireAdminPermission("admin.support")]
public sealed class AdminSupportChatController(ISupportChatService chat) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<SupportConversationSummaryResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Inbox([FromQuery] bool unreadOnly, [FromQuery] string? search, CancellationToken cancellationToken)
    {
        var response = await chat.GetInboxAsync(unreadOnly, search, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("{businessId:long}")]
    [ProducesResponseType(typeof(ApiResponse<SupportThreadResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Thread(long businessId, CancellationToken cancellationToken)
    {
        var response = await chat.GetAdminThreadAsync(businessId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("{businessId:long}/messages")]
    [ProducesResponseType(typeof(ApiResponse<SupportMessageResponse>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Send(long businessId, [FromBody] SendSupportMessageRequest request, CancellationToken cancellationToken)
    {
        var response = await chat.AdminSendAsync(CurrentUserId, businessId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("{businessId:long}/read")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Read(long businessId, CancellationToken cancellationToken)
    {
        var response = await chat.AdminReadAsync(businessId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
