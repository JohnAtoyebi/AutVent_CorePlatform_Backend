using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using static AutVent.CorePlatform.Api.Services.Edu.EduService;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// The course guide students see (EduService.CourseGuide): add, change, hide, remove and order its courses, switch it on,
/// and handle students' requests for courses it doesn't have.
/// </summary>
public sealed partial class AdminEduService
{
    private const int GuideMaxSubjects = 6;
    private IQueryable<EduCourseGuide> Guide => unitOfWork.Query<EduCourseGuide>().Where(x => !x.IsDeleted);

    /// <summary>Every course, hidden ones too, in the order students see them, and the requests still waiting.</summary>
    public async Task<ApiResponse<object>> CourseGuideAsync(CancellationToken ct)
    {
        var rows = await Guide.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync(ct);
        var asks = await unitOfWork.Query<EduCourseGuideRequest>().AsNoTracking()
            .Where(x => !x.IsDeleted && x.Status == EduCourseGuideRequestStatus.Open).OrderByDescending(x => x.Id).Take(500).ToListAsync(ct);
        return Ok(new
        {
            enabled = (await edu.GetConfigAsync(ct)).Features.CourseGuide,
            fields = EduCourseGuideField.All,
            maxSubjects = GuideMaxSubjects,
            courses = rows.Select(x => new
            {
                x.Id, x.Course, subjects = GuideSubjects(x.SubjectsJson), x.Note, x.Field, published = x.IsActive,
                updatedAt = DateTime.SpecifyKind(x.DateUpdated ?? x.DateCreated, DateTimeKind.Utc),
            }).ToList(),
            requests = asks.Select(x => new
            {
                x.Id, x.Course, x.CourseKey, x.Note, x.UserId, studentName = x.UserName,
                askedAt = DateTime.SpecifyKind(x.DateCreated, DateTimeKind.Utc),
            }).ToList(),
        });
    }

