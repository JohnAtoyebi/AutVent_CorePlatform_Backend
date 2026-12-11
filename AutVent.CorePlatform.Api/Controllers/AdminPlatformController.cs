using System.Text.Json.Nodes;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>
/// The admin portal's product registry and platform preferences, saved as the portal sends them.
/// Any operator can read them (they drive the console); changing them needs admin.product.
/// </summary>
[Route("api/admin/platform")]
[Authorize(Policy = "PlatformAdminOnly")]
public sealed class AdminPlatformController(IPlatformSettingsService platformSettings) : ApiControllerBase
{
    [HttpGet("settings/{key}")]
    [ProducesResponseType(typeof(ApiResponse<JsonNode>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(string key, CancellationToken cancellationToken)
    {
        if (!PlatformSettingsService.AllowedKeys.Contains(key)) return UnknownKey();
        var value = await platformSettings.GetRawAsync(key, cancellationToken);
        return Ok(ApiResponse<JsonNode?>.Ok(value));
    }

    [HttpPut("settings/{key}")]
    [RequireAdminPermission("admin.product")]
    [ProducesResponseType(typeof(ApiResponse<PlatformConfigResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Save(string key, [FromBody] JsonObject value, CancellationToken cancellationToken)
    {
        if (!PlatformSettingsService.AllowedKeys.Contains(key)) return UnknownKey();
        await platformSettings.SaveRawAsync(key, value, CurrentUserId, cancellationToken);
        var config = await platformSettings.GetConfigAsync(cancellationToken);
        return Ok(ApiResponse<PlatformConfigResponse>.Ok(PlatformConfigResponse.From(config), "Saved"));
    }

    private ObjectResult UnknownKey() =>
        StatusCode(StatusCodes.Status404NotFound, ApiResponse<object>.Failed(StatusCodes.Status404NotFound, "Unknown setting"));
}
