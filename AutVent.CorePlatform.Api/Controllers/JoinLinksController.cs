using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>Workspace join links: the owner's list, plus the public join form and payment return.</summary>
[Route("api/join-links")]
[Authorize]
public class JoinLinksController(IJoinLinkService joinLinks) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyCollection<JoinLinkResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var response = await joinLinks.ListAsync(CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<JoinLinkResponse>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] SaveJoinLinkRequest request, CancellationToken cancellationToken)
    {
        var response = await joinLinks.CreateAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<JoinLinkResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(long id, [FromBody] SaveJoinLinkRequest request, CancellationToken cancellationToken)
    {
        var response = await joinLinks.UpdateAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Turns the link off. People already invited can still finish.</summary>
    [HttpDelete("{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Disable(long id, CancellationToken cancellationToken)
    {
        var response = await joinLinks.DisableAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("{id:long}/requests")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyCollection<JoinRequestResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Requests(long id, CancellationToken cancellationToken)
    {
        var response = await joinLinks.ListRequestsAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [AllowAnonymous]
    [HttpGet("public/{token}")]
    [ProducesResponseType(typeof(ApiResponse<PublicJoinLinkResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPublic(string token, CancellationToken cancellationToken)
    {
        var response = await joinLinks.GetPublicAsync(token, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [HttpPost("public/{token}")]
    [ProducesResponseType(typeof(ApiResponse<JoinWithLinkResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Join(string token, [FromBody] JoinWithLinkRequest request, CancellationToken cancellationToken)
    {
        var response = await joinLinks.JoinAsync(token, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Where the payer lands back from Paystack: checks the payment and finishes it if it went through.</summary>
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [HttpGet("payment/{reference}")]
    [ProducesResponseType(typeof(ApiResponse<JoinPaymentStatusResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PaymentStatus(string reference, CancellationToken cancellationToken)
    {
        var (response, _) = await joinLinks.ConfirmPaymentAsync(reference, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
