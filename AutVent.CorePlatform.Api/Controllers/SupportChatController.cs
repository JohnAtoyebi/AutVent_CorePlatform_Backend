using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>The workspace owner's side of the chat with AutVent. Works while the workspace is suspended.</summary>
[Route("api/support-chat")]
[Authorize]
public sealed class SupportChatController(ISupportChatService chat) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<SupportThreadResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var response = await chat.GetOwnerThreadAsync(CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("messages")]
    [ProducesResponseType(typeof(ApiResponse<SupportMessageResponse>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Send([FromBody] SendSupportMessageRequest request, CancellationToken cancellationToken)
    {
        var response = await chat.OwnerSendAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("read")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Read(CancellationToken cancellationToken)
    {
        var response = await chat.OwnerReadAsync(CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
