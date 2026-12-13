using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>
/// The workspace's Paystack payments and payouts (under /api/org, so the role needs one of the money modules).
/// </summary>
[Route("api/org/transactions")]
[Authorize]
public sealed class OrgTransactionsController(IOrgTransactionService transactions) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<OrgTransactionsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromQuery] OrgTransactionQuery query, CancellationToken cancellationToken)
    {
        var response = await transactions.GetAsync(CurrentUserId, query, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Ask AutVent to pay some of the balance to one of the workspace's bank accounts. An admin approves it first.</summary>
    [HttpPost("withdrawals")]
    [ProducesResponseType(typeof(ApiResponse<WorkspaceWithdrawalResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RequestWithdrawal([FromBody] RequestWithdrawalRequest request, CancellationToken cancellationToken)
    {
        var response = await transactions.RequestWithdrawalAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
