using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;

namespace AutVent.CorePlatform.Api.Services;

public interface IStaffService
{
    Task<ApiResponse<StaffResponse>> CreateAsync(CreateStaffRequest request, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<StaffResponse>> GetByIdAsync(long id, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<PagedResponse<StaffResponse>>> GetAllAsync(PagedQueryRequest request, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<StaffResponse>> UpdateAsync(long id, UpdateStaffRequest request, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<StaffResponse>> ChangeRoleAsync(long id, long roleId, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<StaffResponse>> UpdateStatusAsync(long id, bool isActive, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<bool>> DeleteAsync(long id, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<IReadOnlyCollection<RoleResponse>>> GetRolesAsync(long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<IReadOnlyCollection<PermissionResponse>>> GetAssignablePermissionsAsync(long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<RoleDetailResponse>> CreateRoleAsync(CreateRoleRequest request, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<RoleDetailResponse>> UpdateRoleModulesAsync(long roleId, UpdateRoleModulesRequest request, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<RoleDetailResponse>> UpdateRoleAsync(long roleId, UpdateRoleRequest request, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<StaffPermissionsResponse>> GetStaffPermissionsAsync(long staffId, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<StaffPermissionsResponse>> SetStaffRestrictionsAsync(long staffId, SetStaffRestrictionsRequest request, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<bool>> DeleteRoleAsync(long roleId, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<RoleDetailResponse>> GetRoleByIdAsync(long roleId, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<RoleDetailResponse>> ToggleRolePermissionAsync(long roleId, long permissionId, bool isActive, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<RoleDetailResponse>> UpdateRolePermissionsAsync(long roleId, UpdateRolePermissionsRequest request, long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<StaffInviteDetailsResponse>> GetInviteByTokenAsync(string token, CancellationToken cancellationToken = default);
    Task<ApiResponse<VerifyOtpResponse>> AcceptInviteAsync(string token, AcceptStaffInviteRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<StaffInviteDetailsResponse>> ResendInviteAsync(long staffId, long userId, CancellationToken cancellationToken = default);
}
