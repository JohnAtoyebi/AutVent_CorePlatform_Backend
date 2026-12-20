using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static AutVent.CorePlatform.Api.Services.Edu.EduService;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>Students' questions for a student counsellor: give each to someone, and answer it. See EduService.Counsel.</summary>
public sealed partial class AdminEduService
{
    private IQueryable<EduCounselRequest> OpenCounsel => unitOfWork.Query<EduCounselRequest>().Where(x => !x.IsDeleted && x.Status == EduCounselStatus.Open);

    /// <summary>
    /// Waiting ones oldest first, so nobody is left behind; closed ones newest first. Questions taken back by the student aren't shown.
    /// `assigned` is "me", "none" or blank for all.
    /// </summary>
    public async Task<ApiResponse<object>> CounselAsync(long adminId, string? status, string? topic, string? assigned, int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Paging(page, pageSize <= 0 ? 20 : pageSize);
        var closed = status == "Closed";
        var q = closed
            ? unitOfWork.Query<EduCounselRequest>().Where(x => !x.IsDeleted && (x.Status == EduCounselStatus.Answered || x.Status == EduCounselStatus.Closed))
            : OpenCounsel;
        if (EduCounselTopic.All.Contains(topic)) q = q.Where(x => x.Topic == topic);
        if (assigned == "me") q = q.Where(x => x.AssignedToUserId == adminId);
        else if (assigned == "none") q = q.Where(x => x.AssignedToUserId == null);
        var total = await q.CountAsync(ct);
        var ordered = closed ? q.OrderByDescending(x => x.ClosedAtUtc).ThenByDescending(x => x.Id) : q.OrderBy(x => x.Id);
        var rows = await ordered.AsNoTracking().Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        // What a counsellor needs to know about the student: the exams and subjects they picked.
        var userIds = rows.Select(x => x.UserId).Distinct().ToList();
        var profiles = await unitOfWork.Query<EduProfile>().AsNoTracking().Where(x => userIds.Contains(x.UserId) && !x.IsDeleted)
            .Select(x => new { x.UserId, x.TargetExamIdsJson, x.SubjectIdsJson, x.IsSuspended }).ToListAsync(ct);
        var exams = await unitOfWork.Query<EduExam>().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var subjects = await unitOfWork.Query<EduSubject>().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var replies = await edu.CounselRepliesAsync(rows.Select(x => x.Id).ToList(), ct);
        return Ok(new
        {
            enabled = (await edu.GetConfigAsync(ct)).Features.Counselling,
            me = adminId, total, page, pageSize,
            counsellors = (await CounsellorsAsync(ct)).Select(x => new { x.Id, name = x.FullName }).ToList(),
            requests = rows.Select(x =>
            {
                var p = profiles.FirstOrDefault(y => y.UserId == x.UserId);
                return new
                {
                    x.Id, x.UserId, x.UserName, x.Topic, x.Question, x.CourseWanted, x.SchoolWanted, x.Status,
                    exams = Names(p?.TargetExamIdsJson, exams), subjects = Names(p?.SubjectIdsJson, subjects), isSuspended = p?.IsSuspended ?? false,
                    askedAt = DateTime.SpecifyKind(x.DateCreated, DateTimeKind.Utc),
                    x.AssignedToUserId, x.AssignedToName, closedAt = x.ClosedAtUtc, closedBy = x.ClosedByName, reply = replies.GetValueOrDefault(x.Id)?.Body,
                };
            }).ToList(),
        });

        static List<string> Names(string? idsJson, Dictionary<long, string> names) =>
            (Read<List<long>>(idsJson) ?? []).Select(id => names.GetValueOrDefault(id)).OfType<string>().ToList();
    }

