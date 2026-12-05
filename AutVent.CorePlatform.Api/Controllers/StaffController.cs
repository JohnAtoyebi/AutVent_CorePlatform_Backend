using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

[Route("api/[controller]")]
[Authorize]
public class StaffController(IStaffService staffService) : ApiControllerBase
{
    [AllowAnonymous]
    [HttpGet("invites/{token}")]
    [ProducesResponseType(typeof(ApiResponse<StaffInviteDetailsResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<StaffInviteDetailsResponse>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetInvite(string token, CancellationToken cancellationToken)
    {
        var response = await staffService.GetInviteByTokenAsync(token, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [AllowAnonymous]
    [HttpPost("invites/{token}/accept")]
    [ProducesResponseType(typeof(ApiResponse<VerifyOtpResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<VerifyOtpResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<VerifyOtpResponse>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AcceptInvite(string token, [FromBody] AcceptStaffInviteRequest request, CancellationToken cancellationToken)
    {
        var response = await staffService.AcceptInviteAsync(token, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<StaffResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<StaffResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<StaffResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<StaffResponse>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] CreateStaffRequest request, CancellationToken cancellationToken)
    {
        var response = await staffService.CreateAsync(request, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("{id:long}/resend-invite")]
    [ProducesResponseType(typeof(ApiResponse<StaffInviteDetailsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ResendInvite(long id, CancellationToken cancellationToken)
    {
        var response = await staffService.ResendInviteAsync(id, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<StaffResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<StaffResponse>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(long id, CancellationToken cancellationToken)
    {
        var response = await staffService.GetByIdAsync(id, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResponse<StaffResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll([FromQuery] PagedQueryRequest request, CancellationToken cancellationToken)
    {
        var response = await staffService.GetAllAsync(request, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<StaffResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<StaffResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<StaffResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<StaffResponse>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(long id, [FromBody] UpdateStaffRequest request, CancellationToken cancellationToken)
    {
        var response = await staffService.UpdateAsync(id, request, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPatch("{id:long}/role/{roleId:long}")]
    [ProducesResponseType(typeof(ApiResponse<StaffResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<StaffResponse>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ChangeRole(long id, long roleId, CancellationToken cancellationToken)
    {
        var response = await staffService.ChangeRoleAsync(id, roleId, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPatch("{id:long}/status")]
    [ProducesResponseType(typeof(ApiResponse<StaffResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<StaffResponse>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateStatus(long id, [FromQuery] bool isActive, CancellationToken cancellationToken)
    {
        var response = await staffService.UpdateStatusAsync(id, isActive, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("{id:long}")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
    {
        var response = await staffService.DeleteAsync(id, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>What this person can do: their role's permissions, less any restrictions.</summary>
    [HttpGet("{id:long}/permissions")]
    [ProducesResponseType(typeof(ApiResponse<StaffPermissionsResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<StaffPermissionsResponse>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetStaffPermissions(long id, CancellationToken cancellationToken)
    {
        var response = await staffService.GetStaffPermissionsAsync(id, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Take permissions away from one person without changing their role.</summary>
    [HttpPut("{id:long}/permissions/restrictions")]
    [ProducesResponseType(typeof(ApiResponse<StaffPermissionsResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<StaffPermissionsResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<StaffPermissionsResponse>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> SetStaffRestrictions(long id, [FromBody] SetStaffRestrictionsRequest request, CancellationToken cancellationToken)
    {
        var response = await staffService.SetStaffRestrictionsAsync(id, request, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("roles")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyCollection<RoleResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRoles(CancellationToken cancellationToken)
    {
        var response = await staffService.GetRolesAsync(CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Permissions a workspace role can be given.</summary>
    [HttpGet("roles/permissions")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyCollection<PermissionResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAssignablePermissions(CancellationToken cancellationToken)
    {
        var response = await staffService.GetAssignablePermissionsAsync(CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("roles")]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateRole([FromBody] CreateRoleRequest request, CancellationToken cancellationToken)
    {
        var response = await staffService.CreateRoleAsync(request, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("roles/{roleId:long}")]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRoleById(long roleId, CancellationToken cancellationToken)
    {
        var response = await staffService.GetRoleByIdAsync(roleId, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("roles/{roleId:long}")]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateRole(long roleId, [FromBody] UpdateRoleRequest request, CancellationToken cancellationToken)
    {
        var response = await staffService.UpdateRoleAsync(roleId, request, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Which modules people with this role can open. A new role opens none until set.</summary>
    [HttpPut("roles/{roleId:long}/modules")]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateRoleModules(long roleId, [FromBody] UpdateRoleModulesRequest request, CancellationToken cancellationToken)
    {
        var response = await staffService.UpdateRoleModulesAsync(roleId, request, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("roles/{roleId:long}")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteRole(long roleId, CancellationToken cancellationToken)
    {
        var response = await staffService.DeleteRoleAsync(roleId, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("roles/{roleId:long}/permissions")]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateRolePermissions(long roleId, [FromBody] UpdateRolePermissionsRequest request, CancellationToken cancellationToken)
    {
        var response = await staffService.UpdateRolePermissionsAsync(roleId, request, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPatch("roles/{roleId:long}/permissions/{permissionId:long}/toggle")]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<RoleDetailResponse>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ToggleRolePermission(long roleId, long permissionId, [FromQuery] bool isActive, CancellationToken cancellationToken)
    {
        var response = await staffService.ToggleRolePermissionAsync(roleId, permissionId, isActive, CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
