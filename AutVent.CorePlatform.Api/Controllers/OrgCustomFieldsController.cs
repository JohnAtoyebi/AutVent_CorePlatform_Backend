using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>The organization's own extra fields for its people lists.</summary>
[Route("api/org/custom-fields")]
[Authorize]
public sealed class OrgCustomFieldsController(IOrgCustomFieldService customFields) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyCollection<OrgCustomFieldResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] OrgPersonRole? role, CancellationToken cancellationToken)
    {
        var response = await customFields.ListAsync(CurrentUserId, role, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SaveOrgCustomFieldRequest request, CancellationToken cancellationToken)
    {
        var response = await customFields.CreateAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update(long id, [FromBody] SaveOrgCustomFieldRequest request, CancellationToken cancellationToken)
    {
        var response = await customFields.UpdateAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
    {
        var response = await customFields.DeleteAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
