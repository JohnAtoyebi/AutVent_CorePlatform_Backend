using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>
/// Restricting single people in a workspace, and reading a workspace's restriction. Suspending or
/// locking a whole workspace stays on the existing deactivate and access endpoints.
/// </summary>
[Route("api/admin/business/{businessId:long}")]
[Authorize(Policy = "PlatformAdminOnly")]
public sealed class AdminRestrictionController(IRestrictionService restrictions) : ApiControllerBase
{
    [HttpGet("restriction")]
    [RequireAdminPermission("admin.workspaces", "admin.support")]
    [ProducesResponseType(typeof(ApiResponse<AdminWorkspaceRestrictionResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetWorkspace(long businessId, CancellationToken cancellationToken)
    {
        var response = await restrictions.GetWorkspaceAsync(businessId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("staff/restrictions")]
    [RequireAdminPermission("admin.workspaces.manage")]
    [ProducesResponseType(typeof(ApiResponse<int>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RestrictStaff(long businessId, [FromBody] RestrictStaffRequest request, CancellationToken cancellationToken)
    {
        var response = await restrictions.RestrictStaffAsync(businessId, request, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("staff/{staffId:long}/restriction")]
    [RequireAdminPermission("admin.workspaces.manage")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    public async Task<IActionResult> LiftStaff(long businessId, long staffId, CancellationToken cancellationToken)
    {
        var response = await restrictions.LiftStaffAsync(businessId, staffId, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
