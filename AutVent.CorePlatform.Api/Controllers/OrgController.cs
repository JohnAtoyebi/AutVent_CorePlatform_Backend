using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

[Route("api/org")]
[Authorize]
public sealed class OrgController(IOrgService orgService) : ApiControllerBase
{
    [HttpGet("people")]
    public async Task<IActionResult> ListPeople([FromQuery] PagedQueryRequest request, [FromQuery] OrgPersonRole? role, CancellationToken cancellationToken)
    {
        var response = await orgService.ListPeopleAsync(CurrentUserId, request, role, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("people")]
    public async Task<IActionResult> CreatePerson([FromBody] CreateOrgPersonRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.CreatePersonAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Adds everyone in an uploaded .xlsx (the template) or .csv to one list, e.g. members.</summary>
    [HttpPost("people/import")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> ImportPeople(IFormFile? file, [FromQuery] OrgPersonRole role, CancellationToken cancellationToken)
    {
        var response = await orgService.ImportPeopleAsync(CurrentUserId, file, role == default ? OrgPersonRole.Member : role, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>The spreadsheet to fill in for an import. Public, like the product template.</summary>
    [HttpGet("people/import-template")]
    [AllowAnonymous]
    public IActionResult GetPeopleImportTemplate([FromQuery] OrgPersonRole role)
    {
        var listRole = role == default ? OrgPersonRole.Member : role;
        var stream = OrgPeopleImport.GenerateTemplate(listRole);
        return File(stream, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"AutVent-{listRole}-import.xlsx");
    }

    [HttpPut("people/{id:long}")]
    public async Task<IActionResult> UpdatePerson(long id, [FromBody] UpdateOrgPersonRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.UpdatePersonAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("people/{id:long}")]
    public async Task<IActionResult> DeletePerson(long id, CancellationToken cancellationToken)
    {
        var response = await orgService.DeletePersonAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("units")]
    public async Task<IActionResult> ListUnits([FromQuery] PagedQueryRequest request, [FromQuery] OrgUnitKind? kind, CancellationToken cancellationToken)
    {
        var response = await orgService.ListUnitsAsync(CurrentUserId, request, kind, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("units")]
    public async Task<IActionResult> CreateUnit([FromBody] CreateOrgUnitRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.CreateUnitAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("units/{id:long}")]
    public async Task<IActionResult> UpdateUnit(long id, [FromBody] UpdateOrgUnitRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.UpdateUnitAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("units/{id:long}")]
    public async Task<IActionResult> DeleteUnit(long id, CancellationToken cancellationToken)
    {
        var response = await orgService.DeleteUnitAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("units/{id:long}/members")]
    public async Task<IActionResult> ListUnitMembers(long id, CancellationToken cancellationToken)
    {
        var response = await orgService.ListUnitMembershipsAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("units/{id:long}/members")]
    public async Task<IActionResult> AddUnitMember(long id, [FromBody] CreateOrgUnitMembershipRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.AddUnitMemberAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("unit-members/{id:long}")]
    public async Task<IActionResult> RemoveUnitMember(long id, CancellationToken cancellationToken)
    {
        var response = await orgService.RemoveUnitMemberAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("events")]
    public async Task<IActionResult> ListEvents([FromQuery] PagedQueryRequest request, [FromQuery] OrgEventKind? kind, CancellationToken cancellationToken)
    {
        var response = await orgService.ListEventsAsync(CurrentUserId, request, kind, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("events")]
    public async Task<IActionResult> CreateEvent([FromBody] CreateOrgEventRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.CreateEventAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("events/{id:long}")]
    public async Task<IActionResult> UpdateEvent(long id, [FromBody] UpdateOrgEventRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.UpdateEventAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("events/{id:long}")]
    public async Task<IActionResult> DeleteEvent(long id, CancellationToken cancellationToken)
    {
        var response = await orgService.DeleteEventAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("events/{id:long}/attendance")]
    public async Task<IActionResult> ListAttendance(long id, CancellationToken cancellationToken)
    {
        var response = await orgService.ListAttendanceAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("events/{id:long}/attendance")]
    public async Task<IActionResult> RecordAttendance(long id, [FromBody] CreateOrgAttendanceRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.RecordAttendanceAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("events/{id:long}/assignments")]
    public async Task<IActionResult> ListEventAssignments(long id, CancellationToken cancellationToken)
    {
        var response = await orgService.ListEventAssignmentsAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("events/{id:long}/assignments")]
    public async Task<IActionResult> AssignToEvent(long id, [FromBody] CreateOrgEventAssignmentRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.AssignToEventAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("assignments/{id:long}")]
    public async Task<IActionResult> UnassignFromEvent(long id, CancellationToken cancellationToken)
    {
        var response = await orgService.UnassignFromEventAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("people/{id:long}/assignments")]
    public async Task<IActionResult> ListPersonAssignments(long id, CancellationToken cancellationToken)
    {
        var response = await orgService.ListPersonAssignmentsAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("ledger")]
    public async Task<IActionResult> ListLedger([FromQuery] PagedQueryRequest request, [FromQuery] OrgLedgerEntryType? entryType, CancellationToken cancellationToken)
    {
        var response = await orgService.ListLedgerAsync(CurrentUserId, request, entryType, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("ledger")]
    public async Task<IActionResult> CreateLedger([FromBody] CreateOrgLedgerEntryRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.CreateLedgerEntryAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("ledger/{id:long}")]
    public async Task<IActionResult> UpdateLedger(long id, [FromBody] UpdateOrgLedgerEntryRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.UpdateLedgerEntryAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("ledger/{id:long}")]
    public async Task<IActionResult> DeleteLedger(long id, CancellationToken cancellationToken)
    {
        var response = await orgService.DeleteLedgerEntryAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("projects")]
    public async Task<IActionResult> ListProjects([FromQuery] PagedQueryRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.ListProjectsAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("projects")]
    public async Task<IActionResult> CreateProject([FromBody] CreateOrgProjectRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.CreateProjectAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("projects/{id:long}")]
    public async Task<IActionResult> UpdateProject(long id, [FromBody] UpdateOrgProjectRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.UpdateProjectAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("projects/{id:long}")]
    public async Task<IActionResult> DeleteProject(long id, CancellationToken cancellationToken)
    {
        var response = await orgService.DeleteProjectAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("announcements")]
    public async Task<IActionResult> ListAnnouncements([FromQuery] PagedQueryRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.ListAnnouncementsAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("announcements")]
    public async Task<IActionResult> CreateAnnouncement([FromBody] CreateOrgAnnouncementRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.CreateAnnouncementAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("announcements/{id:long}")]
    public async Task<IActionResult> UpdateAnnouncement(long id, [FromBody] UpdateOrgAnnouncementRequest request, CancellationToken cancellationToken)
    {
        var response = await orgService.UpdateAnnouncementAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("announcements/{id:long}")]
    public async Task<IActionResult> DeleteAnnouncement(long id, CancellationToken cancellationToken)
    {
        var response = await orgService.DeleteAnnouncementAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("email-settings")]
    [ProducesResponseType(typeof(ApiResponse<OrgEmailSettings>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetEmailSettings(CancellationToken cancellationToken)
    {
        var response = await orgService.GetEmailSettingsAsync(CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("email-settings")]
    [ProducesResponseType(typeof(ApiResponse<OrgEmailSettings>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateEmailSettings([FromBody] OrgEmailSettings request, CancellationToken cancellationToken)
    {
        var response = await orgService.UpdateEmailSettingsAsync(CurrentUserId, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("dues-schedules")]
    [ProducesResponseType(typeof(ApiResponse<OrgDuesSchedulesResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetDuesSchedules(CancellationToken cancellationToken)
    {
        var response = await orgService.GetDuesSchedulesAsync(CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPost("dues-schedules")]
    [ProducesResponseType(typeof(ApiResponse<OrgDuesSchedulesResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AddDuesSchedule([FromBody] OrgDuesSchedule request, CancellationToken cancellationToken)
    {
        var response = await orgService.SaveDuesScheduleAsync(CurrentUserId, null, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpPut("dues-schedules/{id}")]
    [ProducesResponseType(typeof(ApiResponse<OrgDuesSchedulesResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateDuesSchedule(string id, [FromBody] OrgDuesSchedule request, CancellationToken cancellationToken)
    {
        var response = await orgService.SaveDuesScheduleAsync(CurrentUserId, id, request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpDelete("dues-schedules/{id}")]
    [ProducesResponseType(typeof(ApiResponse<OrgDuesSchedulesResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteDuesSchedule(string id, CancellationToken cancellationToken)
    {
        var response = await orgService.DeleteDuesScheduleAsync(CurrentUserId, id, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("metrics")]
    [ProducesResponseType(typeof(ApiResponse<OrgMetricsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Metrics(CancellationToken cancellationToken)
    {
        var response = await orgService.GetMetricsAsync(CurrentUserId, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
