using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>
/// Where someone sits in the company: job title, department and line manager.
/// </summary>
public sealed partial class StaffService
{
    /// <summary>What a create or update asks for. Null fields are left as they are; 0 / "" clear.</summary>
    private sealed record PlacementInput(string? JobTitle, long? DepartmentId, long? ManagerId);

    /// <summary>
    /// Checks a placement and applies it to <paramref name="staff"/>. Returns an error to send
    /// back, or null when it was applied. <paramref name="staff"/> may be new (Id 0).
    /// </summary>
    private async Task<ApiError?> ApplyPlacementAsync(Staff staff, PlacementInput input, CancellationToken cancellationToken)
    {
        if (input.JobTitle is not null)
        {
            staff.JobTitle = string.IsNullOrWhiteSpace(input.JobTitle) ? null : input.JobTitle.Trim();
        }

        if (input.DepartmentId is { } departmentId)
        {
            if (departmentId <= 0)
            {
                staff.DepartmentId = null;
            }
            else
            {
                var exists = await unitOfWork.Query<OrgUnit>().AnyAsync(
                    x => x.Id == departmentId && x.BusinessId == staff.BusinessId
                         && x.Kind == OrgUnitKind.Department && !x.IsDeleted,
                    cancellationToken);
                if (!exists)
                {
                    return new ApiError("DepartmentNotFound", "That department isn't in this workspace.", "departmentId");
                }

                staff.DepartmentId = departmentId;
            }
        }

        if (input.ManagerId is { } managerId)
        {
            if (managerId <= 0)
            {
                staff.ManagerId = null;
            }
            else
            {
                if (staff.Id != 0 && managerId == staff.Id)
                {
                    return new ApiError("ManagerIsSelf", "Someone can't report to themselves.", "managerId");
                }

                var exists = await unitOfWork.Query<Staff>().AnyAsync(
                    x => x.Id == managerId && x.BusinessId == staff.BusinessId && !x.IsDeleted,
                    cancellationToken);
                if (!exists)
                {
                    return new ApiError("ManagerNotFound", "That line manager isn't on this team.", "managerId");
                }

                if (staff.Id != 0 && await ReportsUpToAsync(managerId, staff.Id, staff.BusinessId, cancellationToken))
                {
                    return new ApiError(
                        "ManagerCycle",
                        "That person already reports to them, directly or through someone else. Pick another line manager.",
                        "managerId");
                }

                staff.ManagerId = managerId;
            }
        }

        return null;
    }

    /// <summary>True when <paramref name="startId"/>'s chain of managers reaches <paramref name="targetId"/>.</summary>
    private async Task<bool> ReportsUpToAsync(long startId, long targetId, long businessId, CancellationToken cancellationToken)
    {
        var managers = await unitOfWork.Query<Staff>()
            .Where(x => x.BusinessId == businessId && !x.IsDeleted)
            .Select(x => new { x.Id, x.ManagerId })
            .ToDictionaryAsync(x => x.Id, x => x.ManagerId, cancellationToken);

        var seen = new HashSet<long>();
        long? current = startId;
        while (current is { } id && seen.Add(id))
        {
            if (id == targetId) return true;
            current = managers.GetValueOrDefault(id);
        }

        return false;
    }

    /// <summary>Someone leaving: nobody reports to them and no department is led by them any more.</summary>
    private async Task ClearLinksToStaffAsync(Staff staff, DateTime now, CancellationToken cancellationToken)
    {
        var reports = await unitOfWork.Query<Staff>()
            .Where(x => x.ManagerId == staff.Id)
            .ToListAsync(cancellationToken);
        foreach (var report in reports)
        {
            report.ManagerId = null;
            report.DateUpdated = now;
            report.UpdatedBy = SystemActor;
            unitOfWork.Update(report);
        }

        var departments = await unitOfWork.Query<OrgUnit>()
            .Where(x => x.HeadStaffId == staff.Id)
            .ToListAsync(cancellationToken);
        foreach (var department in departments)
        {
            department.HeadStaffId = null;
            department.DateUpdated = now;
            department.UpdatedBy = SystemActor;
            unitOfWork.Update(department);
        }
    }

    private static ApiResponse<T> PlacementFailed<T>(ApiError error) =>
        ApiResponse<T>.Failed(StatusCodes.Status400BadRequest, error.Message, [error]);
}
