using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// The course guide: which UTME (JAMB) subjects each university course needs. AutVent's admin keeps the list
/// (AdminEduService.CourseGuide). People signed in to Edu read the published courses while the guide is switched on;
/// the student portal shows them. A student whose course isn't there can ask for it (EduCourseGuideRequest).
/// </summary>
public sealed partial class EduService
{
    private const int GuideAsksPerDay = 5;

    public async Task<ApiResponse<object>> CourseGuideAsync(long userId, CancellationToken ct)
    {
        var cfg = await GetConfigAsync(ct);
        if (!cfg.Enabled || !cfg.Features.CourseGuide)
            return Ok(new { enabled = false, fields = Array.Empty<string>(), courses = Array.Empty<object>(), updatedAt = (DateTime?)null, myRequests = Array.Empty<object>() });
        var rows = await unitOfWork.Query<EduCourseGuide>().AsNoTracking().Where(x => !x.IsDeleted && x.IsActive)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync(ct);
        var mine = await unitOfWork.Query<EduCourseGuideRequest>().AsNoTracking().Where(x => x.UserId == userId && !x.IsDeleted)
            .OrderByDescending(x => x.Id).Take(10).ToListAsync(ct);
        return Ok(new
        {
            enabled = true,
            // Only the fields that have a course, so no filter comes up empty.
            fields = EduCourseGuideField.All.Where(f => rows.Any(x => x.Field == f)).ToList(),
            courses = rows.Select(x => new { x.Id, x.Course, subjects = GuideSubjects(x.SubjectsJson), x.Note, x.Field }).ToList(),
            updatedAt = rows.Count == 0 ? (DateTime?)null : DateTime.SpecifyKind(rows.Max(x => x.DateUpdated ?? x.DateCreated), DateTimeKind.Utc),
            // The courses this student asked to be added, newest first.
            myRequests = mine.Select(x => new
            {
                x.Id, x.Course, x.Status, askedAt = DateTime.SpecifyKind(x.DateCreated, DateTimeKind.Utc),
                closedAt = x.ClosedAtUtc is { } closed ? DateTime.SpecifyKind(closed, DateTimeKind.Utc) : (DateTime?)null,
                // The course it's in the guide as, while that's shown. It may go by another name than the student wrote.
                addedAs = x.Status == EduCourseGuideRequestStatus.Added ? rows.FirstOrDefault(c => c.Id == x.GuideCourseId)?.Course : null,
            }).ToList(),
        });
    }

    /// <summary>A student asking for a course the guide doesn't have. Asking again for the same course keeps one request.</summary>
    public async Task<ApiResponse<object>> AskForGuideCourseAsync(long userId, AskEduCourseGuideRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.CourseGuide, "The course guide") is { } off) return off;
        var course = GuideName(r.Course);
        if (course is null || course.Length < 2) return Bad("Write the course you're looking for");
        var key = GuideKey(course);
        var listed = await unitOfWork.Query<EduCourseGuide>().AsNoTracking().Where(x => !x.IsDeleted && x.IsActive).Select(x => x.Course).ToListAsync(ct);
        if (listed.FirstOrDefault(x => GuideKey(x) == key) is { } same)
            return Fail(StatusCodes.Status409Conflict, $"{same} is already in the guide. Search for it above.", "AlreadyListed");
        var mine = unitOfWork.Query<EduCourseGuideRequest>().Where(x => x.UserId == userId && !x.IsDeleted);
        if (await mine.Where(x => x.Status == EduCourseGuideRequestStatus.Open && x.CourseKey == key).Select(x => x.Course).FirstOrDefaultAsync(ct) is { } asked)
            return GuideAsked(asked);
        var now = DateTime.UtcNow;
        if (await mine.CountAsync(x => x.DateCreated > now.AddDays(-1), ct) >= GuideAsksPerDay)
            return Fail(StatusCodes.Status429TooManyRequests, $"You can ask for {GuideAsksPerDay} courses a day. Try again tomorrow.", "DailyLimit");
        await unitOfWork.CreateAsync(new EduCourseGuideRequest
        {
            UserId = userId, UserName = Clip(ctx.User.FullName, 200) ?? "Student", Course = course, CourseKey = key, Note = Clip(r.Note, 300),
            IsActive = true, CreatedBy = userId.ToString(), DateCreated = now,
        }, ct);
        try { await unitOfWork.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { return GuideAsked(course); } // Send tapped twice
        return Ok(new { asked = true }, $"Thanks. We'll look at {course} and add it to the guide.");
    }

    private static ApiResponse<object> GuideAsked(string course) => Ok(new { asked = true }, $"You've already asked for {course}. We'll add it soon.");

    /// <summary>A course's name trimmed, with single spaces, at most 120 characters.</summary>
    internal static string? GuideName(string? course) =>
        Clip(course is null ? null : string.Join(' ', course.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), 120);

    /// <summary>A course's name in lower case with single spaces, so the same course written differently matches.</summary>
    internal static string GuideKey(string course) =>
        string.Join(' ', course.Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    internal static List<string> GuideSubjects(string? json) => Read<List<string>>(json) ?? [];
}
