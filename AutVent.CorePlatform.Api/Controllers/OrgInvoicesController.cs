using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>
/// Invoices for the signed-in user's organization (e.g. a company billing its clients).
/// Same request and response shapes as the store invoice routes, scoped to the business.
/// </summary>
[Route("api/org/invoices")]
[Authorize]
public sealed class OrgInvoicesController(IOrgInvoiceService invoices) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<InvoiceResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] PagedQueryRequest request, CancellationToken cancellationToken)
    {
        var response = await invoices.ListAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("{invoiceId:long}")]
    [ProducesResponseType(typeof(ApiResponse<InvoiceResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(long invoiceId, CancellationToken cancellationToken)
    {
        var response = await invoices.GetAsync(CurrentUserId, invoiceId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost]
    [Consumes("multipart/form-data", "application/json")]
    [ProducesResponseType(typeof(ApiResponse<InvoiceResponse>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromForm] CreateInvoiceRequest request, CancellationToken cancellationToken)
    {
        var response = await invoices.CreateAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("{invoiceId:long}")]
    [ProducesResponseType(typeof(ApiResponse<InvoiceResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(long invoiceId, [FromBody] UpdateInvoiceRequest request, CancellationToken cancellationToken)
    {
        var response = await invoices.UpdateAsync(CurrentUserId, invoiceId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPatch("{invoiceId:long}/send")]
    [Consumes("multipart/form-data", "application/json")]
    [ProducesResponseType(typeof(ApiResponse<InvoiceResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> MarkAsSent(long invoiceId, [FromForm] MarkInvoiceAsSentRequest request, CancellationToken cancellationToken)
    {
        var response = await invoices.MarkAsSentAsync(CurrentUserId, invoiceId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPatch("{invoiceId:long}/payment")]
    [ProducesResponseType(typeof(ApiResponse<InvoiceResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RecordPayment(long invoiceId, [FromBody] RecordInvoicePaymentRequest request, CancellationToken cancellationToken)
    {
        var response = await invoices.RecordPaymentAsync(CurrentUserId, invoiceId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPatch("{invoiceId:long}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<InvoiceResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(long invoiceId, CancellationToken cancellationToken)
    {
        var response = await invoices.CancelAsync(CurrentUserId, invoiceId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("{invoiceId:long}")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete(long invoiceId, CancellationToken cancellationToken)
    {
        var response = await invoices.DeleteAsync(CurrentUserId, invoiceId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
