using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>The organization's donation links (under /api/org, so the Donations module must be on).</summary>
[Route("api/org/donation-links")]
[Authorize]
public sealed class DonationLinksController(IDonationLinkService donationLinks) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyCollection<DonationLinkResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] OrgLedgerEntryType? type, CancellationToken cancellationToken)
    {
        var response = await donationLinks.ListAsync(CurrentUserId, type, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<DonationLinkResponse>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] SaveDonationLinkRequest request, CancellationToken cancellationToken)
    {
        var response = await donationLinks.CreateAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<DonationLinkResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(long id, [FromBody] SaveDonationLinkRequest request, CancellationToken cancellationToken)
    {
        var response = await donationLinks.UpdateAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("{id:long}/turn-on")]
    public async Task<IActionResult> TurnOn(long id, CancellationToken cancellationToken)
    {
        var response = await donationLinks.SetActiveAsync(CurrentUserId, id, true, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("{id:long}/turn-off")]
    public async Task<IActionResult> TurnOff(long id, CancellationToken cancellationToken)
    {
        var response = await donationLinks.SetActiveAsync(CurrentUserId, id, false, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("{id:long}/donations")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyCollection<DonationResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Donations(long id, CancellationToken cancellationToken)
    {
        var response = await donationLinks.ListDonationsAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}

/// <summary>The public donation page: no sign-in.</summary>
[Route("api/donate")]
[AllowAnonymous]
public sealed class DonateController(IDonationLinkService donationLinks) : ControllerBase
{
    [HttpGet("{token}")]
    [ProducesResponseType(typeof(ApiResponse<PublicDonationLinkResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(string token, [FromQuery] string? due, CancellationToken cancellationToken)
    {
        var response = await donationLinks.GetPublicAsync(token, due, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("{token}")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(ApiResponse<DonateResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Donate(string token, [FromBody] DonateRequest request, CancellationToken cancellationToken)
    {
        var response = await donationLinks.DonateAsync(token, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Where the donor lands back from Paystack: checks the payment and records it if it went through.</summary>
    [HttpGet("payment/{reference}")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(ApiResponse<DonationPaymentStatusResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PaymentStatus(string reference, CancellationToken cancellationToken)
    {
        var (response, _) = await donationLinks.ConfirmPaymentAsync(reference, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
