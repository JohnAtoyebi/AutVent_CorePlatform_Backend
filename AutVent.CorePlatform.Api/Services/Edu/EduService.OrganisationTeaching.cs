using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// What an organisation does with its students: announcements, and courses only they can join. Its courses use the same pages and
/// rules as a tutor's (EduService.Tutor); this file decides who may open them.
/// </summary>
public sealed partial class EduService
{
    private const int OrganisationMaxCourses = 50;
    private const int NoticesPerDay = 10;
    private const int EmailedNoticesPerDay = 2;
    private const int NoticePageSize = 10;

    private IQueryable<EduOrganisationNotice> Notices => unitOfWork.Query<EduOrganisationNotice>().Where(x => !x.IsDeleted);
    private IQueryable<EduCourse> OrganisationCourses(long organisationId) => unitOfWork.Query<EduCourse>().Where(x => x.OrganisationId == organisationId && !x.IsDeleted);

    // ---------------------------------------------------------------- who may run or take a course

    private async Task<long?> OrganisationOfCourseAsync(long courseId, CancellationToken ct) =>
        await unitOfWork.Query<EduCourse>().Where(x => x.Id == courseId && !x.IsDeleted).Select(x => x.OrganisationId).FirstOrDefaultAsync(ct);

    private async Task<string?> OrganisationNameAsync(long id, CancellationToken ct) =>
        await unitOfWork.Query<EduOrganisation>().Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync(ct);

    /// <summary>A course the caller may run: their own as an approved tutor, or their organisation's as its owner or staff.</summary>
    private async Task<(EduCtx? Ctx, EduCourse? Course, ApiResponse<object>? Error)> OpenCourseAsync(long userId, long courseId, CancellationToken ct)
    {
        var course = await unitOfWork.Query<EduCourse>().FirstOrDefaultAsync(x => x.Id == courseId && !x.IsDeleted, ct);
        if (course?.OrganisationId is { } organisationId)
        {
            var (_, closed) = await OrganisationForAsync(userId, organisationId, false, ct);
            // Someone outside the organisation is told the course doesn't exist, like any other course that isn't theirs.
            if (closed is not null) return (null, null, closed.StatusCode == StatusCodes.Status404NotFound ? NotFound("Course") : closed);
            return (await CtxAsync(userId, ct), course, null);
        }
        var (ctx, err) = await OpenTutorAsync(userId, ct);
        if (err is not null) return (null, null, err);
        return course is null || course.TutorUserId != userId ? (null, null, NotFound("Course")) : (ctx, course, null);
    }

    /// <summary>May the caller add questions here? To a course they run, or to the open bank as an approved tutor.</summary>
    private async Task<(EduCtx? Ctx, ApiResponse<object>? Error)> OpenTeachingAsync(long userId, long? courseId, CancellationToken ct)
    {
        if (courseId is not { } id) return await OpenTutorAsync(userId, ct);
        var (ctx, _, err) = await OpenCourseAsync(userId, id, ct);
        return (ctx, err);
    }

    /// <summary>A question the caller may change: one they wrote as a tutor, or one in their organisation's course.</summary>
    private async Task<(EduQuestion? Question, ApiResponse<object>? Error)> OpenQuestionAsync(long userId, long id, CancellationToken ct)
    {
        var q = await unitOfWork.Query<EduQuestion>().FirstOrDefaultAsync(x => x.Id == id && x.AuthorKind == "Tutor" && !x.IsDeleted, ct);
        if (q?.CourseId is { } courseId && await OrganisationOfCourseAsync(courseId, ct) is not null)
            return (await OpenCourseAsync(userId, courseId, ct)).Error is null ? (q, null) : (null, NotFound("Question"));
        var (_, err) = await OpenTutorAsync(userId, ct);
        if (err is not null) return (null, err);
        return q is null || q.AuthorUserId != userId ? (null, NotFound("Question")) : (q, null);
    }

    /// <summary>The caller runs, or is on the staff of, an approved organisation, and organisations are switched on.</summary>
    private async Task<bool> RunsAnOrganisationAsync(long userId, CancellationToken ct) =>
        (await GetConfigAsync(ct)).Features.Organisations
        && await Organisations.AnyAsync(o => o.Status == EduOrganisationStatus.Approved
            && (o.OwnerUserId == userId || OrganisationStaff.Any(s => s.OrganisationId == o.Id && s.UserId == userId)), ct);

