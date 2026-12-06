using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>What AutVent has restricted for the signed-in person. Works while they are restricted.</summary>
[Route("api/user/me/restriction")]
[Authorize]
public sealed class MyRestrictionController(IRestrictionService restrictions) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<MyRestrictionResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var response = await restrictions.GetMineAsync(CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
