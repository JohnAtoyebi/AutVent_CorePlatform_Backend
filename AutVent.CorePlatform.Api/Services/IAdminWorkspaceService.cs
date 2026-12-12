using AutVent.CorePlatform.Api.Common.Responses;

namespace AutVent.CorePlatform.Api.Services;

public interface IAdminWorkspaceService
{
    Task<ApiResponse<IList<AdminWorkspaceStaffResponse>>> GetStaffByBusinessIdAsync(long businessId, CancellationToken cancellationToken = default);
    Task<ApiResponse<IList<AdminWorkspacePersonResponse>>> GetPeopleByBusinessIdAsync(long businessId, CancellationToken cancellationToken = default);
    Task<ApiResponse<bool>> SetStaffStatusAsync(long businessId, long staffId, bool isActive, long actorUserId, CancellationToken cancellationToken = default);
}