    /// <summary>The approved organisations this student is in. None while organisations are switched off.</summary>
    private async Task<List<long>> StudentOrganisationIdsAsync(EduConfig cfg, long userId, CancellationToken ct) =>
        !cfg.Features.Organisations ? [] : await OrganisationMembers.Where(m => m.UserId == userId)
            .Join(Organisations.Where(o => o.Status == EduOrganisationStatus.Approved), m => m.OrganisationId, o => o.Id, (m, o) => o.Id).ToListAsync(ct);

    /// <summary>An organisation's course is only for its students, and closes with it. Any other course passes.</summary>
    private async Task<bool> CanTakeCourseAsync(EduCourse course, long userId, CancellationToken ct) =>
        course.OrganisationId is not { } id || (await StudentOrganisationIdsAsync(await GetConfigAsync(ct), userId, ct)).Contains(id);

    /// <summary>A course for the organisation's own students. Its staff then run it from the same page tutors use.</summary>
    public async Task<ApiResponse<object>> AddOrganisationCourseAsync(long userId, long id, SaveEduCourseRequest r, CancellationToken ct)
    {
        var (o, err) = await OrganisationForAsync(userId, id, false, ct);
        if (err is not null) return err;
        var cfg = await GetConfigAsync(ct);
        if (Feature(cfg.Features.Courses, "Courses") is { } off) return off;
        var (course, error) = await SaveCourseAsync(cfg, 0, null, r, userId, ct, o!.Id);
        return error ?? Ok(new { course!.Id }, $"Course created. {o.Name}'s students will see it on their Courses page.");
    }

    // ---------------------------------------------------------------- announcements

    private async Task<List<object>> NoticeRowsAsync(long organisationId, int take, CancellationToken ct) =>
        (await Notices.AsNoTracking().Where(x => x.OrganisationId == organisationId).OrderByDescending(x => x.Id).Take(take).ToListAsync(ct))
            .Select(x => (object)new { x.Id, x.Title, x.Body, x.AuthorName, x.EmailedTo, sentAt = DateTime.SpecifyKind(x.DateCreated, DateTimeKind.Utc) }).ToList();

