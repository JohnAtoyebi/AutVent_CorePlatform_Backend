using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Services;

public interface IOrgService
{
    Task<ApiResponse<PagedResponse<OrgPersonResponse>>> ListPeopleAsync(long userId, PagedQueryRequest request, OrgPersonRole? role, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgPersonResponse>> CreatePersonAsync(long userId, CreateOrgPersonRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgPeopleImportResponse>> ImportPeopleAsync(long userId, IFormFile? file, OrgPersonRole role, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgPersonResponse>> UpdatePersonAsync(long userId, long id, UpdateOrgPersonRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> DeletePersonAsync(long userId, long id, CancellationToken cancellationToken = default);

    Task<ApiResponse<PagedResponse<OrgUnitResponse>>> ListUnitsAsync(long userId, PagedQueryRequest request, OrgUnitKind? kind, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgUnitResponse>> CreateUnitAsync(long userId, CreateOrgUnitRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgUnitResponse>> UpdateUnitAsync(long userId, long id, UpdateOrgUnitRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> DeleteUnitAsync(long userId, long id, CancellationToken cancellationToken = default);

    Task<ApiResponse<IReadOnlyCollection<OrgUnitMembershipResponse>>> ListUnitMembershipsAsync(long userId, long unitId, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgUnitMembershipResponse>> AddUnitMemberAsync(long userId, long unitId, CreateOrgUnitMembershipRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> RemoveUnitMemberAsync(long userId, long membershipId, CancellationToken cancellationToken = default);

    Task<ApiResponse<PagedResponse<OrgEventResponse>>> ListEventsAsync(long userId, PagedQueryRequest request, OrgEventKind? kind, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgEventResponse>> CreateEventAsync(long userId, CreateOrgEventRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgEventResponse>> UpdateEventAsync(long userId, long id, UpdateOrgEventRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> DeleteEventAsync(long userId, long id, CancellationToken cancellationToken = default);

    Task<ApiResponse<IReadOnlyCollection<OrgAttendanceResponse>>> ListAttendanceAsync(long userId, long eventId, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgAttendanceResponse>> RecordAttendanceAsync(long userId, long eventId, CreateOrgAttendanceRequest request, CancellationToken cancellationToken = default);

    Task<ApiResponse<IReadOnlyCollection<OrgEventAssignmentResponse>>> ListEventAssignmentsAsync(long userId, long eventId, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgEventAssignmentResponse>> AssignToEventAsync(long userId, long eventId, CreateOrgEventAssignmentRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> UnassignFromEventAsync(long userId, long assignmentId, CancellationToken cancellationToken = default);
    Task<ApiResponse<IReadOnlyCollection<OrgEventAssignmentResponse>>> ListPersonAssignmentsAsync(long userId, long personId, CancellationToken cancellationToken = default);

    Task<ApiResponse<PagedResponse<OrgLedgerEntryResponse>>> ListLedgerAsync(long userId, PagedQueryRequest request, OrgLedgerEntryType? entryType, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgLedgerEntryResponse>> CreateLedgerEntryAsync(long userId, CreateOrgLedgerEntryRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgLedgerEntryResponse>> UpdateLedgerEntryAsync(long userId, long id, UpdateOrgLedgerEntryRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> DeleteLedgerEntryAsync(long userId, long id, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgLedgerEntryResponse>> RecordInboundGivingByAccountAsync(InboundGivingRequest request, CancellationToken cancellationToken = default);

    Task<ApiResponse<PagedResponse<OrgProjectResponse>>> ListProjectsAsync(long userId, PagedQueryRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgProjectResponse>> CreateProjectAsync(long userId, CreateOrgProjectRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgProjectResponse>> UpdateProjectAsync(long userId, long id, UpdateOrgProjectRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> DeleteProjectAsync(long userId, long id, CancellationToken cancellationToken = default);

    Task<ApiResponse<PagedResponse<OrgAnnouncementResponse>>> ListAnnouncementsAsync(long userId, PagedQueryRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgAnnouncementResponse>> CreateAnnouncementAsync(long userId, CreateOrgAnnouncementRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgAnnouncementResponse>> UpdateAnnouncementAsync(long userId, long id, UpdateOrgAnnouncementRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> DeleteAnnouncementAsync(long userId, long id, CancellationToken cancellationToken = default);

    Task<ApiResponse<OrgMetricsResponse>> GetMetricsAsync(long userId, CancellationToken cancellationToken = default);

    Task<ApiResponse<OrgEmailSettings>> GetEmailSettingsAsync(long userId, CancellationToken cancellationToken = default);

    Task<ApiResponse<OrgEmailSettings>> UpdateEmailSettingsAsync(long userId, OrgEmailSettings request, CancellationToken cancellationToken = default);

    Task<ApiResponse<OrgDuesSchedulesResponse>> GetDuesSchedulesAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>Adds a schedule, or changes the one with <paramref name="id"/>.</summary>
    Task<ApiResponse<OrgDuesSchedulesResponse>> SaveDuesScheduleAsync(long userId, string? id, OrgDuesSchedule request, CancellationToken cancellationToken = default);

    /// <summary>Removes a schedule; dues it already recorded stay owed.</summary>
    Task<ApiResponse<OrgDuesSchedulesResponse>> DeleteDuesScheduleAsync(long userId, string id, CancellationToken cancellationToken = default);
}
