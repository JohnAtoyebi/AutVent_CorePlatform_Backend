using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>What the workspace's plan allows and how much of it is used, so the app can say so before an action fails.</summary>
[Authorize]
[Route("api/billing/plan-usage")]
public sealed class PlanUsageController(IUnitOfWork unitOfWork, IPermissionAccessService permissionAccess) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken = default)
    {
        var business = await permissionAccess.ResolveBusinessAsync(CurrentUserId, cancellationToken);
        if (business is null)
        {
            var missing = ApiResponse<PlanUsageResponse>.Failed(StatusCodes.Status404NotFound, "Workspace not found",
                [new ApiError("BusinessNotFound", "No workspace for this user", null)]);
            return StatusCode(missing.StatusCode, missing);
        }

        var limits = await PlanLimits.ForBusinessAsync(unitOfWork, business.Id, cancellationToken);
        var result = ApiResponse<PlanUsageResponse>.Ok(new PlanUsageResponse
        {
            Plan = limits.Plan,
            PlanName = limits.PlanName,
            MaxStaff = limits.MaxStaff,
            Staff = await PlanLimits.CountStaffAsync(unitOfWork, business, cancellationToken),
            MaxPeople = limits.MaxPeople,
            People = await PlanLimits.CountPeopleAsync(unitOfWork, business.Id, cancellationToken),
            MaxVirtualAccounts = limits.MaxVirtualAccounts,
            VirtualAccounts = await PlanLimits.CountVirtualAccountsAsync(unitOfWork, business.Id, cancellationToken),
            MaxRecurringDues = limits.MaxRecurringDues,
            RecurringDues = OrgDuesSchedule.ParseAll(business.DuesScheduleJson).Count(s => s.Enabled),
        });
        return StatusCode(result.StatusCode, result);
    }
}
