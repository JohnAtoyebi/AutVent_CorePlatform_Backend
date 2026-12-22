using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Services;
using AutVent.CorePlatform.Api.Services.Edu;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>Inflows into workspace virtual accounts and payouts to their banks. Needs admin.payouts.</summary>
[Route("api/admin/reconciliation")]
[Authorize(Policy = "PlatformAdminOnly")]
[RequireAdminPermission("admin.payouts")]
public sealed class AdminReconciliationController(IReconciliationService reconciliationService, AdminEduService eduAdmin) : ApiControllerBase
{
    /// <summary>
    /// AutVent Edu money that never went through Paystack, so isn't among the inflows: payments an admin recorded
    /// (bank transfer, cash, POS) and grants, voided ones included, with their totals.
    /// </summary>
    [HttpGet("edu-offline")]
    public async Task<IActionResult> GetEduOffline([FromQuery] EduPaymentQuery query, CancellationToken cancellationToken)
    {
        var response = await eduAdmin.PaymentsAsync(new EduPaymentQuery
        {
            Source = string.Equals(query.Source, "recorded", StringComparison.OrdinalIgnoreCase) || string.Equals(query.Source, "grant", StringComparison.OrdinalIgnoreCase) ? query.Source : "offline",
            Status = query.Status, Search = query.Search, From = query.From, To = query.To, Page = query.Page, PageSize = query.PageSize,
        }, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("inflows")]
    [ProducesResponseType(typeof(ApiResponse<InboundTransferListResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetInflows([FromQuery] InboundTransferQuery query, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.GetInflowsAsync(query, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("inflows/{id:long}/assign")]
    [ProducesResponseType(typeof(ApiResponse<InboundTransferResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AssignInflow(long id, [FromBody] AssignInboundTransferRequest request, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.AssignInflowAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("inflows/{id:long}/ignore")]
    [ProducesResponseType(typeof(ApiResponse<InboundTransferResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> IgnoreInflow(long id, [FromBody] IgnoreInboundTransferRequest request, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.IgnoreInflowAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Record a Paystack payment that never reached reconciliation, by its reference.</summary>
    [HttpPost("inflows/record")]
    [ProducesResponseType(typeof(ApiResponse<InboundTransferResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RecordPayment([FromBody] RecordPaystackPaymentRequest request, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.RecordPaymentAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("balances")]
    [ProducesResponseType(typeof(ApiResponse<WorkspaceBalanceListResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetBalances([FromQuery] string? search, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.GetBalancesAsync(search, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>What a workspace withdrawal costs and the smallest one allowed.</summary>
    [HttpGet("withdrawal-settings")]
    [ProducesResponseType(typeof(ApiResponse<WithdrawalSettingsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetWithdrawalSettings(CancellationToken cancellationToken)
    {
        var settings = await reconciliationService.GetWithdrawalSettingsAsync(cancellationToken);
        return Ok(ApiResponse<WithdrawalSettingsResponse>.Ok(settings));
    }

    [HttpPut("withdrawal-settings")]
    [ProducesResponseType(typeof(ApiResponse<WithdrawalSettingsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveWithdrawalSettings([FromBody] SaveWithdrawalSettingsRequest request, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.SaveWithdrawalSettingsAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("payouts")]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<PayoutResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPayouts([FromQuery] PayoutQuery query, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.GetPayoutsAsync(query, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("banks")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyCollection<BankOptionResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetBanks(CancellationToken cancellationToken)
    {
        var response = await reconciliationService.GetBanksAsync(cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("payouts/resolve-account")]
    [ProducesResponseType(typeof(ApiResponse<ResolvedPayoutAccountResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ResolveAccount([FromBody] ResolvePayoutAccountRequest request, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.ResolvePayoutAccountAsync(request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("payouts")]
    [ProducesResponseType(typeof(ApiResponse<PayoutResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreatePayout([FromBody] CreatePayoutRequest request, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.CreatePayoutAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Call off a payout Paystack never sent and give the money back to the workspace's balance.</summary>
    [HttpPost("payouts/{id:long}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<PayoutResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelPayout(long id, [FromBody] CancelPayoutRequest request, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.CancelPayoutAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("payouts/{id:long}/resend-otp")]
    [ProducesResponseType(typeof(ApiResponse<PayoutResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ResendPayoutOtp(long id, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.ResendPayoutOtpAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("payouts/{id:long}/finalize")]
    [ProducesResponseType(typeof(ApiResponse<PayoutResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> FinalizePayout(long id, [FromBody] FinalizePayoutRequest request, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.FinalizePayoutAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Approve a workspace's withdrawal request and send it (the amount less the fee).</summary>
    [HttpPost("payouts/{id:long}/approve")]
    [ProducesResponseType(typeof(ApiResponse<PayoutResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ApproveWithdrawal(long id, [FromBody] ApproveWithdrawalRequest request, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.ApproveWithdrawalAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Turn a workspace's withdrawal request down, with a reason the workspace sees.</summary>
    [HttpPost("payouts/{id:long}/reject")]
    [ProducesResponseType(typeof(ApiResponse<PayoutResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RejectWithdrawal(long id, [FromBody] RejectWithdrawalRequest request, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.RejectWithdrawalAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("payouts/{id:long}/refresh")]
    [ProducesResponseType(typeof(ApiResponse<PayoutResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RefreshPayout(long id, CancellationToken cancellationToken)
    {
        var response = await reconciliationService.RefreshPayoutAsync(id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
