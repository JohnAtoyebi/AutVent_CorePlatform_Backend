using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;

namespace AutVent.CorePlatform.Api.Services;

public interface IAdminMerchantService
{
    Task<ApiResponse<ProvisionMerchantResponse>> ProvisionAsync(ProvisionMerchantRequest request, long actorUserId, CancellationToken cancellationToken = default);
}