    /// <summary>
    /// Tells all the organisation's students something. A student's reply is a private message to the organisation. The words go out as plain text, with no links made
    /// tappable, and the sender never sees who has an email address or what it is.
    /// </summary>
    public async Task<ApiResponse<object>> SendNoticeAsync(long userId, long id, SendEduOrganisationNoticeRequest r, CancellationToken ct)
    {
        var (o, err) = await OrganisationForAsync(userId, id, false, ct);
        if (err is not null) return err;
        var title = r.Title?.Trim();
        var body = r.Body?.Trim().Replace("\r\n", "\n");
        if (string.IsNullOrEmpty(title)) return Bad("Give your announcement a title");
        if (title.Length > 120) return Bad("Keep the title to 120 characters");
        if (string.IsNullOrEmpty(body)) return Bad("Write your announcement");
        if (body.Length > 3000) return Bad("Keep the announcement to 3,000 characters");
        // Removed ones count too, or removing would get around the limit.
        var today = unitOfWork.Query<EduOrganisationNotice>().Where(x => x.OrganisationId == id && x.DateCreated >= DayStartUtc());
        if (await today.CountAsync(ct) >= NoticesPerDay) return Fail(StatusCodes.Status429TooManyRequests, $"You can send up to {NoticesPerDay} announcements a day", "TooMany");
        if (r.Email && await today.CountAsync(x => x.EmailedTo != null, ct) >= EmailedNoticesPerDay)
            return Fail(StatusCodes.Status429TooManyRequests, $"You can email up to {EmailedNoticesPerDay} announcements a day. Send this one without email.", "TooManyEmails");

        var author = await unitOfWork.Query<User>().Where(x => x.Id == userId).Select(x => x.FullName).FirstAsync(ct);
        var people = r.Email
            ? await OrganisationMembers.Where(m => m.OrganisationId == id)
                .Join(unitOfWork.Query<EduProfile>().Where(p => !p.IsDeleted && !p.IsSuspended && p.EmailNews), m => m.UserId, p => p.UserId, (m, p) => p)
                .Join(unitOfWork.Query<User>().Where(u => !u.IsDeleted && u.EmailAddress != ""), p => p.UserId, u => u.Id, (p, u) => new { p, u.EmailAddress, u.FullName }).ToListAsync(ct)
            : [];
        var notice = new EduOrganisationNotice
        {
            OrganisationId = id, AuthorUserId = userId, AuthorName = author, Title = title, Body = body, EmailedTo = r.Email ? people.Count : null,
            IsActive = true, CreatedBy = userId.ToString(), DateCreated = DateTime.UtcNow
        };
        await unitOfWork.CreateAsync(notice, ct);
        await unitOfWork.SaveChangesAsync(ct);

        var html = string.Concat(body.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => $"<p style=\"margin:0 0 14px;font-size:15px;line-height:1.6;color:#5B5873;\">{Enc(p).Replace("\n", "<br />")}</p>"));
        foreach (var x in people)
        {
            var token = await EmailTokenAsync(x.p, ct);
            TryEmail(x.p.UserId, "edu-organisation-notice", () => EmailTemplates.EduNotice(x.EmailAddress, x.FullName,
                subject: $"{o!.Name}: {title}", eyebrow: o.Name, heading: title, intro: "", bodyHtml: html,
                ctaLabel: "Open AutVent Edu", ctaLink: $"{EduBase()}/announcements",
                footerHtml: Footer($"You're getting this because you joined {o.Name} on AutVent Edu. You can leave it from your account.", token, EmailKinds.News),
                kind: "edu-organisation-notice", options: emailOptions));
        }
        return Ok(new { notice.Id, notice.EmailedTo }, r.Email ? $"Sent, and emailed to {people.Count} student{(people.Count == 1 ? "" : "s")}" : "Sent to your students");
    }

    public async Task<ApiResponse<object>> DeleteNoticeAsync(long userId, long id, long noticeId, CancellationToken ct)
    {
        var (_, err) = await OrganisationForAsync(userId, id, false, ct);
        if (err is not null) return err;
        var n = await Notices.FirstOrDefaultAsync(x => x.Id == noticeId && x.OrganisationId == id, ct);
        if (n is null) return NotFound("Announcement");
        n.IsDeleted = true;
        n.DateDeleted = DateTime.UtcNow;
        unitOfWork.Update(n);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { removed = true }, "Removed");
    }

    /// <summary>Whether this student has announcements, and how many are new, for Home.</summary>
    private async Task<object> NoticeCountsAsync(long userId, CancellationToken ct)
    {
        var ids = await StudentOrganisationIdsAsync(await GetConfigAsync(ct), userId, ct);
        if (ids.Count == 0) return new { any = false, unread = 0, messages = 0 };
        return new
        {
            any = await Notices.AnyAsync(x => ids.Contains(x.OrganisationId), ct),
            unread = await Notices.CountAsync(x => ids.Contains(x.OrganisationId) && OrganisationMembers.Any(m => m.UserId == userId && m.OrganisationId == x.OrganisationId && m.NoticeReadId < x.Id), ct),
            messages = await Messages.CountAsync(x => x.StudentUserId == userId && x.FromOrganisation && ids.Contains(x.OrganisationId)
                && OrganisationMembers.Any(m => m.UserId == userId && m.OrganisationId == x.OrganisationId && m.StudentReadId < x.Id), ct),
        };
    }

    /// <summary>Announcements from the organisations the student is in, newest first.</summary>
    public async Task<ApiResponse<object>> MyNoticesAsync(long userId, int page, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var ids = await StudentOrganisationIdsAsync(ctx!.Config, userId, ct);
        var read = await OrganisationMembers.Where(x => x.UserId == userId).ToDictionaryAsync(x => x.OrganisationId, x => x.NoticeReadId, ct);
        var names = await Organisations.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var q = Notices.AsNoTracking().Where(x => ids.Contains(x.OrganisationId));
        var total = await q.CountAsync(ct);
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)NoticePageSize));
        page = Math.Clamp(page, 1, pages);
        var rows = await q.OrderByDescending(x => x.Id).Skip((page - 1) * NoticePageSize).Take(NoticePageSize).ToListAsync(ct);
        return Ok(new
        {
            notices = rows.Select(x => new { x.Id, x.OrganisationId, x.Title, x.Body, from = names.GetValueOrDefault(x.OrganisationId), sentAt = DateTime.SpecifyKind(x.DateCreated, DateTimeKind.Utc), isNew = x.Id > read.GetValueOrDefault(x.OrganisationId) }).ToList(),
            paging = new { page, pageSize = NoticePageSize, total, pages },
        });
    }

    public async Task<ApiResponse<object>> ReadNoticesAsync(long userId, CancellationToken ct)
    {
        foreach (var m in await OrganisationMembers.Where(x => x.UserId == userId).ToListAsync(ct))
        {
            var last = await Notices.Where(x => x.OrganisationId == m.OrganisationId).MaxAsync(x => (long?)x.Id, ct) ?? 0;
            if (last <= m.NoticeReadId) continue;
            m.NoticeReadId = last;
            unitOfWork.Update(m);
        }
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { read = true });
    }
}