    /// <summary>Gives a waiting question to one admin, or back to everyone.</summary>
    public async Task<ApiResponse<object>> AssignCounselAsync(long adminId, long id, long? counsellorId, CancellationToken ct)
    {
        User? to = null;
        if (counsellorId is { } cid)
        {
            to = (await CounsellorsAsync(ct)).FirstOrDefault(x => x.Id == cid);
            if (to is null) return Bad("Choose someone who can open AutVent Edu in the admin portal");
        }
        var name = Clip(to?.FullName, 200);
        var now = DateTime.UtcNow;
        var done = await OpenCounsel.Where(x => x.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.AssignedToUserId, counsellorId).SetProperty(x => x.AssignedToName, name)
            .SetProperty(x => x.DateUpdated, now).SetProperty(x => x.UpdatedBy, adminId.ToString()), ct);
        if (done != 1) return CounselClosed();
        if (to is not null && to.Id != adminId)
            edu.QueueCounselGiven(to, await unitOfWork.Query<EduCounselRequest>().AsNoTracking().FirstAsync(x => x.Id == id, ct));
        return Ok(new { id, counsellorId }, name is null ? "Anyone can answer it now" : $"Given to {name}");
    }

    /// <summary>Answers the student and closes the question. Closed first, so two counsellors can't both answer.</summary>
    public async Task<ApiResponse<object>> ReplyCounselAsync(long adminId, long id, string? body, CancellationToken ct)
    {
        if (MessageError(body) is { } bad) return bad;
        var request = await unitOfWork.Query<EduCounselRequest>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
        if (request is null) return NotFound("Question");
        if (!await ClaimCounselAsync(adminId, id, EduCounselStatus.Answered, ct)) return CounselClosed();
        var sent = false;
        try
        {
            var result = await SendAsync(adminId, request.UserId, body, null, request, ct);
            sent = result.StatusCode < 400;
            return result;
        }
        finally
        {
            // Not delivered: back in the list, unless they've asked something else since.
            if (!sent) await unitOfWork.Query<EduCounselRequest>()
                .Where(x => x.Id == id && !OpenCounsel.Any(o => o.UserId == request.UserId))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, EduCounselStatus.Open)
                    .SetProperty(x => x.ClosedAtUtc, (DateTime?)null).SetProperty(x => x.ClosedByName, (string?)null), CancellationToken.None);
        }
    }

    /// <summary>For spam. The student sees it as closed, and can ask again.</summary>
    public async Task<ApiResponse<object>> CloseCounselAsync(long adminId, long id, CancellationToken ct) =>
        await ClaimCounselAsync(adminId, id, EduCounselStatus.Closed, ct) ? Ok(new { id }, "Closed without a reply") : CounselClosed();

    private async Task<bool> ClaimCounselAsync(long adminId, long id, string status, CancellationToken ct)
    {
        var name = Clip((await AdminAsync(adminId, ct)).FullName, 200);
        var now = DateTime.UtcNow;
        return await OpenCounsel.Where(x => x.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, status).SetProperty(x => x.ClosedAtUtc, now).SetProperty(x => x.ClosedByName, name).SetProperty(x => x.DateUpdated, now), ct) == 1;
    }

    /// <summary>The admins who can open Edu in the portal, so anyone picked here can see what they're given.</summary>
    private async Task<List<User>> CounsellorsAsync(CancellationToken ct)
    {
        var admins = await unitOfWork.Query<User>().AsNoTracking()
            .Where(u => !u.IsDeleted && u.IsActive && u.Role != null && u.Role.BusinessId == null && u.Role.Name.StartsWith("BackOffice"))
            .OrderBy(u => u.FullName).ToListAsync(ct);
        var able = new List<User>();
        foreach (var a in admins)
            if (await access.GetAccessAsync(a.Id, ct) is { } g && (g.IsSuperAdmin || g.Permissions.Contains("admin.edu"))) able.Add(a);
        return able;
    }

    private static ApiResponse<object> CounselClosed() => Fail(StatusCodes.Status409Conflict, "This question has already been answered, closed or taken back", "AlreadyClosed");
}
