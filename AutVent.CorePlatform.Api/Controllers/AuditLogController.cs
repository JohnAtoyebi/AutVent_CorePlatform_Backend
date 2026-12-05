using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

[Route("api/[controller]")]
[Authorize]
public class AuditLogController(
    IAuditLogService auditLogService,
    IPermissionAccessService permissionAccess,
    IAccessContext accessContext) : ApiControllerBase
{
    /// <summary>Reading a workspace's audit trail: its owner, or staff whose role can open settings.</summary>
    public const string ViewPermission = "settings.access";

    /// <summary>
    /// Returns a paged audit trail scoped to a business.
    /// Supports optional filters: action, entityType, from, to (via Filters dictionary).
    /// </summary>
    [HttpGet("business/{businessId:long}")]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<AuditLogResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<AuditLogResponse>>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetByBusiness(
        long businessId,
        [FromQuery] PagedQueryRequest request,
        CancellationToken cancellationToken)
    {
        // Without this, anyone signed in could read any workspace's trail by changing the id.
        if (!accessContext.IsPlatformAdmin &&
            !await permissionAccess.HasPermissionAsync(CurrentUserId, businessId, ViewPermission, cancellationToken))
        {
            return Denied();
        }

        var response = await auditLogService.GetAsync(businessId, null, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>
    /// Returns a paged audit trail for the currently authenticated user.
    /// </summary>
    [HttpGet("me")]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<AuditLogResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMine(
        [FromQuery] PagedQueryRequest request,
        CancellationToken cancellationToken)
    {
        var response = await auditLogService.GetAsync(null, CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>
    /// Returns a paged audit trail for a specific user: your own, or anyone's for AutVent admins.
    /// </summary>
    [HttpGet("user/{userId:long}")]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<AuditLogResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<AuditLogResponse>>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetByUser(
        long userId,
        [FromQuery] PagedQueryRequest request,
        CancellationToken cancellationToken)
    {
        if (!accessContext.IsPlatformAdmin && userId != CurrentUserId) return Denied();

        var response = await auditLogService.GetAsync(null, userId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    private ObjectResult Denied()
    {
        var denied = ApiResponse<PagedResponse<AuditLogResponse>>.Failed(
            StatusCodes.Status403Forbidden,
            "Permission denied",
            [new ApiError("PermissionDenied", $"Missing permission: {ViewPermission}", "permission")]);
        return StatusCode(denied.StatusCode, denied);
    }
}
