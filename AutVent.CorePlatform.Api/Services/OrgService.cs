using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public sealed class OrgService(
    IUnitOfWork unitOfWork,
    INotificationService notificationService,
    IAuditLogService auditLogService,
    IPermissionAccessService permissionAccess,
    IOrgEmailService orgEmails,
    ILogger<OrgService> logger) : IOrgService
{
    private const string SystemActor = "system";

    /// <summary>Emails never fail the request: the record is saved either way.</summary>
    private async Task EmailSafelyAsync(Func<Task> send)
    {
        try
        {
            await send();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Organization email could not be queued.");
        }
    }

    private async Task NotifyAsync(
        long userId,
        long businessId,
        string title,
        string message,
        string actionUrl,
        CancellationToken cancellationToken)
    {
        await notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = userId,
            BusinessId = businessId,
            Type = NotificationType.General,
            Title = title,
            Message = message,
            ActionUrl = actionUrl
        }, cancellationToken);
    }

    private async Task AuditAsync(
        long userId,
        long businessId,
        AuditAction action,
        string entityType,
        long entityId,
        string description,
        CancellationToken cancellationToken)
    {
        await auditLogService.LogAsync(
            userId,
            action,
            entityType,
            description,
            businessId: businessId,
            entityId: entityId,
            cancellationToken: cancellationToken);
    }

    private async Task RecordCreatedAsync(
        long userId,
        long businessId,
        string entityType,
        long entityId,
        string title,
        string message,
        string actionUrl,
        CancellationToken cancellationToken)
    {
        await NotifyAsync(userId, businessId, title, message, actionUrl, cancellationToken);
        await AuditAsync(
            userId,
            businessId,
            AuditAction.OrgEntityCreated,
            entityType,
            entityId,
            message,
            cancellationToken);
    }

    public Task<ApiResponse<PagedResponse<OrgPersonResponse>>> ListPeopleAsync(
        long userId, PagedQueryRequest request, OrgPersonRole? role, CancellationToken cancellationToken = default) =>
        ListAsync(userId, request, async (businessId, page, size, search, ct) =>
        {
            var query = unitOfWork.Query<OrgPerson>().Where(x => x.BusinessId == businessId && !x.IsDeleted);
            if (role.HasValue) query = query.Where(x => x.Role == role.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                query = query.Where(x =>
                    x.FullName.ToLower().Contains(term) ||
                    (x.Email != null && x.Email.ToLower().Contains(term)) ||
                    (x.Phone != null && x.Phone.Contains(term)));
            }

            var total = await query.CountAsync(ct);
            var rows = await query.OrderByDescending(x => x.Id)
                .Skip((page - 1) * size).Take(size)
                .ToListAsync(ct);
            var items = rows.Select(MapPerson).ToList();

            // Every group, department or programme each person on this page is in.
            var personIds = rows.Select(x => x.Id).ToList();
            var units = await unitOfWork.Query<OrgUnitMembership>()
                .Where(x => personIds.Contains(x.PersonId) && !x.IsDeleted && !x.Unit.IsDeleted)
                .OrderBy(x => x.Unit.Name)
                .Select(x => new { x.PersonId, x.Unit.Id, x.Unit.Name, x.Unit.Kind })
                .ToListAsync(ct);
            var byPerson = units.ToLookup(x => x.PersonId);
            foreach (var item in items)
            {
                item.Units = byPerson[item.Id]
                    .Select(x => new OrgPersonUnitResponse { Id = x.Id, Name = x.Name, Kind = x.Kind })
                    .ToList();
            }
            return (total, (IReadOnlyCollection<OrgPersonResponse>)items);
        }, cancellationToken);

    public async Task<ApiResponse<OrgPersonResponse>> CreatePersonAsync(long userId, CreateOrgPersonRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgPersonResponse>(userId, OrgPermissionNames.Create, cancellationToken);
        if (accessError is not null) return accessError;

        // Plan limit: MaxPeople caps how many people (members, volunteers,
        // beneficiaries...) the organization can hold. Null means unlimited.
        var maxPeople = (await PlanLimits.ForBusinessAsync(unitOfWork, business.Id, cancellationToken)).MaxPeople;

        if (maxPeople.HasValue)
        {
            var currentPeople = await PlanLimits.CountPeopleAsync(unitOfWork, business.Id, cancellationToken);

            if (currentPeople >= maxPeople.Value)
            {
                var limitMessage = PlanLimits.PeopleLimitMessage(maxPeople.Value);
                return ApiResponse<OrgPersonResponse>.Failed(
                    StatusCodes.Status409Conflict,
                    limitMessage,
                    [new ApiError("PeopleLimitExceeded", limitMessage, nameof(request.FullName))]);
            }
        }

        var (customFieldsJson, customFieldError) = await OrgCustomFieldService.ResolveAnswersAsync(
            unitOfWork, business.Id, request.Role, request.CustomFields, null, cancellationToken);
        if (customFieldError is not null) return CustomFieldInvalid<OrgPersonResponse>(customFieldError);

        var entity = new OrgPerson
        {
            BusinessId = business.Id,
            CustomFieldsJson = customFieldsJson,
            FullName = request.FullName.Trim(),
            Email = NormalizeOptional(request.Email),
            Phone = NormalizeOptional(request.Phone),
            Role = request.Role,
            Status = request.Status == default ? OrgRecordStatus.Active : request.Status,
            MembershipStatus = request.MembershipStatus,
            Tags = NormalizeOptional(request.Tags),
            Notes = NormalizeOptional(request.Notes),
            Title = NormalizeOptional(request.Title),
            Occupation = NormalizeOptional(request.Occupation),
            Address = NormalizeOptional(request.Address),
            DateOfBirth = DateOnlyUtc(request.DateOfBirth),
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow
        };

        await unitOfWork.CreateAsync(entity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var personHref = entity.Role switch
        {
            OrgPersonRole.Volunteer => "/volunteers",
            OrgPersonRole.Beneficiary => "/beneficiaries",
            OrgPersonRole.Staff => "/school-staff",
            OrgPersonRole.Client => "/clients",
            OrgPersonRole.Student => "/students",
            _ => "/members"
        };
        await RecordCreatedAsync(
            userId,
            business.Id,
            nameof(OrgPerson),
            entity.Id,
            $"{entity.Role} added",
            $"{entity.FullName} was added to your organization.",
            personHref,
            cancellationToken);

        await EmailSafelyAsync(() => orgEmails.WelcomeAsync(business, entity, cancellationToken));

        return ApiResponse<OrgPersonResponse>.Created(MapPerson(entity), "Person created");
    }

    private const long MaxImportBytes = 5 * 1024 * 1024;

    public async Task<ApiResponse<OrgPeopleImportResponse>> ImportPeopleAsync(
        long userId, IFormFile? file, OrgPersonRole role, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgPeopleImportResponse>(userId, OrgPermissionNames.Create, cancellationToken);
        if (accessError is not null) return accessError;

        static ApiResponse<OrgPeopleImportResponse> BadFile(string message) =>
            ApiResponse<OrgPeopleImportResponse>.Failed(StatusCodes.Status400BadRequest, message,
                [new ApiError("InvalidImportFile", message, "file")]);

        if (file is null || file.Length == 0) return BadFile("Choose a file to upload.");
        if (file.Length > MaxImportBytes) return BadFile("That file is over 5 MB. Split it and upload each part.");

        List<OrgPeopleImport.ParsedRow> rows;
        await using (var stream = file.OpenReadStream())
        {
            var (parsed, fileError) = OrgPeopleImport.Read(stream, file.FileName);
            if (fileError is not null) return BadFile(fileError);
            rows = parsed;
        }
        if (rows.Count == 0) return BadFile("There's nobody in the file. Add one person per row under the header.");

        // Same email on the same list counts as already added, so re-uploading a file is safe.
        var known = (await unitOfWork.Query<OrgPerson>()
                .Where(x => x.BusinessId == business.Id && x.Role == role && !x.IsDeleted && x.Email != null)
                .Select(x => x.Email!)
                .ToListAsync(cancellationToken))
            .Select(x => x.Trim().ToLowerInvariant())
            .ToHashSet();

        var added = 0;
        var skipped = 0;
        var problems = new List<OrgPeopleImportProblem>();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Person is null)
            {
                problems.Add(new OrgPeopleImportProblem { Row = row.RowNumber, Message = row.Error ?? "This row couldn't be read." });
                continue;
            }

            var person = row.Person;
            if (person.Email is not null && !known.Add(person.Email))
            {
                skipped++;
                continue;
            }

            var result = await CreatePersonAsync(userId, new CreateOrgPersonRequest
            {
                FullName = person.FullName,
                Title = person.Title,
                Email = person.Email,
                Phone = person.Phone,
                Occupation = person.Occupation,
                Address = person.Address,
                DateOfBirth = person.DateOfBirth,
                Notes = person.Notes,
                Role = role,
                Status = OrgRecordStatus.Active
            }, cancellationToken);

            if (result.Success)
            {
                added++;
                continue;
            }

            if (result.Errors?.Any(e => e.Code == "PeopleLimitExceeded") == true)
            {
                // The plan is full: nothing after this row can be added either.
                foreach (var rest in rows.Skip(i).Where(r => r.Person is not null))
                {
                    problems.Add(new OrgPeopleImportProblem { Row = rest.RowNumber, Message = result.Message });
                }
                break;
            }
            problems.Add(new OrgPeopleImportProblem { Row = row.RowNumber, Message = result.Message });
        }

        var summary = new OrgPeopleImportResponse
        {
            Added = added,
            Skipped = skipped,
            Problems = problems.OrderBy(p => p.Row).ToList()
        };
        var message = added == 0 && skipped == 0
            ? "Nobody was added. Check the rows listed below."
            : $"Added {added} {(added == 1 ? "person" : "people")}"
              + (skipped > 0 ? $", skipped {skipped} already on your list" : string.Empty)
              + (problems.Count > 0 ? $". {problems.Count} {(problems.Count == 1 ? "row needs" : "rows need")} fixing." : ".");
        return ApiResponse<OrgPeopleImportResponse>.Ok(summary, message);
    }

    public async Task<ApiResponse<OrgPersonResponse>> UpdatePersonAsync(long userId, long id, UpdateOrgPersonRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgPersonResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (accessError is not null) return accessError;

        var entity = await unitOfWork.Query<OrgPerson>()
            .FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (entity is null) return NotFoundEntity<OrgPersonResponse>("Person");

        var (customFieldsJson, customFieldError) = await OrgCustomFieldService.ResolveAnswersAsync(
            unitOfWork, business.Id, request.Role, request.CustomFields, entity.CustomFieldsJson ?? "{}", cancellationToken);
        if (customFieldError is not null) return CustomFieldInvalid<OrgPersonResponse>(customFieldError);
        entity.CustomFieldsJson = customFieldsJson == "{}" ? null : customFieldsJson;

        entity.FullName = request.FullName.Trim();
        var hadEmail = !string.IsNullOrWhiteSpace(entity.Email);
        entity.Email = NormalizeOptional(request.Email);
        entity.Phone = NormalizeOptional(request.Phone);
        entity.Role = request.Role;
        entity.Status = request.Status == default ? entity.Status : request.Status;
        entity.MembershipStatus = request.MembershipStatus;
        entity.Tags = NormalizeOptional(request.Tags);
        entity.Notes = NormalizeOptional(request.Notes);
        entity.Title = NormalizeOptional(request.Title);
        entity.Occupation = NormalizeOptional(request.Occupation);
        entity.Address = NormalizeOptional(request.Address);
        entity.DateOfBirth = DateOnlyUtc(request.DateOfBirth);
        entity.DateUpdated = DateTime.UtcNow;
        entity.UpdatedBy = SystemActor;
        unitOfWork.Update(entity);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await AuditAsync(
            userId,
            business.Id,
            AuditAction.OrgEntityUpdated,
            nameof(OrgPerson),
            entity.Id,
            $"{entity.FullName} was updated.",
            cancellationToken);
        if (!hadEmail && !string.IsNullOrWhiteSpace(entity.Email))
        {
            await EmailSafelyAsync(() => orgEmails.WelcomeAsync(business, entity, cancellationToken));
        }

        return ApiResponse<OrgPersonResponse>.Ok(MapPerson(entity), "Person updated");
    }

    public Task<ApiResponse<object>> DeletePersonAsync(long userId, long id, CancellationToken cancellationToken = default) =>
        SoftDeleteAsync<OrgPerson>(userId, id, "Person", nameof(OrgPerson), cancellationToken);

    public Task<ApiResponse<PagedResponse<OrgUnitResponse>>> ListUnitsAsync(
        long userId, PagedQueryRequest request, OrgUnitKind? kind, CancellationToken cancellationToken = default) =>
        ListAsync(userId, request, async (businessId, page, size, search, ct) =>
        {
            var query = unitOfWork.Query<OrgUnit>().Where(x => x.BusinessId == businessId && !x.IsDeleted);
            if (kind.HasValue) query = query.Where(x => x.Kind == kind.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                query = query.Where(x => x.Name.ToLower().Contains(term));
            }

            var total = await query.CountAsync(ct);
            var staff = unitOfWork.Query<Staff>().Where(s => s.BusinessId == businessId && !s.IsDeleted);
            var rows = await query
                .Select(x => new
                {
                    Unit = x,
                    MemberCount = x.Memberships.Count(m => !m.IsDeleted),
                    Head = staff.Where(s => s.Id == x.HeadStaffId).Select(s => new { s.FullName, s.JobTitle }).FirstOrDefault(),
                    StaffCount = staff.Count(s => s.DepartmentId == x.Id)
                })
                .OrderByDescending(x => x.Unit.Id)
                .Skip((page - 1) * size).Take(size)
                .ToListAsync(ct);
            IReadOnlyCollection<OrgUnitResponse> items = rows
                .Select(x => MapUnit(x.Unit, x.MemberCount, new DepartmentFacts(x.Head?.FullName, x.Head?.JobTitle, x.StaffCount)))
                .ToList();
            return (total, items);
        }, cancellationToken);

    public async Task<ApiResponse<OrgUnitResponse>> CreateUnitAsync(long userId, CreateOrgUnitRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgUnitResponse>(userId, OrgPermissionNames.Create, cancellationToken);
        if (accessError is not null) return accessError;

        var entity = new OrgUnit
        {
            BusinessId = business.Id,
            Name = request.Name.Trim(),
            Kind = request.Kind,
            Description = NormalizeOptional(request.Description),
            Status = request.Status == default ? OrgRecordStatus.Active : request.Status,
            MaxMembers = request.MaxMembers,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow
        };
        var head = await DepartmentHeadAsync(business.Id, request.HeadStaffId, cancellationToken);
        if (request.HeadStaffId is > 0 && head is null) return HeadNotFound<OrgUnitResponse>();
        entity.HeadStaffId = head?.Id;
        await unitOfWork.CreateAsync(entity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (head is not null && entity.Kind == OrgUnitKind.Department)
        {
            await PlaceHeadInDepartmentAsync(head, entity.Id, cancellationToken);
        }

        var unitHref = entity.Kind switch
        {
            OrgUnitKind.Group => "/groups",
            OrgUnitKind.Programme => "/programmes",
            OrgUnitKind.Class => "/classes",
            _ => "/departments"
        };
        await RecordCreatedAsync(
            userId,
            business.Id,
            nameof(OrgUnit),
            entity.Id,
            $"{entity.Kind} created",
            $"{entity.Name} was added.",
            unitHref,
            cancellationToken);

        return ApiResponse<OrgUnitResponse>.Created(MapUnit(entity, 0, await DepartmentFactsAsync(entity, cancellationToken)), "Unit created");
    }

    public async Task<ApiResponse<OrgUnitResponse>> UpdateUnitAsync(long userId, long id, UpdateOrgUnitRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgUnitResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (accessError is not null) return accessError;

        var entity = await unitOfWork.Query<OrgUnit>()
            .Include(x => x.Memberships)
            .FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (entity is null) return NotFoundEntity<OrgUnitResponse>("Unit");

        // A limit below the people already in the group would leave it over its own limit.
        var currentMembers = entity.Memberships.Count(m => !m.IsDeleted);
        if (request.MaxMembers is { } newMax && newMax < currentMembers)
        {
            var message = $"{entity.Name} already has {currentMembers:N0} {(currentMembers == 1 ? "person" : "people")}. "
                + $"Set the limit to at least {currentMembers:N0}, or remove people first.";
            return ApiResponse<OrgUnitResponse>.Failed(
                StatusCodes.Status400BadRequest,
                message,
                [new ApiError("GroupLimitBelowMembers", message, nameof(request.MaxMembers))]);
        }

        entity.Name = request.Name.Trim();
        entity.Kind = request.Kind;
        entity.Description = NormalizeOptional(request.Description);
        entity.Status = request.Status == default ? entity.Status : request.Status;
        entity.MaxMembers = request.MaxMembers;
        Staff? newHead = null;
        if (request.HeadStaffId is { } headId)
        {
            if (headId <= 0)
            {
                entity.HeadStaffId = null;
            }
            else
            {
                newHead = await DepartmentHeadAsync(business.Id, headId, cancellationToken);
                if (newHead is null) return HeadNotFound<OrgUnitResponse>();
                entity.HeadStaffId = newHead.Id;
            }
        }

        entity.DateUpdated = DateTime.UtcNow;
        entity.UpdatedBy = SystemActor;
        unitOfWork.Update(entity);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (newHead is not null && entity.Kind == OrgUnitKind.Department)
        {
            await PlaceHeadInDepartmentAsync(newHead, entity.Id, cancellationToken);
        }
        await AuditAsync(
            userId,
            business.Id,
            AuditAction.OrgEntityUpdated,
            nameof(OrgUnit),
            entity.Id,
            $"{entity.Name} was updated.",
            cancellationToken);
        return ApiResponse<OrgUnitResponse>.Ok(
            MapUnit(entity, entity.Memberships.Count(m => !m.IsDeleted), await DepartmentFactsAsync(entity, cancellationToken)),
            "Unit updated");
    }

    public async Task<ApiResponse<object>> DeleteUnitAsync(long userId, long id, CancellationToken cancellationToken = default)
    {
        var result = await SoftDeleteAsync<OrgUnit>(userId, id, "Unit", nameof(OrgUnit), cancellationToken);
        if (!result.Success) return result;

        // Staff in a department that's gone are in no department.
        var placed = await unitOfWork.Query<Staff>().Where(x => x.DepartmentId == id).ToListAsync(cancellationToken);
        if (placed.Count > 0)
        {
            var now = DateTime.UtcNow;
            foreach (var person in placed)
            {
                person.DepartmentId = null;
                person.DateUpdated = now;
                person.UpdatedBy = SystemActor;
                unitOfWork.Update(person);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return result;
    }

    /// <summary>A staff member of this workspace who can lead a department, or null.</summary>
    private Task<Staff?> DepartmentHeadAsync(long businessId, long? staffId, CancellationToken cancellationToken) =>
        staffId is > 0
            ? unitOfWork.Query<Staff>().FirstOrDefaultAsync(x => x.Id == staffId && x.BusinessId == businessId && !x.IsDeleted, cancellationToken)
            : Task.FromResult<Staff?>(null);

    /// <summary>A new head who isn't in any department yet joins the one they lead.</summary>
    private async Task PlaceHeadInDepartmentAsync(Staff head, long departmentId, CancellationToken cancellationToken)
    {
        if (head.DepartmentId is not null) return;
        head.DepartmentId = departmentId;
        head.DateUpdated = DateTime.UtcNow;
        head.UpdatedBy = SystemActor;
        unitOfWork.Update(head);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task<DepartmentFacts> DepartmentFactsAsync(OrgUnit unit, CancellationToken cancellationToken)
    {
        var head = unit.HeadStaffId is { } headId
            ? await unitOfWork.Query<Staff>()
                .Where(x => x.Id == headId && !x.IsDeleted)
                .Select(x => new { x.FullName, x.JobTitle })
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var staffCount = await unitOfWork.Query<Staff>().CountAsync(x => x.DepartmentId == unit.Id && !x.IsDeleted, cancellationToken);
        return new DepartmentFacts(head?.FullName, head?.JobTitle, staffCount);
    }

    private static ApiResponse<T> HeadNotFound<T>() =>
        ApiResponse<T>.Failed(
            StatusCodes.Status400BadRequest,
            "That head of department isn't on this team.",
            [new ApiError("HeadNotFound", "That head of department isn't on this team.", "headStaffId")]);

    private sealed record DepartmentFacts(string? HeadName, string? HeadJobTitle, int StaffCount);

    public async Task<ApiResponse<IReadOnlyCollection<OrgUnitMembershipResponse>>> ListUnitMembershipsAsync(
        long userId, long unitId, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<IReadOnlyCollection<OrgUnitMembershipResponse>>(userId, OrgPermissionNames.View, cancellationToken);
        if (accessError is not null) return accessError;

        var exists = await unitOfWork.Query<OrgUnit>()
            .AnyAsync(x => x.Id == unitId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (!exists) return NotFoundEntity<IReadOnlyCollection<OrgUnitMembershipResponse>>("Unit");

        var rows = await unitOfWork.Query<OrgUnitMembership>()
            .Include(x => x.Person)
            .Include(x => x.Unit)
            // People deleted from the workspace aren't shown as group members.
            .Where(x => x.UnitId == unitId && x.BusinessId == business.Id && !x.IsDeleted && !x.Person.IsDeleted)
            .OrderBy(x => x.Person.FullName)
            .ToListAsync(cancellationToken);

        IReadOnlyCollection<OrgUnitMembershipResponse> items = rows.Select(MapUnitMembership).ToList();
        return ApiResponse<IReadOnlyCollection<OrgUnitMembershipResponse>>.Ok(items);
    }

    public async Task<ApiResponse<OrgUnitMembershipResponse>> AddUnitMemberAsync(
        long userId, long unitId, CreateOrgUnitMembershipRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgUnitMembershipResponse>(userId, OrgPermissionNames.Create, cancellationToken);
        if (accessError is not null) return accessError;

        var unit = await unitOfWork.Query<OrgUnit>()
            .FirstOrDefaultAsync(x => x.Id == unitId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (unit is null) return NotFoundEntity<OrgUnitMembershipResponse>("Unit");

        var person = await unitOfWork.Query<OrgPerson>()
            .FirstOrDefaultAsync(x => x.Id == request.PersonId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (person is null) return NotFoundEntity<OrgUnitMembershipResponse>("Person");

        // Removed rows are kept (soft delete), and (UnitId, PersonId) is unique: look at those too.
        var existing = await unitOfWork.Query<OrgUnitMembership>()
            .FirstOrDefaultAsync(x => x.UnitId == unitId && x.PersonId == request.PersonId, cancellationToken);
        if (existing is { IsDeleted: true })
        {
            // Added back after being removed: bring the old row back instead of inserting a duplicate.
            if (await GroupCapacity.IsFullAsync(unitOfWork, unit, cancellationToken))
            {
                var fullMessage = GroupCapacity.FullMessage(unit);
                return ApiResponse<OrgUnitMembershipResponse>.Failed(
                    StatusCodes.Status409Conflict,
                    fullMessage,
                    [new ApiError("GroupFull", fullMessage, nameof(request.PersonId))]);
            }
            existing.IsDeleted = false;
            existing.IsActive = true;
            existing.DateDeleted = null;
            existing.RoleLabel = NormalizeOptional(request.RoleLabel);
            existing.Notes = NormalizeOptional(request.Notes);
            existing.DateUpdated = DateTime.UtcNow;
            existing.UpdatedBy = SystemActor;
            unitOfWork.Update(existing);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            existing.Person = person;
            existing.Unit = unit;
            return ApiResponse<OrgUnitMembershipResponse>.Ok(MapUnitMembership(existing), "Member added");
        }
        if (existing is not null)
        {
            existing.RoleLabel = NormalizeOptional(request.RoleLabel);
            existing.Notes = NormalizeOptional(request.Notes);
            existing.DateUpdated = DateTime.UtcNow;
            existing.UpdatedBy = SystemActor;
            unitOfWork.Update(existing);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            existing.Person = person;
            existing.Unit = unit;
            return ApiResponse<OrgUnitMembershipResponse>.Ok(MapUnitMembership(existing), "Member updated");
        }

        if (await GroupCapacity.IsFullAsync(unitOfWork, unit, cancellationToken))
        {
            var message = GroupCapacity.FullMessage(unit);
            return ApiResponse<OrgUnitMembershipResponse>.Failed(
                StatusCodes.Status409Conflict,
                message,
                [new ApiError("GroupFull", message, nameof(request.PersonId))]);
        }

        var entity = new OrgUnitMembership
        {
            BusinessId = business.Id,
            UnitId = unitId,
            PersonId = request.PersonId,
            RoleLabel = NormalizeOptional(request.RoleLabel),
            Notes = NormalizeOptional(request.Notes),
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow,
            Person = person,
            Unit = unit
        };
        await unitOfWork.CreateAsync(entity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var unitHref = unit.Kind switch
        {
            OrgUnitKind.Group => "/groups",
            OrgUnitKind.Programme => "/programmes",
            OrgUnitKind.Class => "/classes",
            _ => "/departments"
        };
        await RecordCreatedAsync(
            userId,
            business.Id,
            nameof(OrgUnitMembership),
            entity.Id,
            "Member added",
            $"{person.FullName} was added to {unit.Name}.",
            unitHref,
            cancellationToken);

        await EmailSafelyAsync(() => orgEmails.ProgrammeAssignedAsync(business, unit, person, entity.RoleLabel, cancellationToken));

        return ApiResponse<OrgUnitMembershipResponse>.Created(MapUnitMembership(entity), "Member added");
    }

    public Task<ApiResponse<object>> RemoveUnitMemberAsync(
        long userId, long membershipId, CancellationToken cancellationToken = default) =>
        SoftDeleteAsync<OrgUnitMembership>(userId, membershipId, "Unit member", nameof(OrgUnitMembership), cancellationToken);

    public Task<ApiResponse<PagedResponse<OrgEventResponse>>> ListEventsAsync(
        long userId, PagedQueryRequest request, OrgEventKind? kind, CancellationToken cancellationToken = default) =>
        ListAsync(userId, request, async (businessId, page, size, search, ct) =>
        {
            await ExpirePastEventsAsync(businessId, ct);

            var query = unitOfWork.Query<OrgEvent>().Where(x => x.BusinessId == businessId && !x.IsDeleted);
            if (kind.HasValue) query = query.Where(x => x.Kind == kind.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                query = query.Where(x => x.Title.ToLower().Contains(term));
            }

            var total = await query.CountAsync(ct);
            var rows = await query.OrderByDescending(x => x.StartsAtUtc)
                .Skip((page - 1) * size).Take(size)
                .Select(x => new
                {
                    Event = x,
                    AttendanceCount = x.Attendance.Count(a => !a.IsDeleted && a.Present),
                    AssignmentCount = x.Assignments.Count(a => !a.IsDeleted)
                })
                .ToListAsync(ct);

            var items = rows.Select(x => MapEvent(x.Event, x.AttendanceCount, x.AssignmentCount)).ToList();
            return (total, (IReadOnlyCollection<OrgEventResponse>)items);
        }, cancellationToken);

    public async Task<ApiResponse<OrgEventResponse>> CreateEventAsync(long userId, CreateOrgEventRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgEventResponse>(userId, OrgPermissionNames.Create, cancellationToken);
        if (accessError is not null) return accessError;

        var (meetingUrl, recipients, meetingError) = await ReadMeetingAsync<OrgEventResponse>(business.Id, request.MeetingUrl, request.RecipientPersonIds, cancellationToken);
        if (meetingError is not null) return meetingError;
        var (staffRecipients, staffError) = await ReadStaffRecipientsAsync<OrgEventResponse>(business.Id, request.RecipientStaffIds, cancellationToken);
        if (staffError is not null) return staffError;
        var sendTimeError = EventSendTimeError<OrgEventResponse>(request.NotifyAtUtc, DateTime.SpecifyKind(request.StartsAtUtc, DateTimeKind.Utc), current: null);
        if (sendTimeError is not null) return sendTimeError;

        var entity = new OrgEvent
        {
            BusinessId = business.Id,
            Title = request.Title.Trim(),
            Kind = request.Kind,
            StartsAtUtc = DateTime.SpecifyKind(request.StartsAtUtc, DateTimeKind.Utc),
            EndsAtUtc = request.EndsAtUtc.HasValue ? DateTime.SpecifyKind(request.EndsAtUtc.Value, DateTimeKind.Utc) : null,
            Location = NormalizeOptional(request.Location),
            Status = ResolveEventStatus(
                request.Status == default ? OrgEventStatus.Scheduled : request.Status,
                DateTime.SpecifyKind(request.StartsAtUtc, DateTimeKind.Utc),
                request.EndsAtUtc.HasValue ? DateTime.SpecifyKind(request.EndsAtUtc.Value, DateTimeKind.Utc) : null),
            Notes = NormalizeOptional(request.Notes),
            MeetingUrl = meetingUrl,
            RecipientPersonIds = recipients,
            RecipientStaffIds = staffRecipients,
            NoticeAtUtc = FutureUtc(request.NotifyAtUtc),
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow
        };
        await unitOfWork.CreateAsync(entity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await RecordCreatedAsync(
            userId,
            business.Id,
            nameof(OrgEvent),
            entity.Id,
            $"{entity.Kind} scheduled",
            $"{entity.Title} was added to your calendar.",
            entity.Kind == OrgEventKind.Meeting ? "/meetings" : "/events",
            cancellationToken);

        // Scheduled: the email scheduler sends it when it's due.
        if (entity.NoticeAtUtc is null)
        {
            await EmailSafelyAsync(() => orgEmails.EventNoticeAsync(business, entity, isReminder: false, cancellationToken));
        }

        return ApiResponse<OrgEventResponse>.Created(MapEvent(entity, 0, 0), "Event created");
    }

    public async Task<ApiResponse<OrgEventResponse>> UpdateEventAsync(long userId, long id, UpdateOrgEventRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgEventResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (accessError is not null) return accessError;

        var entity = await unitOfWork.Query<OrgEvent>()
            .Include(x => x.Attendance)
            .Include(x => x.Assignments)
            .FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (entity is null) return NotFoundEntity<OrgEventResponse>("Event");

        var (meetingUrl, recipients, meetingError) = await ReadMeetingAsync<OrgEventResponse>(business.Id, request.MeetingUrl, request.RecipientPersonIds, cancellationToken);
        if (meetingError is not null) return meetingError;
        var (staffRecipients, staffError) = await ReadStaffRecipientsAsync<OrgEventResponse>(business.Id, request.RecipientStaffIds, cancellationToken);
        if (staffError is not null) return staffError;
        var sendTimeError = EventSendTimeError<OrgEventResponse>(request.NotifyAtUtc, DateTime.SpecifyKind(request.StartsAtUtc, DateTimeKind.Utc), entity.NoticeAtUtc);
        if (sendTimeError is not null) return sendTimeError;
        var linkChanged = !string.Equals(entity.MeetingUrl, meetingUrl, StringComparison.Ordinal);
        var timeChanged = entity.StartsAtUtc != DateTime.SpecifyKind(request.StartsAtUtc, DateTimeKind.Utc);

        entity.Title = request.Title.Trim();
        entity.Kind = request.Kind;
        entity.StartsAtUtc = DateTime.SpecifyKind(request.StartsAtUtc, DateTimeKind.Utc);
        entity.EndsAtUtc = request.EndsAtUtc.HasValue ? DateTime.SpecifyKind(request.EndsAtUtc.Value, DateTimeKind.Utc) : null;
        entity.Location = NormalizeOptional(request.Location);
        var wasScheduled = entity.Status == OrgEventStatus.Scheduled;
        var requestedStatus = request.Status == default ? entity.Status : request.Status;
        entity.Status = ResolveEventStatus(requestedStatus, entity.StartsAtUtc, entity.EndsAtUtc);
        entity.Notes = NormalizeOptional(request.Notes);
        entity.MeetingUrl = meetingUrl;
        entity.RecipientPersonIds = recipients;
        entity.RecipientStaffIds = staffRecipients;
        entity.NoticeAtUtc = FutureUtc(request.NotifyAtUtc);
        entity.DateUpdated = DateTime.UtcNow;
        entity.UpdatedBy = SystemActor;
        unitOfWork.Update(entity);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await AuditAsync(
            userId,
            business.Id,
            AuditAction.OrgEntityUpdated,
            nameof(OrgEvent),
            entity.Id,
            $"{entity.Title} was updated.",
            cancellationToken);
        if (entity.NoticeAtUtc is not null)
        {
            // Scheduled: everything goes out together when it's due.
        }
        else if (!wasScheduled && entity.Status == OrgEventStatus.Scheduled)
        {
            await EmailSafelyAsync(() => orgEmails.EventNoticeAsync(business, entity, isReminder: false, cancellationToken));
        }
        else if (entity.Status == OrgEventStatus.Scheduled && (request.NotifyAgain || linkChanged || timeChanged))
        {
            await EmailSafelyAsync(() => orgEmails.EventUpdatedAsync(business, entity, cancellationToken));
        }
        else if (entity.Status == OrgEventStatus.Scheduled)
        {
            // People newly added to the list hear about it; everyone else was told already.
            await EmailSafelyAsync(() => orgEmails.EventNoticeAsync(business, entity, isReminder: false, cancellationToken));
        }

        return ApiResponse<OrgEventResponse>.Ok(
            MapEvent(
                entity,
                entity.Attendance.Count(a => !a.IsDeleted && a.Present),
                entity.Assignments.Count(a => !a.IsDeleted)),
            "Event updated");
    }

    public Task<ApiResponse<object>> DeleteEventAsync(long userId, long id, CancellationToken cancellationToken = default) =>
        SoftDeleteAsync<OrgEvent>(userId, id, "Event", nameof(OrgEvent), cancellationToken);

    public async Task<ApiResponse<IReadOnlyCollection<OrgAttendanceResponse>>> ListAttendanceAsync(
        long userId, long eventId, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<IReadOnlyCollection<OrgAttendanceResponse>>(userId, OrgPermissionNames.View, cancellationToken);
        if (accessError is not null) return accessError;

        var exists = await unitOfWork.Query<OrgEvent>()
            .AnyAsync(x => x.Id == eventId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (!exists) return NotFoundEntity<IReadOnlyCollection<OrgAttendanceResponse>>("Event");

        var rows = await unitOfWork.Query<OrgAttendance>()
            .Include(x => x.Person)
            .Where(x => x.EventId == eventId && x.BusinessId == business.Id && !x.IsDeleted)
            .OrderByDescending(x => x.Id)
            .ToListAsync(cancellationToken);

        IReadOnlyCollection<OrgAttendanceResponse> items = rows.Select(MapAttendance).ToList();
        return ApiResponse<IReadOnlyCollection<OrgAttendanceResponse>>.Ok(items);
    }

    public async Task<ApiResponse<OrgAttendanceResponse>> RecordAttendanceAsync(
        long userId, long eventId, CreateOrgAttendanceRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgAttendanceResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (accessError is not null) return accessError;

        await ExpirePastEventsAsync(business.Id, cancellationToken);

        var orgEvent = await unitOfWork.Query<OrgEvent>()
            .FirstOrDefaultAsync(x => x.Id == eventId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (orgEvent is null) return NotFoundEntity<OrgAttendanceResponse>("Event");
        if (orgEvent.Status is OrgEventStatus.Completed or OrgEventStatus.Cancelled)
        {
            var message = orgEvent.Status == OrgEventStatus.Cancelled
                ? "This event is cancelled — attendance cannot be changed."
                : "This event has ended — attendance cannot be changed.";
            return ApiResponse<OrgAttendanceResponse>.Failed(
                StatusCodes.Status409Conflict,
                message,
                [new ApiError("EventClosed", message, "status")]);
        }

        var person = await unitOfWork.Query<OrgPerson>()
            .FirstOrDefaultAsync(x => x.Id == request.PersonId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (person is null) return NotFoundEntity<OrgAttendanceResponse>("Person");

        var existing = await unitOfWork.Query<OrgAttendance>()
            .FirstOrDefaultAsync(x => x.EventId == eventId && x.PersonId == request.PersonId && !x.IsDeleted, cancellationToken);

        if (existing is not null)
        {
            existing.Present = request.Present;
            existing.Notes = NormalizeOptional(request.Notes);
            existing.DateUpdated = DateTime.UtcNow;
            existing.UpdatedBy = SystemActor;
            unitOfWork.Update(existing);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            existing.Person = person;
            return ApiResponse<OrgAttendanceResponse>.Ok(MapAttendance(existing), "Attendance updated");
        }

        var entity = new OrgAttendance
        {
            BusinessId = business.Id,
            EventId = eventId,
            PersonId = request.PersonId,
            Present = request.Present,
            Notes = NormalizeOptional(request.Notes),
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow,
            Person = person
        };
        await unitOfWork.CreateAsync(entity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ApiResponse<OrgAttendanceResponse>.Created(MapAttendance(entity), "Attendance recorded");
    }

    public async Task<ApiResponse<IReadOnlyCollection<OrgEventAssignmentResponse>>> ListEventAssignmentsAsync(
        long userId, long eventId, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<IReadOnlyCollection<OrgEventAssignmentResponse>>(userId, OrgPermissionNames.View, cancellationToken);
        if (accessError is not null) return accessError;

        var exists = await unitOfWork.Query<OrgEvent>()
            .AnyAsync(x => x.Id == eventId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (!exists) return NotFoundEntity<IReadOnlyCollection<OrgEventAssignmentResponse>>("Event");

        var rows = await unitOfWork.Query<OrgEventAssignment>()
            .Include(x => x.Person)
            .Include(x => x.Event)
            .Where(x => x.EventId == eventId && x.BusinessId == business.Id && !x.IsDeleted)
            .OrderByDescending(x => x.Id)
            .ToListAsync(cancellationToken);

        IReadOnlyCollection<OrgEventAssignmentResponse> items = rows.Select(MapAssignment).ToList();
        return ApiResponse<IReadOnlyCollection<OrgEventAssignmentResponse>>.Ok(items);
    }

    public async Task<ApiResponse<OrgEventAssignmentResponse>> AssignToEventAsync(
        long userId, long eventId, CreateOrgEventAssignmentRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgEventAssignmentResponse>(userId, OrgPermissionNames.Create, cancellationToken);
        if (accessError is not null) return accessError;

        var orgEvent = await unitOfWork.Query<OrgEvent>()
            .FirstOrDefaultAsync(x => x.Id == eventId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (orgEvent is null) return NotFoundEntity<OrgEventAssignmentResponse>("Event");

        var person = await unitOfWork.Query<OrgPerson>()
            .FirstOrDefaultAsync(x => x.Id == request.PersonId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (person is null) return NotFoundEntity<OrgEventAssignmentResponse>("Person");

        var existing = await unitOfWork.Query<OrgEventAssignment>()
            .FirstOrDefaultAsync(x => x.EventId == eventId && x.PersonId == request.PersonId && !x.IsDeleted, cancellationToken);
        if (existing is not null)
        {
            existing.Duty = NormalizeOptional(request.Duty);
            existing.Notes = NormalizeOptional(request.Notes);
            existing.DateUpdated = DateTime.UtcNow;
            existing.UpdatedBy = SystemActor;
            unitOfWork.Update(existing);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            existing.Person = person;
            existing.Event = orgEvent;
            return ApiResponse<OrgEventAssignmentResponse>.Ok(MapAssignment(existing), "Assignment updated");
        }

        var entity = new OrgEventAssignment
        {
            BusinessId = business.Id,
            EventId = eventId,
            PersonId = request.PersonId,
            Duty = NormalizeOptional(request.Duty),
            Notes = NormalizeOptional(request.Notes),
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow,
            Person = person,
            Event = orgEvent
        };
        await unitOfWork.CreateAsync(entity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await RecordCreatedAsync(
            userId,
            business.Id,
            nameof(OrgEventAssignment),
            entity.Id,
            "Volunteer assigned",
            $"{person.FullName} was assigned to {orgEvent.Title}.",
            "/events",
            cancellationToken);

        await EmailSafelyAsync(() => orgEmails.VolunteerDutyAsync(business, orgEvent, person, entity.Duty, isReminder: false, cancellationToken));

        return ApiResponse<OrgEventAssignmentResponse>.Created(MapAssignment(entity), "Volunteer assigned");
    }

    public Task<ApiResponse<object>> UnassignFromEventAsync(
        long userId, long assignmentId, CancellationToken cancellationToken = default) =>
        SoftDeleteAsync<OrgEventAssignment>(userId, assignmentId, "Assignment", nameof(OrgEventAssignment), cancellationToken);

    public async Task<ApiResponse<IReadOnlyCollection<OrgEventAssignmentResponse>>> ListPersonAssignmentsAsync(
        long userId, long personId, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<IReadOnlyCollection<OrgEventAssignmentResponse>>(userId, OrgPermissionNames.View, cancellationToken);
        if (accessError is not null) return accessError;

        var exists = await unitOfWork.Query<OrgPerson>()
            .AnyAsync(x => x.Id == personId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (!exists) return NotFoundEntity<IReadOnlyCollection<OrgEventAssignmentResponse>>("Person");

        var rows = await unitOfWork.Query<OrgEventAssignment>()
            .Include(x => x.Person)
            .Include(x => x.Event)
            .Where(x => x.PersonId == personId && x.BusinessId == business.Id && !x.IsDeleted)
            .OrderByDescending(x => x.Id)
            .ToListAsync(cancellationToken);

        IReadOnlyCollection<OrgEventAssignmentResponse> items = rows.Select(MapAssignment).ToList();
        return ApiResponse<IReadOnlyCollection<OrgEventAssignmentResponse>>.Ok(items);
    }

    public Task<ApiResponse<PagedResponse<OrgLedgerEntryResponse>>> ListLedgerAsync(
        long userId, PagedQueryRequest request, OrgLedgerEntryType? entryType, CancellationToken cancellationToken = default) =>
        ListAsync(userId, request, async (businessId, page, size, search, ct) =>
        {
            var query = unitOfWork.Query<OrgLedgerEntry>()
                .Include(x => x.Person)
                .Include(x => x.Event)
                .Include(x => x.Unit)
                .Where(x => x.BusinessId == businessId && !x.IsDeleted);
            if (entryType.HasValue) query = query.Where(x => x.EntryType == entryType.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                query = query.Where(x =>
                    (x.Reference != null && x.Reference.ToLower().Contains(term)) ||
                    (x.Notes != null && x.Notes.ToLower().Contains(term)) ||
                    (x.Person != null && x.Person.FullName.ToLower().Contains(term)));
            }

            var total = await query.CountAsync(ct);
            var rows = await query.OrderByDescending(x => x.OccurredAtUtc)
                .Skip((page - 1) * size).Take(size)
                .ToListAsync(ct);
            var pageIds = rows.Select(x => x.Id).ToList();
            var paystackIds = (await PaystackEntryIds(businessId).Where(id => pageIds.Contains(id)).ToListAsync(ct)).ToHashSet();
            IReadOnlyCollection<OrgLedgerEntryResponse> items = rows.Select(x => MapLedger(x, paystackIds.Contains(x.Id))).ToList();
            return (total, items);
        }, cancellationToken);

    public async Task<ApiResponse<OrgLedgerEntryResponse>> CreateLedgerEntryAsync(
        long userId, CreateOrgLedgerEntryRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgLedgerEntryResponse>(userId, OrgPermissionNames.Create, cancellationToken);
        if (accessError is not null) return accessError;

        if (request.PersonId.HasValue)
        {
            var personExists = await unitOfWork.Query<OrgPerson>()
                .AnyAsync(x => x.Id == request.PersonId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
            if (!personExists) return NotFoundEntity<OrgLedgerEntryResponse>("Person");
        }

        if (request.EventId.HasValue)
        {
            var eventExists = await unitOfWork.Query<OrgEvent>()
                .AnyAsync(x => x.Id == request.EventId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
            if (!eventExists) return NotFoundEntity<OrgLedgerEntryResponse>("Event");
        }

        if (request.UnitId.HasValue)
        {
            var unitExists = await unitOfWork.Query<OrgUnit>()
                .AnyAsync(x => x.Id == request.UnitId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
            if (!unitExists) return NotFoundEntity<OrgLedgerEntryResponse>("Group");
        }

        var entity = new OrgLedgerEntry
        {
            BusinessId = business.Id,
            EntryType = request.EntryType,
            Amount = request.Amount,
            Currency = string.IsNullOrWhiteSpace(request.Currency) ? "NGN" : request.Currency.Trim().ToUpperInvariant(),
            OccurredAtUtc = DateTime.SpecifyKind(request.OccurredAtUtc, DateTimeKind.Utc),
            PersonId = request.PersonId,
            EventId = request.EventId,
            UnitId = request.UnitId,
            Reference = NormalizeOptional(request.Reference),
            Notes = NormalizeOptional(request.Notes),
            Status = request.Status == default ? OrgLedgerEntryStatus.Recorded : request.Status,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow
        };
        await unitOfWork.CreateAsync(entity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        if (entity.PersonId.HasValue)
        {
            entity.Person = await unitOfWork.Query<OrgPerson>().FirstAsync(x => x.Id == entity.PersonId, cancellationToken);
        }
        if (entity.EventId.HasValue)
        {
            entity.Event = await unitOfWork.Query<OrgEvent>().FirstAsync(x => x.Id == entity.EventId, cancellationToken);
        }
        if (entity.UnitId.HasValue)
        {
            entity.Unit = await unitOfWork.Query<OrgUnit>().FirstAsync(x => x.Id == entity.UnitId, cancellationToken);
        }

        var ledgerHref = entity.EntryType switch
        {
            OrgLedgerEntryType.Donation => "/donations",
            OrgLedgerEntryType.Contribution => "/contributions",
            OrgLedgerEntryType.Dues => "/dues",
            OrgLedgerEntryType.Expense => "/expenses",
            OrgLedgerEntryType.Fee => "/fees",
            OrgLedgerEntryType.Purchase => "/purchases",
            _ => "/giving"
        };
        var reference = string.IsNullOrWhiteSpace(entity.Reference)
            ? $"{entity.Currency} {entity.Amount:N0}"
            : entity.Reference;
        await RecordCreatedAsync(
            userId,
            business.Id,
            nameof(OrgLedgerEntry),
            entity.Id,
            $"{entity.EntryType} recorded",
            $"{reference} was saved.",
            ledgerHref,
            cancellationToken);

        await EmailSafelyAsync(() => entity.Status == OrgLedgerEntryStatus.Pending
            ? orgEmails.DuesReminderAsync(business, entity, cancellationToken)
            : orgEmails.PaymentReceiptAsync(business, entity, cancellationToken));

        return ApiResponse<OrgLedgerEntryResponse>.Created(MapLedger(entity), "Ledger entry created");
    }

    public async Task<ApiResponse<OrgLedgerEntryResponse>> RecordInboundGivingByAccountAsync(
        InboundGivingRequest request, CancellationToken cancellationToken = default)
    {
        var accountNumber = request.AccountNumber.Trim();
        if (string.IsNullOrWhiteSpace(accountNumber))
        {
            return ApiResponse<OrgLedgerEntryResponse>.Failed(
                StatusCodes.Status400BadRequest,
                "Account number is required",
                [new ApiError("AccountRequired", "Account number is required", "accountNumber")]);
        }

        var reference = NormalizeOptional(request.Reference);

        // Same Paystack reference twice (webhook retry): answer with what we did the first time.
        if (reference is not null)
        {
            var seen = await unitOfWork.Query<InboundTransfer>()
                .Include(x => x.LedgerEntry)
                .FirstOrDefaultAsync(x => x.Reference == reference && !x.IsDeleted, cancellationToken);
            if (seen is not null)
            {
                return seen.LedgerEntry is not null
                    ? ApiResponse<OrgLedgerEntryResponse>.Ok(MapLedger(seen.LedgerEntry), "Transfer already recorded")
                    : ApiResponse<OrgLedgerEntryResponse>.Ok(null!, "Transfer already logged as unmatched");
            }
        }

        var bankAccount = await unitOfWork.Query<BusinessBankAccount>()
            .FirstOrDefaultAsync(
                x => x.AccountNumber == accountNumber && !x.IsDeleted,
                cancellationToken);

        var occurredAt = request.OccurredAtUtc.HasValue
            ? DateTime.SpecifyKind(request.OccurredAtUtc.Value, DateTimeKind.Utc)
            : DateTime.UtcNow;
        var currency = string.IsNullOrWhiteSpace(request.Currency) ? "NGN" : request.Currency.Trim().ToUpperInvariant();
        var fee = Math.Clamp(request.Fee, 0m, request.Amount);

        InboundTransfer? log = reference is null
            ? null
            : new InboundTransfer
            {
                Reference = reference,
                AccountNumber = accountNumber,
                Amount = request.Amount,
                Fee = fee,
                NetAmount = request.Amount - fee,
                Currency = currency,
                ReceivedAtUtc = occurredAt,
                Channel = NormalizeOptional(request.Channel),
                SenderName = NormalizeOptional(request.SenderName),
                SenderBank = NormalizeOptional(request.SenderBank),
                SenderAccountNumber = NormalizeOptional(request.SenderAccountNumber),
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = DateTime.UtcNow,
            };

        // No live account to put it against: keep it for an admin to assign, and answer 202 so
        // Paystack stops retrying (a retry can't make it match).
        if (bankAccount is null || !bankAccount.IsActive)
        {
            if (log is null)
            {
                return bankAccount is null
                    ? NotFoundEntity<OrgLedgerEntryResponse>("Virtual account")
                    : ApiResponse<OrgLedgerEntryResponse>.Failed(
                        StatusCodes.Status400BadRequest,
                        "Virtual account is inactive",
                        [new ApiError("AccountInactive", "This virtual account has been deactivated", "accountNumber")]);
            }

            log.Status = InboundTransferStatus.Unmatched;
            log.BusinessId = bankAccount?.BusinessId;
            log.BankAccountId = bankAccount?.Id;
            log.Note = bankAccount is null
                ? "No virtual account has this number."
                : "The virtual account was switched off when the money arrived.";
            await unitOfWork.CreateAsync(log, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return new ApiResponse<OrgLedgerEntryResponse>
            {
                Success = true,
                StatusCode = StatusCodes.Status202Accepted,
                Message = "Transfer logged as unmatched for review",
            };
        }

        var entryType = ResolveInboundLedgerType(bankAccount.SortCode);
        var (activityHref, activityLabel) = InboundActivity(entryType);

        // Transfers from before the log existed were only de-duplicated on the ledger.
        if (reference is not null && log is null)
        {
            var existing = await unitOfWork.Query<OrgLedgerEntry>()
                .FirstOrDefaultAsync(
                    x => x.BusinessId == bankAccount.BusinessId && !x.IsDeleted && x.Reference == reference,
                    cancellationToken);
            if (existing is not null)
                return ApiResponse<OrgLedgerEntryResponse>.Ok(MapLedger(existing), $"{activityLabel} already recorded");
        }

        var entity = new OrgLedgerEntry
        {
            BusinessId = bankAccount.BusinessId,
            EntryType = entryType,
            Amount = request.Amount,
            Currency = currency,
            OccurredAtUtc = occurredAt,
            UnitId = bankAccount.UnitId,
            EventId = bankAccount.EventId,
            Reference = reference ?? $"Paystack {accountNumber}",
            Notes = NormalizeOptional(request.Notes) ?? "Bank transfer to your account number",
            Status = OrgLedgerEntryStatus.Recorded,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow
        };
        await unitOfWork.CreateAsync(entity, cancellationToken);

        if (log is not null)
        {
            log.Status = InboundTransferStatus.Matched;
            log.BusinessId = bankAccount.BusinessId;
            log.BankAccountId = bankAccount.Id;
            log.LedgerEntry = entity;
            await unitOfWork.CreateAsync(log, cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        var ownerUserId = await unitOfWork.Query<Business>()
            .Where(x => x.Id == bankAccount.BusinessId && !x.IsDeleted)
            .Select(x => x.UserId)
            .FirstOrDefaultAsync(cancellationToken);

        await RecordCreatedAsync(
            ownerUserId,
            bankAccount.BusinessId,
            nameof(OrgLedgerEntry),
            entity.Id,
            $"{activityLabel} recorded",
            $"{entity.Currency} {entity.Amount:N0} received via virtual account.",
            activityHref,
            cancellationToken);

        return ApiResponse<OrgLedgerEntryResponse>.Created(MapLedger(entity), $"Inbound {activityLabel.ToLowerInvariant()} recorded");
    }

    /// <summary>The page and label a virtual-account transfer shows under, by ledger type.</summary>
    internal static (string Href, string Label) InboundActivity(OrgLedgerEntryType type) => type switch
    {
        OrgLedgerEntryType.Dues => ("/dues", "Dues"),
        OrgLedgerEntryType.Donation => ("/donations", "Donation"),
        OrgLedgerEntryType.Contribution => ("/contributions", "Contribution"),
        _ => ("/giving", "Giving"),
    };

    internal static OrgLedgerEntryType ResolveInboundLedgerType(string? sortCode)
    {
        var sort = (sortCode ?? string.Empty).Trim().ToLowerInvariant();
        return sort switch
        {
            "paystack-dva-dues" => OrgLedgerEntryType.Dues,
            "paystack-dva-donation" => OrgLedgerEntryType.Donation,
            "paystack-dva-contribution" => OrgLedgerEntryType.Contribution,
            _ => OrgLedgerEntryType.Giving,
        };
    }

    public async Task<ApiResponse<OrgLedgerEntryResponse>> UpdateLedgerEntryAsync(
        long userId, long id, UpdateOrgLedgerEntryRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgLedgerEntryResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (accessError is not null) return accessError;

        var entity = await unitOfWork.Query<OrgLedgerEntry>()
            .Include(x => x.Person)
            .Include(x => x.Event)
            .Include(x => x.Unit)
            .FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (entity is null) return NotFoundEntity<OrgLedgerEntryResponse>("Ledger entry");

        var locked = await RefuseIfPaystackEntryAsync<OrgLedgerEntryResponse>(business.Id, entity.Id, "edited", cancellationToken);
        if (locked is not null) return locked;

        if (request.EventId.HasValue)
        {
            var eventExists = await unitOfWork.Query<OrgEvent>()
                .AnyAsync(x => x.Id == request.EventId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
            if (!eventExists) return NotFoundEntity<OrgLedgerEntryResponse>("Event");
        }

        if (request.UnitId.HasValue)
        {
            var unitExists = await unitOfWork.Query<OrgUnit>()
                .AnyAsync(x => x.Id == request.UnitId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
            if (!unitExists) return NotFoundEntity<OrgLedgerEntryResponse>("Group");
        }

        entity.EntryType = request.EntryType;
        entity.Amount = request.Amount;
        entity.Currency = string.IsNullOrWhiteSpace(request.Currency) ? entity.Currency : request.Currency.Trim().ToUpperInvariant();
        entity.OccurredAtUtc = DateTime.SpecifyKind(request.OccurredAtUtc, DateTimeKind.Utc);
        entity.PersonId = request.PersonId;
        entity.EventId = request.EventId;
        entity.UnitId = request.UnitId;
        entity.Reference = NormalizeOptional(request.Reference);
        entity.Notes = NormalizeOptional(request.Notes);
        var wasRecorded = entity.Status == OrgLedgerEntryStatus.Recorded;
        entity.Status = request.Status == default ? entity.Status : request.Status;
        entity.DateUpdated = DateTime.UtcNow;
        entity.UpdatedBy = SystemActor;
        unitOfWork.Update(entity);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (!wasRecorded && entity.Status == OrgLedgerEntryStatus.Recorded)
        {
            await EmailSafelyAsync(() => orgEmails.PaymentReceiptAsync(business, entity, cancellationToken));
        }
        await AuditAsync(
            userId,
            business.Id,
            AuditAction.OrgEntityUpdated,
            nameof(OrgLedgerEntry),
            entity.Id,
            $"{entity.EntryType} entry was updated.",
            cancellationToken);
        return ApiResponse<OrgLedgerEntryResponse>.Ok(MapLedger(entity), "Ledger entry updated");
    }

    public async Task<ApiResponse<object>> DeleteLedgerEntryAsync(long userId, long id, CancellationToken cancellationToken = default)
    {
        var business = await ResolveBusinessAsync(userId, cancellationToken);
        if (business is not null)
        {
            var locked = await RefuseIfPaystackEntryAsync<object>(business.Id, id, "deleted", cancellationToken);
            if (locked is not null) return locked;
        }
        return await SoftDeleteAsync<OrgLedgerEntry>(userId, id, "Ledger entry", nameof(OrgLedgerEntry), cancellationToken);
    }

    /// <summary>
    /// Ledger entries for money Paystack confirmed: donation-link gifts, join-link fees and transfers into
    /// a virtual account. The amount came from Paystack, so the organization must not be able to change it.
    /// </summary>
    private IQueryable<long> PaystackEntryIds(long businessId) =>
        unitOfWork.Query<OrgDonation>()
            .Where(x => x.BusinessId == businessId && x.LedgerEntryId != null)
            .Select(x => x.LedgerEntryId!.Value)
            .Concat(unitOfWork.Query<WorkspaceJoinRequest>()
                .Where(x => x.BusinessId == businessId && x.LedgerEntryId != null)
                .Select(x => x.LedgerEntryId!.Value))
            .Concat(unitOfWork.Query<InboundTransfer>()
                .Where(x => x.BusinessId == businessId && x.LedgerEntryId != null)
                .Select(x => x.LedgerEntryId!.Value));

    private async Task<ApiResponse<T>?> RefuseIfPaystackEntryAsync<T>(
        long businessId, long entryId, string action, CancellationToken cancellationToken)
    {
        if (!await PaystackEntryIds(businessId).AnyAsync(id => id == entryId, cancellationToken)) return null;
        return ApiResponse<T>.Failed(
            StatusCodes.Status409Conflict,
            $"This payment was received online and can't be {action}",
            [new ApiError("PaystackPaymentLocked", $"Payments received online can't be {action}.", "id")]);
    }

    public Task<ApiResponse<PagedResponse<OrgProjectResponse>>> ListProjectsAsync(
        long userId, PagedQueryRequest request, CancellationToken cancellationToken = default) =>
        ListAsync(userId, request, async (businessId, page, size, search, ct) =>
        {
            var query = unitOfWork.Query<OrgProject>()
                .Include(x => x.Unit)
                .Where(x => x.BusinessId == businessId && !x.IsDeleted);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                query = query.Where(x => x.Name.ToLower().Contains(term));
            }

            var total = await query.CountAsync(ct);
            var rows = await query.OrderByDescending(x => x.Id)
                .Skip((page - 1) * size).Take(size)
                .ToListAsync(ct);
            IReadOnlyCollection<OrgProjectResponse> items = rows.Select(MapProject).ToList();
            return (total, items);
        }, cancellationToken);

    public async Task<ApiResponse<OrgProjectResponse>> CreateProjectAsync(
        long userId, CreateOrgProjectRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgProjectResponse>(userId, OrgPermissionNames.Create, cancellationToken);
        if (accessError is not null) return accessError;
        if (ProjectDatesInvalid<OrgProjectResponse>(request.StartDateUtc, request.EndDateUtc) is { } datesInvalid) return datesInvalid;

        if (request.UnitId.HasValue)
        {
            var unitOk = await unitOfWork.Query<OrgUnit>()
                .AnyAsync(x => x.Id == request.UnitId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
            if (!unitOk) return NotFoundEntity<OrgProjectResponse>("Unit");
        }

        var entity = new OrgProject
        {
            BusinessId = business.Id,
            Name = request.Name.Trim(),
            Description = NormalizeOptional(request.Description),
            Status = request.Status,
            UnitId = request.UnitId,
            StartDateUtc = request.StartDateUtc,
            EndDateUtc = request.EndDateUtc,
            CompletedAtUtc = CompletedAt(request.Status, request.CompletedAtUtc, null),
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow
        };
        await unitOfWork.CreateAsync(entity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        if (entity.UnitId.HasValue)
        {
            entity.Unit = await unitOfWork.Query<OrgUnit>().FirstAsync(x => x.Id == entity.UnitId, cancellationToken);
        }

        await RecordCreatedAsync(
            userId,
            business.Id,
            nameof(OrgProject),
            entity.Id,
            "Project added",
            $"{entity.Name} was created.",
            "/projects",
            cancellationToken);

        return ApiResponse<OrgProjectResponse>.Created(MapProject(entity), "Project created");
    }

    public async Task<ApiResponse<OrgProjectResponse>> UpdateProjectAsync(
        long userId, long id, UpdateOrgProjectRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgProjectResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (accessError is not null) return accessError;
        if (ProjectDatesInvalid<OrgProjectResponse>(request.StartDateUtc, request.EndDateUtc) is { } datesInvalid) return datesInvalid;

        var entity = await unitOfWork.Query<OrgProject>()
            .Include(x => x.Unit)
            .FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (entity is null) return NotFoundEntity<OrgProjectResponse>("Project");

        entity.Name = request.Name.Trim();
        entity.Description = NormalizeOptional(request.Description);
        entity.Status = request.Status;
        entity.UnitId = request.UnitId;
        entity.StartDateUtc = request.StartDateUtc;
        entity.EndDateUtc = request.EndDateUtc;
        entity.CompletedAtUtc = CompletedAt(request.Status, request.CompletedAtUtc, entity.CompletedAtUtc);
        entity.DateUpdated = DateTime.UtcNow;
        entity.UpdatedBy = SystemActor;
        unitOfWork.Update(entity);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await AuditAsync(
            userId,
            business.Id,
            AuditAction.OrgEntityUpdated,
            nameof(OrgProject),
            entity.Id,
            $"{entity.Name} was updated.",
            cancellationToken);
        return ApiResponse<OrgProjectResponse>.Ok(MapProject(entity), "Project updated");
    }

    public Task<ApiResponse<object>> DeleteProjectAsync(long userId, long id, CancellationToken cancellationToken = default) =>
        SoftDeleteAsync<OrgProject>(userId, id, "Project", nameof(OrgProject), cancellationToken);

    public Task<ApiResponse<PagedResponse<OrgAnnouncementResponse>>> ListAnnouncementsAsync(
        long userId, PagedQueryRequest request, CancellationToken cancellationToken = default) =>
        ListAsync(userId, request, async (businessId, page, size, search, ct) =>
        {
            var query = unitOfWork.Query<OrgAnnouncement>().Where(x => x.BusinessId == businessId && !x.IsDeleted);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                query = query.Where(x => x.Title.ToLower().Contains(term) || x.Body.ToLower().Contains(term));
            }

            var total = await query.CountAsync(ct);
            var rows = await query.OrderByDescending(x => x.PublishedAtUtc)
                .Skip((page - 1) * size).Take(size)
                .ToListAsync(ct);
            IReadOnlyCollection<OrgAnnouncementResponse> items = rows.Select(MapAnnouncement).ToList();
            return (total, items);
        }, cancellationToken);

    public async Task<ApiResponse<OrgAnnouncementResponse>> CreateAnnouncementAsync(
        long userId, CreateOrgAnnouncementRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgAnnouncementResponse>(userId, OrgPermissionNames.Create, cancellationToken);
        if (accessError is not null) return accessError;
        if (request.EmailMembers && PastSendTimeError<OrgAnnouncementResponse>(request.EmailAtUtc, current: null, "emailAtUtc") is { } pastError)
        {
            return pastError;
        }
        var (recipients, recipientError) = await AnnouncementRecipientsAsync<OrgAnnouncementResponse>(
            business.Id, request.RecipientUnitId, request.RecipientPersonIds, cancellationToken);
        if (recipientError is not null) return recipientError;

        var entity = new OrgAnnouncement
        {
            BusinessId = business.Id,
            Title = request.Title.Trim(),
            Body = request.Body.Trim(),
            PublishedAtUtc = request.PublishedAtUtc.HasValue
                ? DateTime.SpecifyKind(request.PublishedAtUtc.Value, DateTimeKind.Utc)
                : DateTime.UtcNow,
            Status = request.Status == default ? OrgAnnouncementStatus.Published : request.Status,
            Category = request.Category == default ? OrgAnnouncementCategory.General : request.Category,
            RecipientUnitId = recipients.UnitId,
            RecipientPersonIds = recipients.PersonIds,
            EmailAtUtc = request.EmailMembers ? FutureUtc(request.EmailAtUtc) : null,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow
        };
        await unitOfWork.CreateAsync(entity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await RecordCreatedAsync(
            userId,
            business.Id,
            nameof(OrgAnnouncement),
            entity.Id,
            "Announcement published",
            entity.Title,
            "/communication",
            cancellationToken);

        var emailed = 0;
        if (request.EmailMembers && entity.Status == OrgAnnouncementStatus.Published && entity.EmailAtUtc is null)
        {
            await EmailSafelyAsync(async () => emailed = await orgEmails.AnnouncementAsync(business, entity, cancellationToken));
        }

        return ApiResponse<OrgAnnouncementResponse>.Created(
            MapAnnouncement(entity),
            entity.EmailAtUtc is not null ? "Announcement saved. The email will go out at the time you set."
            : emailed > 0 ? $"Announcement published and emailed to {emailed} {(emailed == 1 ? "person" : "people")}" : "Announcement created");
    }

    public async Task<ApiResponse<OrgAnnouncementResponse>> UpdateAnnouncementAsync(
        long userId, long id, UpdateOrgAnnouncementRequest request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgAnnouncementResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (accessError is not null) return accessError;

        var entity = await unitOfWork.Query<OrgAnnouncement>()
            .FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (entity is null) return NotFoundEntity<OrgAnnouncementResponse>("Announcement");
        if (request.EmailMembers && PastSendTimeError<OrgAnnouncementResponse>(request.EmailAtUtc, entity.EmailAtUtc, "emailAtUtc") is { } pastError)
        {
            return pastError;
        }
        var (recipients, recipientError) = await AnnouncementRecipientsAsync<OrgAnnouncementResponse>(
            business.Id, request.RecipientUnitId, request.RecipientPersonIds, cancellationToken);
        if (recipientError is not null) return recipientError;

        entity.Title = request.Title.Trim();
        entity.Body = request.Body.Trim();
        if (request.PublishedAtUtc.HasValue)
        {
            entity.PublishedAtUtc = DateTime.SpecifyKind(request.PublishedAtUtc.Value, DateTimeKind.Utc);
        }
        entity.Status = request.Status == default ? entity.Status : request.Status;
        entity.Category = request.Category == default ? entity.Category : request.Category;
        entity.RecipientUnitId = recipients.UnitId;
        entity.RecipientPersonIds = recipients.PersonIds;
        entity.EmailAtUtc = request.EmailMembers ? FutureUtc(request.EmailAtUtc) : null;
        entity.DateUpdated = DateTime.UtcNow;
        entity.UpdatedBy = SystemActor;
        unitOfWork.Update(entity);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await AuditAsync(
            userId,
            business.Id,
            AuditAction.OrgEntityUpdated,
            nameof(OrgAnnouncement),
            entity.Id,
            $"{entity.Title} was updated.",
            cancellationToken);
        var emailed = 0;
        if (request.EmailMembers && entity.Status == OrgAnnouncementStatus.Published && entity.EmailAtUtc is null)
        {
            // Only people who haven't had it yet.
            await EmailSafelyAsync(async () => emailed = await orgEmails.AnnouncementAsync(business, entity, cancellationToken));
        }

        return ApiResponse<OrgAnnouncementResponse>.Ok(
            MapAnnouncement(entity),
            emailed > 0 ? $"Announcement updated and emailed to {emailed} {(emailed == 1 ? "person" : "people")}" : "Announcement updated");
    }

    /// <summary>Checks the chosen unit and people belong to this workspace, and stores the people as a list.</summary>
    private async Task<((long? UnitId, string? PersonIds) Value, ApiResponse<T>? Error)> AnnouncementRecipientsAsync<T>(
        long businessId, long? unitId, IReadOnlyCollection<long>? personIds, CancellationToken cancellationToken)
    {
        if (unitId is { } id)
        {
            var unitExists = await unitOfWork.Query<OrgUnit>()
                .AnyAsync(x => x.Id == id && x.BusinessId == businessId && !x.IsDeleted, cancellationToken);
            if (!unitExists)
            {
                return ((null, null), ApiResponse<T>.Failed(StatusCodes.Status400BadRequest, "Pick one of your programmes or groups.",
                    [new ApiError("InvalidRecipients", "Pick one of your programmes or groups.", "recipientUnitId")]));
            }
        }

        var ids = (personIds ?? []).Where(x => x > 0).Distinct().ToList();
        if (ids.Count > 0)
        {
            var found = await unitOfWork.Query<OrgPerson>()
                .CountAsync(x => ids.Contains(x.Id) && x.BusinessId == businessId && !x.IsDeleted, cancellationToken);
            if (found != ids.Count)
            {
                return ((null, null), ApiResponse<T>.Failed(StatusCodes.Status400BadRequest, "Pick people from your organization.",
                    [new ApiError("InvalidRecipients", "Pick people from your organization.", "recipientPersonIds")]));
            }
        }

        return ((unitId, ids.Count > 0 ? string.Join(',', ids) : null), null);
    }

    public Task<ApiResponse<object>> DeleteAnnouncementAsync(long userId, long id, CancellationToken cancellationToken = default) =>
        SoftDeleteAsync<OrgAnnouncement>(userId, id, "Announcement", nameof(OrgAnnouncement), cancellationToken);

    public async Task<ApiResponse<OrgEmailSettings>> GetEmailSettingsAsync(long userId, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgEmailSettings>(userId, OrgPermissionNames.View, cancellationToken);
        if (accessError is not null) return accessError;
        return ApiResponse<OrgEmailSettings>.Ok(OrgEmailSettings.Parse(business.MemberEmailSettingsJson));
    }

    public async Task<ApiResponse<OrgEmailSettings>> UpdateEmailSettingsAsync(
        long userId, OrgEmailSettings request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgEmailSettings>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (accessError is not null) return accessError;

        business.MemberEmailSettingsJson = request.ToJson();
        business.DateUpdated = DateTime.UtcNow;
        business.UpdatedBy = userId.ToString();
        unitOfWork.Update(business);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await AuditAsync(
            userId,
            business.Id,
            AuditAction.OrgEntityUpdated,
            nameof(Business),
            business.Id,
            "Member email settings were updated.",
            cancellationToken);
        return ApiResponse<OrgEmailSettings>.Ok(request, "Email settings saved");
    }

    public async Task<ApiResponse<OrgDuesSchedulesResponse>> GetDuesSchedulesAsync(long userId, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgDuesSchedulesResponse>(userId, OrgPermissionNames.View, cancellationToken);
        if (accessError is not null) return accessError;
        return ApiResponse<OrgDuesSchedulesResponse>.Ok(
            await MapDuesSchedulesAsync(business.Id, OrgDuesSchedule.ParseAll(business.DuesScheduleJson), cancellationToken));
    }

    public async Task<ApiResponse<OrgDuesSchedulesResponse>> SaveDuesScheduleAsync(
        long userId, string? id, OrgDuesSchedule request, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgDuesSchedulesResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (accessError is not null) return accessError;

        var error = request.Normalize();
        if (error is not null) return InvalidDuesSchedule(error);

        var schedules = OrgDuesSchedule.ParseAll(business.DuesScheduleJson);
        var previous = id is null ? null : schedules.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
        if (id is not null && previous is null)
        {
            return ApiResponse<OrgDuesSchedulesResponse>.Failed(StatusCodes.Status404NotFound, "That dues schedule no longer exists.",
                [new ApiError("DuesScheduleNotFound", "That dues schedule no longer exists.", null)]);
        }
        if (previous is null && schedules.Count >= OrgDuesSchedule.MaxSchedules)
        {
            return InvalidDuesSchedule($"You can have up to {OrgDuesSchedule.MaxSchedules} recurring dues.");
        }
        // The plan caps how many run at once; paused ones don't count, and one already on can always be changed.
        if (request.Enabled && previous is not { Enabled: true })
        {
            var max = (await PlanLimits.ForBusinessAsync(unitOfWork, business.Id, cancellationToken)).MaxRecurringDues;
            if (max is not null && schedules.Count(s => s.Enabled && s != previous) >= max)
            {
                var message = PlanLimits.RecurringDuesLimitMessage(max.Value);
                return ApiResponse<OrgDuesSchedulesResponse>.Failed(StatusCodes.Status403Forbidden, message,
                    [new ApiError("RecurringDuesLimitExceeded", message, null)]);
            }
        }

        // Each entry's note carries the name, so members can tell their dues apart.
        if (schedules.Any(s => s != previous && string.Equals(s.Name, request.Name, StringComparison.OrdinalIgnoreCase)))
        {
            return InvalidDuesSchedule($"You already have dues called \"{request.Name}\". Give these another name.");
        }

        // Dues only count from the day they're switched on (or re-timed), so nobody is billed for past periods.
        var now = DateTime.UtcNow;
        request.Id = previous?.Id ?? OrgDuesSchedule.NewId(schedules);
        // Only the scheduler clears this, restarting from the moment the plan lets the schedule run again.
        request.StoppedByPlan = request.Enabled && (previous?.StoppedByPlan ?? false);
        request.StartedOnUtc = request.Enabled && previous is { Enabled: true } && !request.TimingDiffersFrom(previous)
            ? previous.StartedOnUtc ?? OrgDuesSchedule.StartOfWatDayUtc(now)
            : request.Enabled ? OrgDuesSchedule.StartOfWatDayUtc(now) : null;
        if (previous is null) schedules.Add(request);
        else schedules[schedules.IndexOf(previous)] = request;

        await SaveDuesSchedulesAsync(userId, business, schedules,
            !request.Enabled
                ? $"Recurring dues \"{request.Name}\" were switched off."
                : $"Recurring dues \"{request.Name}\" {(previous is null ? "added" : "set")}: {request.Currency} {request.Amount:N0} {request.Frequency}.",
            cancellationToken);
        return ApiResponse<OrgDuesSchedulesResponse>.Ok(
            await MapDuesSchedulesAsync(business.Id, schedules, cancellationToken), "Dues schedule saved");
    }

    public async Task<ApiResponse<OrgDuesSchedulesResponse>> DeleteDuesScheduleAsync(long userId, string id, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgDuesSchedulesResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (accessError is not null) return accessError;

        var schedules = OrgDuesSchedule.ParseAll(business.DuesScheduleJson);
        var removed = schedules.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
        if (removed is not null)
        {
            schedules.Remove(removed);
            await SaveDuesSchedulesAsync(userId, business, schedules, $"Recurring dues \"{removed.Name}\" were removed.", cancellationToken);
        }
        return ApiResponse<OrgDuesSchedulesResponse>.Ok(
            await MapDuesSchedulesAsync(business.Id, schedules, cancellationToken), "Dues schedule removed");
    }

    private static ApiResponse<OrgDuesSchedulesResponse> InvalidDuesSchedule(string error) =>
        ApiResponse<OrgDuesSchedulesResponse>.Failed(StatusCodes.Status400BadRequest, error,
            [new ApiError("InvalidDuesSchedule", error, null)]);

    private async Task SaveDuesSchedulesAsync(
        long userId, Business business, List<OrgDuesSchedule> schedules, string auditNote, CancellationToken cancellationToken)
    {
        business.DuesScheduleJson = OrgDuesSchedule.ToJson(schedules);
        business.DateUpdated = DateTime.UtcNow;
        business.UpdatedBy = userId.ToString();
        unitOfWork.Update(business);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await AuditAsync(userId, business.Id, AuditAction.OrgEntityUpdated, nameof(Business), business.Id, auditNote, cancellationToken);
    }

    private async Task<OrgDuesSchedulesResponse> MapDuesSchedulesAsync(
        long businessId, IReadOnlyList<OrgDuesSchedule> schedules, CancellationToken cancellationToken)
    {
        var activeMembers = await unitOfWork.Query<OrgPerson>()
            .CountAsync(p => p.BusinessId == businessId && !p.IsDeleted && p.Role == OrgPersonRole.Member
                             && p.Status == OrgRecordStatus.Active && p.MembershipStatus != OrgMembershipStatus.Pending,
                cancellationToken);
        var limits = await PlanLimits.ForBusinessAsync(unitOfWork, businessId, cancellationToken);
        var running = OrgDuesSchedule.RunningIds(schedules, limits.MaxRecurringDues);
        var now = DateTime.UtcNow;
        return new OrgDuesSchedulesResponse(
            schedules.Select(s => new OrgDuesScheduleResponse(
                s.Id, s.Name, s.Enabled, s.Amount, s.Currency, s.Frequency, s.DayOfWeek, s.DayOfMonth, s.Month,
                running.Contains(s.Id) ? s.NextDueUtc(now) : null,
                s.Enabled && !running.Contains(s.Id))).ToList(),
            activeMembers,
            limits.MaxRecurringDues,
            limits.PlanName);
    }

    public async Task<ApiResponse<OrgMetricsResponse>> GetMetricsAsync(long userId, CancellationToken cancellationToken = default)
    {
        var (business, accessError) = await ResolveForAsync<OrgMetricsResponse>(userId, OrgPermissionNames.View, cancellationToken);
        if (accessError is not null) return accessError;

        var people = unitOfWork.Query<OrgPerson>().Where(x => x.BusinessId == business.Id && !x.IsDeleted);
        var ledger = unitOfWork.Query<OrgLedgerEntry>().Where(x => x.BusinessId == business.Id && !x.IsDeleted);

        var incomeTotal = await ledger
            .Where(x =>
                x.EntryType == OrgLedgerEntryType.Giving ||
                x.EntryType == OrgLedgerEntryType.Donation ||
                x.EntryType == OrgLedgerEntryType.Contribution ||
                x.EntryType == OrgLedgerEntryType.Dues ||
                x.EntryType == OrgLedgerEntryType.Fee)
            .SumAsync(x => (decimal?)x.Amount, cancellationToken) ?? 0m;
        var expenseTotal = await ledger
            .Where(x =>
                x.EntryType == OrgLedgerEntryType.Expense ||
                x.EntryType == OrgLedgerEntryType.Purchase)
            .SumAsync(x => (decimal?)x.Amount, cancellationToken) ?? 0m;

        var metrics = new OrgMetricsResponse
        {
            OrganizationType = business.OrganizationType.ToString(),
            PeopleCount = await people.CountAsync(cancellationToken),
            MembersCount = await people.CountAsync(x => x.Role == OrgPersonRole.Member, cancellationToken),
            VolunteersCount = await people.CountAsync(x => x.Role == OrgPersonRole.Volunteer, cancellationToken),
            BeneficiariesCount = await people.CountAsync(x => x.Role == OrgPersonRole.Beneficiary, cancellationToken),
            ClientsCount = await people.CountAsync(x => x.Role == OrgPersonRole.Client, cancellationToken),
            StudentsCount = await people.CountAsync(x => x.Role == OrgPersonRole.Student, cancellationToken),
            // Staff added under Staff management live in their own table; people tagged Staff count too.
            StaffCount = await people.CountAsync(x => x.Role == OrgPersonRole.Staff, cancellationToken)
                + await unitOfWork.Query<Staff>().CountAsync(x => x.BusinessId == business.Id && !x.IsDeleted, cancellationToken),
            UnitsCount = await unitOfWork.Query<OrgUnit>().CountAsync(x => x.BusinessId == business.Id && !x.IsDeleted, cancellationToken),
            EventsCount = await unitOfWork.Query<OrgEvent>().CountAsync(x => x.BusinessId == business.Id && !x.IsDeleted, cancellationToken),
            ProjectsCount = await unitOfWork.Query<OrgProject>().CountAsync(x => x.BusinessId == business.Id && !x.IsDeleted, cancellationToken),
            AnnouncementsCount = await unitOfWork.Query<OrgAnnouncement>().CountAsync(x => x.BusinessId == business.Id && !x.IsDeleted, cancellationToken),
            IncomeTotal = incomeTotal,
            ExpenseTotal = expenseTotal,
            NetTotal = incomeTotal - expenseTotal,
            Currency = "NGN"
        };

        return ApiResponse<OrgMetricsResponse>.Ok(metrics);
    }

    /// <summary>
    /// Mark Scheduled/Pending events as Completed once their end (or start) time has passed.
    /// </summary>
    private async Task ExpirePastEventsAsync(long businessId, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var overdue = await unitOfWork.Query<OrgEvent>()
            .Where(x =>
                x.BusinessId == businessId &&
                !x.IsDeleted &&
                (x.Status == OrgEventStatus.Scheduled || x.Status == OrgEventStatus.Pending) &&
                ((x.EndsAtUtc ?? x.StartsAtUtc) < now))
            .ToListAsync(cancellationToken);

        if (overdue.Count == 0) return;

        foreach (var entity in overdue)
        {
            entity.Status = OrgEventStatus.Completed;
            entity.DateUpdated = now;
            entity.UpdatedBy = SystemActor;
            unitOfWork.Update(entity);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static OrgEventStatus ResolveEventStatus(
        OrgEventStatus requested,
        DateTime startsAtUtc,
        DateTime? endsAtUtc)
    {
        if (requested is OrgEventStatus.Cancelled or OrgEventStatus.Completed)
        {
            return requested;
        }

        var effectiveEnd = endsAtUtc ?? startsAtUtc;
        if (effectiveEnd < DateTime.UtcNow)
        {
            return OrgEventStatus.Completed;
        }

        return requested == default ? OrgEventStatus.Scheduled : requested;
    }

    private async Task<ApiResponse<PagedResponse<T>>> ListAsync<T>(
        long userId,
        PagedQueryRequest request,
        Func<long, int, int, string?, CancellationToken, Task<(int Total, IReadOnlyCollection<T> Items)>> loader,
        CancellationToken cancellationToken)
    {
        var business = await ResolveBusinessAsync(userId, cancellationToken);
        if (business is null) return NotFoundBusiness<PagedResponse<T>>();

        var denied = await EnsurePermissionAsync<PagedResponse<T>>(userId, business, OrgPermissionNames.View, cancellationToken);
        if (denied is not null) return denied;

        var page = Math.Max(1, request.PageNumber);
        var size = Math.Clamp(request.PageSize, 1, 100);
        var (total, items) = await loader(business.Id, page, size, request.Search, cancellationToken);

        return ApiResponse<PagedResponse<T>>.Ok(new PagedResponse<T>
        {
            PageNumber = page,
            PageSize = size,
            TotalCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)size),
            Items = items
        });
    }

    private async Task<ApiResponse<object>> SoftDeleteAsync<TEntity>(
        long userId, long id, string label, string entityType, CancellationToken cancellationToken)
        where TEntity : BaseEntity
    {
        var business = await ResolveBusinessAsync(userId, cancellationToken);
        if (business is null) return NotFoundBusiness<object>();

        var denied = await EnsurePermissionAsync<object>(userId, business, OrgPermissionNames.Delete, cancellationToken);
        if (denied is not null) return denied;

        var entity = await unitOfWork.Query<TEntity>()
            .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted && EF.Property<long>(x, "BusinessId") == business.Id, cancellationToken);

        if (entity is null) return NotFoundEntity<object>(label);

        entity.IsDeleted = true;
        entity.IsActive = false;
        entity.DateDeleted = DateTime.UtcNow;
        entity.DateUpdated = DateTime.UtcNow;
        entity.UpdatedBy = SystemActor;
        unitOfWork.Update(entity);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await AuditAsync(
            userId,
            business.Id,
            AuditAction.OrgEntityDeleted,
            entityType,
            entity.Id,
            $"{label} was deleted.",
            cancellationToken);

        return ApiResponse<object>.Ok(new { id }, $"{label} deleted");
    }

    /// <summary>Checks the meeting link is a web address and the recipients belong to this workspace.</summary>
    /// <summary>Staff picked to hear about a meeting: they must work for this business.</summary>
    private async Task<(string? Recipients, ApiResponse<T>? Error)> ReadStaffRecipientsAsync<T>(
        long businessId, List<long>? staffIds, CancellationToken cancellationToken)
    {
        var ids = (staffIds ?? []).Where(x => x > 0).Distinct().ToList();
        if (ids.Count == 0) return (null, null);

        var found = await unitOfWork.Query<Staff>()
            .Where(x => ids.Contains(x.Id) && x.BusinessId == businessId && !x.IsDeleted)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        if (found.Count != ids.Count)
        {
            return (null, ApiResponse<T>.Failed(StatusCodes.Status400BadRequest,
                "Some of the staff picked aren't in this workspace",
                [new ApiError("InvalidRecipients", "Staff member not found in this workspace", "recipientStaffIds")]));
        }

        var joined = string.Join(',', found.OrderBy(x => x));
        return joined.Length > 4000
            ? (null, ApiResponse<T>.Failed(StatusCodes.Status400BadRequest,
                "That's too many staff to pick one by one. Leave the list empty to email everyone.",
                [new ApiError("TooManyRecipients", "Too many recipients", "recipientStaffIds")]))
            : (joined, null);
    }

    private async Task<(string? Url, string? Recipients, ApiResponse<T>? Error)> ReadMeetingAsync<T>(
        long businessId, string? meetingUrl, List<long>? recipientIds, CancellationToken cancellationToken)
    {
        string? url = null;
        if (!string.IsNullOrWhiteSpace(meetingUrl))
        {
            if (!Uri.TryCreate(meetingUrl.Trim(), UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                return (null, null, ApiResponse<T>.Failed(StatusCodes.Status400BadRequest,
                    "Paste the full meeting link, starting with https://",
                    [new ApiError("InvalidMeetingUrl", "Meeting link must be an http(s) address", "meetingUrl")]));
            }
            url = uri.ToString();
        }

        var ids = (recipientIds ?? []).Where(x => x > 0).Distinct().ToList();
        if (ids.Count == 0) return (url, null, null);

        var found = await unitOfWork.Query<OrgPerson>()
            .Where(x => ids.Contains(x.Id) && x.BusinessId == businessId && !x.IsDeleted)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        if (found.Count != ids.Count)
        {
            return (null, null, ApiResponse<T>.Failed(StatusCodes.Status400BadRequest,
                "Some of the people picked aren't in this workspace",
                [new ApiError("InvalidRecipients", "Recipient not found in this workspace", "recipientPersonIds")]));
        }

        var joined = string.Join(',', found.OrderBy(x => x));
        if (joined.Length > 4000)
        {
            return (null, null, ApiResponse<T>.Failed(StatusCodes.Status400BadRequest,
                "That's too many people to pick one by one. Leave the list empty to email everyone.",
                [new ApiError("TooManyRecipients", "Too many recipients", "recipientPersonIds")]));
        }
        return (url, joined, null);
    }

    private Task<Business?> ResolveBusinessAsync(long userId, CancellationToken cancellationToken) =>
        permissionAccess.ResolveBusinessAsync(userId, cancellationToken);

    private async Task<(Business Business, ApiResponse<T>? Error)> ResolveForAsync<T>(
        long userId,
        string permission,
        CancellationToken cancellationToken)
    {
        var business = await ResolveBusinessAsync(userId, cancellationToken);
        if (business is null) return (null!, NotFoundBusiness<T>());

        var denied = await EnsurePermissionAsync<T>(userId, business, permission, cancellationToken);
        if (denied is not null) return (null!, denied);

        return (business, null);
    }

    private async Task<ApiResponse<T>?> EnsurePermissionAsync<T>(
        long userId,
        Business business,
        string permission,
        CancellationToken cancellationToken)
    {
        if (await permissionAccess.HasPermissionAsync(userId, business.Id, permission, cancellationToken))
            return null;

        return ForbiddenPermission<T>(permission);
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static ApiResponse<T> NotFoundBusiness<T>() =>
        ApiResponse<T>.Failed(StatusCodes.Status404NotFound, "Organization not found",
            [new ApiError("BusinessNotFound", "No organization found for this user", null)]);

    private static ApiResponse<T> ForbiddenPermission<T>(string permission) =>
        ApiResponse<T>.Failed(StatusCodes.Status403Forbidden, "Permission denied",
            [new ApiError("PermissionDenied", $"Missing permission: {permission}", "permission")]);

    private static ApiResponse<T> NotFoundEntity<T>(string label) =>
        ApiResponse<T>.Failed(StatusCodes.Status404NotFound, $"{label} not found",
            [new ApiError("NotFound", $"{label} was not found", "id")]);

    private static OrgPersonResponse MapPerson(OrgPerson x) => new()
    {
        Id = x.Id,
        BusinessId = x.BusinessId,
        FullName = x.FullName,
        Email = x.Email,
        Phone = x.Phone,
        Role = x.Role,
        Status = x.Status,
        MembershipStatus = x.MembershipStatus,
        Tags = x.Tags,
        Notes = x.Notes,
        Title = x.Title,
        Occupation = x.Occupation,
        Address = x.Address,
        DateOfBirth = x.DateOfBirth,
        CustomFields = OrgCustomFieldService.Read(x.CustomFieldsJson),
        DateCreated = x.DateCreated
    };

    private static ApiResponse<T> CustomFieldInvalid<T>(string message) =>
        ApiResponse<T>.Failed(StatusCodes.Status400BadRequest, message, [new ApiError("ValidationFailed", message, "customFields")]);

    /// <summary>Completed projects carry the day they finished: the one given, the one already set, or now.</summary>
    private static DateTime? CompletedAt(OrgProjectStatus status, DateTime? requested, DateTime? existing) =>
        status != OrgProjectStatus.Completed
            ? null
            : requested.HasValue
                ? DateTime.SpecifyKind(requested.Value, requested.Value.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : requested.Value.Kind).ToUniversalTime()
                : existing ?? DateTime.UtcNow;

    private static ApiResponse<T>? ProjectDatesInvalid<T>(DateTime? start, DateTime? end) =>
        start.HasValue && end.HasValue && end.Value.Date < start.Value.Date
            ? ApiResponse<T>.Failed(StatusCodes.Status400BadRequest, "The due date can't be before the start date.",
                [new ApiError("ValidationFailed", "The due date can't be before the start date.", "endDateUtc")])
            : null;

    /// <summary>A birthday is a date, not a moment: keep the day and store it as UTC midnight.</summary>
    private static DateTime? DateOnlyUtc(DateTime? value) =>
        value.HasValue ? DateTime.SpecifyKind(value.Value.Date, DateTimeKind.Utc) : null;

    private static OrgUnitResponse MapUnit(OrgUnit x, int memberCount = 0, DepartmentFacts? department = null) => new()
    {
        HeadStaffId = department?.HeadName is null ? null : x.HeadStaffId,
        HeadName = department?.HeadName,
        HeadJobTitle = department?.HeadJobTitle,
        StaffCount = department?.StaffCount ?? 0,
        Id = x.Id,
        BusinessId = x.BusinessId,
        Name = x.Name,
        Kind = x.Kind,
        Description = x.Description,
        Status = x.Status,
        MemberCount = memberCount,
        MaxMembers = x.MaxMembers,
        DateCreated = x.DateCreated
    };

    private static OrgUnitMembershipResponse MapUnitMembership(OrgUnitMembership x) => new()
    {
        Id = x.Id,
        UnitId = x.UnitId,
        UnitName = x.Unit?.Name ?? string.Empty,
        PersonId = x.PersonId,
        PersonName = x.Person?.FullName ?? string.Empty,
        PersonEmail = x.Person?.Email,
        PersonPhone = x.Person?.Phone,
        RoleLabel = x.RoleLabel,
        Notes = x.Notes,
        DateCreated = x.DateCreated
    };

    private static OrgEventResponse MapEvent(OrgEvent x, int attendanceCount, int assignmentCount = 0) => new()
    {
        Id = x.Id,
        BusinessId = x.BusinessId,
        Title = x.Title,
        Kind = x.Kind,
        StartsAtUtc = x.StartsAtUtc,
        EndsAtUtc = x.EndsAtUtc,
        Location = x.Location,
        Status = x.Status,
        Notes = x.Notes,
        MeetingUrl = x.MeetingUrl,
        RecipientPersonIds = OrgEmailService.ParseIds(x.RecipientPersonIds),
        RecipientStaffIds = OrgEmailService.ParseIds(x.RecipientStaffIds),
        NoticeAtUtc = x.NoticeAtUtc,
        AttendanceCount = attendanceCount,
        AssignmentCount = assignmentCount,
        DateCreated = x.DateCreated
    };

    private static OrgAttendanceResponse MapAttendance(OrgAttendance x) => new()
    {
        Id = x.Id,
        EventId = x.EventId,
        PersonId = x.PersonId,
        PersonName = x.Person?.FullName ?? string.Empty,
        Present = x.Present,
        Notes = x.Notes,
        DateCreated = x.DateCreated
    };

    private static OrgEventAssignmentResponse MapAssignment(OrgEventAssignment x) => new()
    {
        Id = x.Id,
        EventId = x.EventId,
        EventTitle = x.Event?.Title ?? string.Empty,
        PersonId = x.PersonId,
        PersonName = x.Person?.FullName ?? string.Empty,
        Duty = x.Duty,
        Notes = x.Notes,
        DateCreated = x.DateCreated
    };

    private static OrgLedgerEntryResponse MapLedger(OrgLedgerEntry x) => MapLedger(x, false);

    private static OrgLedgerEntryResponse MapLedger(OrgLedgerEntry x, bool isPaystackPayment) => new()
    {
        IsPaystackPayment = isPaystackPayment,
        Id = x.Id,
        BusinessId = x.BusinessId,
        EntryType = x.EntryType,
        Amount = x.Amount,
        Currency = x.Currency,
        OccurredAtUtc = x.OccurredAtUtc,
        PersonId = x.PersonId,
        PersonName = x.Person?.FullName,
        EventId = x.EventId,
        EventTitle = x.Event?.Title,
        UnitId = x.UnitId,
        UnitName = x.Unit?.Name,
        Reference = x.Reference is { } r && r.StartsWith("Paystack ", StringComparison.OrdinalIgnoreCase) ? "Transfer " + r[9..] : x.Reference,
        Notes = CustomerText.WithoutProvider(x.Notes),
        Status = x.Status,
        DateCreated = x.DateCreated
    };

    private static OrgProjectResponse MapProject(OrgProject x) => new()
    {
        Id = x.Id,
        BusinessId = x.BusinessId,
        Name = x.Name,
        Description = x.Description,
        Status = x.Status,
        UnitId = x.UnitId,
        UnitName = x.Unit?.Name,
        StartDateUtc = x.StartDateUtc,
        EndDateUtc = x.EndDateUtc,
        CompletedAtUtc = x.CompletedAtUtc,
        DateCreated = x.DateCreated
    };

    private static OrgAnnouncementResponse MapAnnouncement(OrgAnnouncement x) => new()
    {
        Id = x.Id,
        BusinessId = x.BusinessId,
        Title = x.Title,
        Body = x.Body,
        PublishedAtUtc = x.PublishedAtUtc,
        Status = x.Status,
        EmailAtUtc = x.EmailAtUtc,
        Category = x.Category,
        RecipientUnitId = x.RecipientUnitId,
        RecipientPersonIds = OrgEmailService.ParseIds(x.RecipientPersonIds),
        DateCreated = x.DateCreated
    };

    /// <summary>
    /// Emails can't be scheduled for a time that has passed. A minute's slack covers a time
    /// picked "now", and a time already saved is left alone so editing other fields still works.
    /// </summary>
    private static ApiResponse<T>? PastSendTimeError<T>(DateTime? value, DateTime? current, string field)
    {
        if (!value.HasValue) return null;
        var utc = AsUtc(value.Value);
        if (current.HasValue && Math.Abs((utc - current.Value).TotalSeconds) < 1) return null;
        if (utc >= DateTime.UtcNow.AddMinutes(-1)) return null;
        return ApiResponse<T>.Failed(StatusCodes.Status400BadRequest,
            "That time has already passed. Pick a time in the future, or leave it empty to send now.",
            [new ApiError("SendTimeInPast", "Email send time must be in the future", field)]);
    }

    /// <summary>An event notice must go out in the future and before the event starts.</summary>
    private static ApiResponse<T>? EventSendTimeError<T>(DateTime? value, DateTime startsAtUtc, DateTime? current)
    {
        if (PastSendTimeError<T>(value, current, "notifyAtUtc") is { } past) return past;
        if (!value.HasValue || AsUtc(value.Value) < startsAtUtc) return null;
        if (current.HasValue && Math.Abs((AsUtc(value.Value) - current.Value).TotalSeconds) < 1) return null;
        return ApiResponse<T>.Failed(StatusCodes.Status400BadRequest,
            "Pick an email time before the event starts.",
            [new ApiError("SendTimeAfterStart", "Email send time must be before the event starts", "notifyAtUtc")]);
    }

    private static DateTime AsUtc(DateTime value) =>
        value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    /// <summary>A send time worth waiting for: more than a minute ahead. Anything else means "now".</summary>
    private static DateTime? FutureUtc(DateTime? value)
    {
        if (!value.HasValue) return null;
        var utc = value.Value.Kind == DateTimeKind.Local ? value.Value.ToUniversalTime() : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);
        return utc > DateTime.UtcNow.AddMinutes(1) ? utc : null;
    }
}