    /// <summary>Adds a course at the end of the list, or changes one.</summary>
    public async Task<ApiResponse<object>> SaveCourseGuideAsync(long adminId, long? id, SaveEduCourseGuideRequest r, CancellationToken ct)
    {
        var course = GuideName(r.Course);
        if (course is null) return Bad("Write the course's name");
        var subjects = (r.Subjects ?? []).Select(s => Clip(s, 120)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (subjects.Count == 0) return Bad("Add the subjects a student needs for this course");
        if (subjects.Count > GuideMaxSubjects) return Bad($"List up to {GuideMaxSubjects} subjects");
        string? field = null;
        if (!string.IsNullOrWhiteSpace(r.Field))
        {
            field = EduCourseGuideField.All.FirstOrDefault(f => string.Equals(f, r.Field.Trim(), StringComparison.OrdinalIgnoreCase));
            if (field is null) return Bad("Choose Sciences, Social sciences or Arts, or leave the field blank");
        }
        var now = DateTime.UtcNow;
        EduCourseGuide? row;
        string? before = null;
        if (id is { } gid)
        {
            row = await Guide.FirstOrDefaultAsync(x => x.Id == gid, ct);
            if (row is null) return Fail(StatusCodes.Status404NotFound, "This course has been removed. Reload the list.", "NotFound");
            before = Snapshot(row);
        }
        else row = new EduCourseGuide
        {
            CreatedBy = adminId.ToString(), DateCreated = now,
            SortOrder = (await Guide.MaxAsync(x => (int?)x.SortOrder, ct) ?? -1) + 1,
        };
        row.Course = course;
        row.SubjectsJson = Write(subjects);
        row.Note = Clip(r.Note, 300);
        row.Field = field;
        row.IsActive = r.Published;
        row.UpdatedBy = adminId.ToString();
        row.DateUpdated = now;
        if (row.Id == 0) await unitOfWork.CreateAsync(row, ct); else unitOfWork.Update(row);
        await unitOfWork.SaveChangesAsync(ct);
        await auditLog.LogAsync(adminId, AuditAction.EduCourseGuideChanged, "EduCourseGuide",
            before is null ? $"Added {course} to the Edu course guide" : $"Changed {course} in the Edu course guide",
            entityId: row.Id, oldValues: before, newValues: Snapshot(row), cancellationToken: ct);
        // Students who asked for this course, by its name or from the request it was added for, see it's been added.
        var answered = 0;
        if (row.IsActive)
        {
            var key = GuideKey(course);
            var askIds = r.RequestIds ?? [];
            var by = (await AdminAsync(adminId, ct)).FullName;
            answered = await unitOfWork.Query<EduCourseGuideRequest>()
                .Where(x => !x.IsDeleted && x.Status == EduCourseGuideRequestStatus.Open && (x.CourseKey == key || askIds.Contains(x.Id)))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, EduCourseGuideRequestStatus.Added).SetProperty(x => x.ClosedAtUtc, now)
                    .SetProperty(x => x.ClosedByName, by).SetProperty(x => x.DateUpdated, now).SetProperty(x => x.GuideCourseId, row.Id), ct);
        }
        var saved = before is null ? $"Added {course}" : $"Saved {course}";
        return Ok(new { row.Id, answered }, answered == 0 ? saved : $"{saved} and answered {answered} student {(answered == 1 ? "request" : "requests")}");
    }

    public async Task<ApiResponse<object>> DeleteCourseGuideAsync(long adminId, long id, CancellationToken ct)
    {
        var row = await Guide.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row is null) return Ok(new { id }, "Already removed");
        var now = DateTime.UtcNow;
        row.IsDeleted = true;
        row.DateDeleted = now;
        row.UpdatedBy = adminId.ToString();
        unitOfWork.Update(row);
        await unitOfWork.SaveChangesAsync(ct);
        await auditLog.LogAsync(adminId, AuditAction.EduCourseGuideChanged, "EduCourseGuide", $"Removed {row.Course} from the Edu course guide",
            entityId: row.Id, oldValues: Snapshot(row), cancellationToken: ct);
        return Ok(new { id }, $"Removed {row.Course}");
    }

    /// <summary>Puts the courses in the order given. Every course must be in it, so a list that changed meanwhile is refused.</summary>
    public async Task<ApiResponse<object>> OrderCourseGuideAsync(long adminId, OrderEduCourseGuideRequest r, CancellationToken ct)
    {
        var ids = (r.Ids ?? []).Distinct().ToList();
        var rows = await Guide.ToListAsync(ct);
        if (ids.Count != rows.Count || rows.Any(x => !ids.Contains(x.Id)))
            return Fail(StatusCodes.Status409Conflict, "The list changed while you were moving courses. Reload it and try again.", "ListChanged");
        var moved = 0;
        foreach (var row in rows)
        {
            var at = ids.IndexOf(row.Id);
            if (row.SortOrder == at) continue;
            row.SortOrder = at;
            row.UpdatedBy = adminId.ToString();
            unitOfWork.Update(row);
            moved++;
        }
        if (moved == 0) return Ok(new { moved }, "Nothing moved");
        await unitOfWork.SaveChangesAsync(ct);
        await auditLog.LogAsync(adminId, AuditAction.EduCourseGuideChanged, "EduCourseGuide", "Changed the order of the Edu course guide",
            newValues: Write(ids), cancellationToken: ct);
        return Ok(new { moved }, "Order saved");
    }

    /// <summary>Shows the course guide to students, or hides all of it. The courses themselves are kept either way.</summary>
    public async Task<ApiResponse<object>> SwitchCourseGuideAsync(long adminId, bool on, CancellationToken ct)
    {
        var config = await edu.GetConfigAsync(ct);
        if (config.Features.CourseGuide != on)
        {
            config.Features.CourseGuide = on;
            await edu.SaveConfigAsync(config, (await AdminAsync(adminId, ct)).FullName, ct);
            await auditLog.LogAsync(adminId, AuditAction.EduCourseGuideChanged, "EduConfig",
                on ? "Switched on the Edu course guide" : "Switched off the Edu course guide", cancellationToken: ct);
        }
        return Ok(new { enabled = on }, on ? "Students can see the course guide" : "The course guide is hidden from students");
    }

    /// <summary>
    /// Marks students' requests as added (for a course that's in the guide, maybe under another name) or closes them.
    /// Requests already handled are left alone.
    /// </summary>
    public async Task<ApiResponse<object>> ResolveCourseGuideRequestsAsync(long adminId, ResolveEduCourseGuideRequestsRequest r, CancellationToken ct)
    {
        var status = r.Status?.Trim() switch
        {
            EduCourseGuideRequestStatus.Added => EduCourseGuideRequestStatus.Added,
            EduCourseGuideRequestStatus.Closed => EduCourseGuideRequestStatus.Closed,
            _ => null,
        };
        if (status is null) return Bad("Choose Added or Closed");
        var ids = (r.Ids ?? []).Distinct().ToList();
        if (ids.Count == 0) return Bad("Choose the requests first");
        // Added means it's in the guide under another name: say which course, so the students can find it.
        string? addedAs = null;
        long? courseId = null;
        if (status == EduCourseGuideRequestStatus.Added)
        {
            if (r.CourseId is not { } cid) return Bad("Choose the course in the guide that they mean");
            addedAs = await Guide.Where(x => x.Id == cid && x.IsActive).Select(x => x.Course).FirstOrDefaultAsync(ct);
            if (addedAs is null) return Bad("That course isn't shown to students. Choose another, or show it first");
            courseId = cid;
        }
        var asks = unitOfWork.Query<EduCourseGuideRequest>().Where(x => ids.Contains(x.Id) && !x.IsDeleted && x.Status == EduCourseGuideRequestStatus.Open);
        var courses = await asks.Select(x => x.Course).Distinct().ToListAsync(ct);
        var now = DateTime.UtcNow;
        var by = (await AdminAsync(adminId, ct)).FullName;
        var done = await asks.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, status).SetProperty(x => x.ClosedAtUtc, now)
            .SetProperty(x => x.ClosedByName, by).SetProperty(x => x.DateUpdated, now).SetProperty(x => x.GuideCourseId, courseId), ct);
        if (done == 0) return Ok(new { done }, "Already handled");
        var what = $"{done} course guide {(done == 1 ? "request" : "requests")}";
        await auditLog.LogAsync(adminId, AuditAction.EduCourseGuideChanged, "EduCourseGuideRequest",
            addedAs is null ? $"Closed {what}: {string.Join(", ", courses)}" : $"Marked {what} added as {addedAs}: {string.Join(", ", courses)}",
            newValues: Write(new { ids, status, courseId }), cancellationToken: ct);
        return Ok(new { done }, addedAs is null ? $"Closed {what}" : $"Marked {what} added as {addedAs}");
    }

    private static string Snapshot(EduCourseGuide x) =>
        Write(new { x.Course, subjects = GuideSubjects(x.SubjectsJson), x.Note, x.Field, published = x.IsActive });
}
