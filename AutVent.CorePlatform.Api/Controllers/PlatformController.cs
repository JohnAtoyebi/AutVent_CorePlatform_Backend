using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>Product settings the apps follow. Public: signup needs them before anyone signs in.</summary>
[Route("api/platform")]
[AllowAnonymous]
public sealed class PlatformController(IPlatformSettingsService platformSettings) : ApiControllerBase
{
    [HttpGet("config")]
    [ProducesResponseType(typeof(ApiResponse<PlatformConfigResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetConfig(CancellationToken cancellationToken)
    {
        var config = await platformSettings.GetConfigAsync(cancellationToken);
        return Ok(ApiResponse<PlatformConfigResponse>.Ok(PlatformConfigResponse.From(config)));
    }
}
