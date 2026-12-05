using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>How many people a group (unit) holds against its own member limit.</summary>
public static class GroupCapacity
{
    public static Task<int> CountMembersAsync(IUnitOfWork unitOfWork, long unitId, CancellationToken cancellationToken) =>
        unitOfWork.Query<OrgUnitMembership>().CountAsync(x => x.UnitId == unitId && !x.IsDeleted && !x.Person.IsDeleted, cancellationToken);

    /// <summary>Places left, or null when the group has no limit.</summary>
    public static async Task<int?> SpotsLeftAsync(IUnitOfWork unitOfWork, OrgUnit unit, CancellationToken cancellationToken)
    {
        if (unit.MaxMembers is not { } max) return null;
        return Math.Max(0, max - await CountMembersAsync(unitOfWork, unit.Id, cancellationToken));
    }

    public static async Task<bool> IsFullAsync(IUnitOfWork unitOfWork, OrgUnit unit, CancellationToken cancellationToken) =>
        await SpotsLeftAsync(unitOfWork, unit, cancellationToken) is 0;

    /// <summary>Whether the person is already in the group (they don't need a new place).</summary>
    public static Task<bool> IsMemberAsync(IUnitOfWork unitOfWork, long unitId, long personId, CancellationToken cancellationToken) =>
        unitOfWork.Query<OrgUnitMembership>().AnyAsync(x => x.UnitId == unitId && x.PersonId == personId && !x.IsDeleted, cancellationToken);

    public static string FullMessage(OrgUnit unit) =>
        $"{unit.Name} is full: it takes up to {unit.MaxMembers:N0} {(unit.MaxMembers == 1 ? "person" : "people")}. "
        + "Raise the group's limit or remove someone first.";
}
