using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;

namespace AutVent.CorePlatform.Api.Services;

public interface IAdminOperatorService
{
    Task<ApiResponse<IList<AdminOperatorResponse>>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<ApiResponse<AdminOperatorAccessCatalogResponse>> GetAccessCatalogAsync(CancellationToken cancellationToken = default);
    Task<ApiResponse<AdminOperatorResponse>> CreateAsync(CreateAdminOperatorRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<AdminOperatorResponse>> UpdateAccessAsync(long id, UpdateAdminOperatorAccessRequest request, long actorUserId, CancellationToken cancellationToken = default);
    Task<ApiResponse<bool>> ActivateAsync(long id, long actorUserId, CancellationToken cancellationToken = default);
    Task<ApiResponse<bool>> DeactivateAsync(long id, long actorUserId, CancellationToken cancellationToken = default);
}
