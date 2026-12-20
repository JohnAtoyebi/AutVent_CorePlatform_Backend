using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static AutVent.CorePlatform.Api.Services.Edu.EduService;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>Students' "Ask why" questions, for AutVent to answer. See EduService.AskWhy.</summary>
public sealed partial class AdminEduService
{
    private IQueryable<EduQuestionReport> OpenAsks => unitOfWork.Query<EduQuestionReport>()
        .Where(x => !x.IsDeleted && x.Reason == EduReportReason.AskWhy && x.ResolvedAtUtc == null);

    /// <summary>Waiting ones oldest first, so nobody is left behind; closed ones newest first.</summary>
    public async Task<ApiResponse<object>> AsksAsync(string? status, long? subjectId, int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Paging(page, pageSize <= 0 ? 20 : pageSize);
        var closed = status == "Closed";
        // Deleted questions stay: the student still waits for an answer.
        var questions = unitOfWork.Query<EduQuestion>();
        var all = unitOfWork.Query<EduQuestionReport>().AsNoTracking()
            .Where(x => !x.IsDeleted && x.Reason == EduReportReason.AskWhy && (x.ResolvedAtUtc != null) == closed)
            .Join(questions, a => a.QuestionId, q => q.Id, (a, q) => new { a, q });
        var subjects = await unitOfWork.Query<EduSubject>().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var counts = await all.GroupBy(x => x.q.SubjectId).Select(g => new { subjectId = g.Key, n = g.Count() }).ToListAsync(ct);
        var mine = subjectId is { } s ? all.Where(x => x.q.SubjectId == s) : all;
        var total = await mine.CountAsync(ct);
        var ordered = closed ? mine.OrderByDescending(x => x.a.ResolvedAtUtc).ThenByDescending(x => x.a.Id) : mine.OrderBy(x => x.a.Id);
        var rows = await ordered.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        var sessionIds = rows.Where(x => x.a.SessionId != null).Select(x => x.a.SessionId!.Value).Distinct().ToList();
        var sessions = await unitOfWork.Query<EduSession>().AsNoTracking().Where(x => sessionIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var topicIds = rows.Where(x => x.q.TopicId != null).Select(x => x.q.TopicId!.Value).Distinct().ToList();
        var topics = await unitOfWork.Query<EduTopic>().Where(x => topicIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var askIds = rows.Select(x => (long?)x.a.Id).ToList();
        var replies = (await unitOfWork.Query<EduMessage>().AsNoTracking().Where(x => askIds.Contains(x.ReportId) && !x.IsDeleted)
            .OrderBy(x => x.Id).Select(x => new { x.ReportId, x.Body }).ToListAsync(ct)).GroupBy(x => x.ReportId!.Value).ToDictionary(g => g.Key, g => g.Last().Body);
        return Ok(new
        {
            total, page, pageSize,
            subjects = counts.Select(x => new { id = x.subjectId, name = subjects.GetValueOrDefault(x.subjectId) ?? "No subject", count = x.n }).OrderByDescending(x => x.count).ThenBy(x => x.name).ToList(),
            asks = rows.Select(x =>
            {
                var (options, typed) = AsStudentSaw(x.q, x.a.SessionId is { } sid ? sessions.GetValueOrDefault(sid) : null, x.a.SessionIndex);
                return new
                {
                    x.a.Id, x.a.UserId, x.a.UserName, ask = x.a.Note ?? "", askedAt = DateTime.SpecifyKind(x.a.DateCreated, DateTimeKind.Utc),
                    closedAt = x.a.ResolvedAtUtc, closedBy = x.a.ResolvedByName, reply = replies.GetValueOrDefault(x.a.Id),
                    questionId = x.q.Id, subject = subjects.GetValueOrDefault(x.q.SubjectId), topic = x.q.TopicId is { } t ? topics.GetValueOrDefault(t) : null,
                    x.q.Text, x.q.ImageUrl, options, typed,
                    accepted = x.q.Kind == EduQuestionKind.Typed ? Read<List<string>>(x.q.AcceptedJson) ?? [] : [],
                    x.q.Explanation,
                };
            }).ToList(),
        });
    }

    /// <summary>For spam or nonsense: closes it and tells the student nothing.</summary>
    public async Task<ApiResponse<object>> CloseAskAsync(long adminId, long id, CancellationToken ct) =>
        await ClaimAskAsync(adminId, id, ct) ? Ok(new { id }, "Closed without a reply") : AlreadyClosed();

    /// <summary>Answers a student's question and closes it. Closed first, so two admins can't both answer.</summary>
    private async Task<ApiResponse<object>> AnswerAskAsync(long adminId, EduQuestionReport ask, string? body, CancellationToken ct)
    {
        if (MessageError(body) is { } bad) return bad;
        if (!await ClaimAskAsync(adminId, ask.Id, ct)) return AlreadyClosed();
        var sent = false;
        try
        {
            var result = await SendAsync(adminId, ask.UserId, body, ask, null, ct);
            sent = result.StatusCode < 400;
            return result;
        }
        finally
        {
            // Not delivered: back in the list, unless they've asked about it again since.
            if (!sent) await unitOfWork.Query<EduQuestionReport>()
                .Where(x => x.Id == ask.Id && !OpenAsks.Any(o => o.UserId == ask.UserId && o.QuestionId == ask.QuestionId))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ResolvedAtUtc, (DateTime?)null).SetProperty(x => x.ResolvedByName, (string?)null), CancellationToken.None);
        }
    }

    private async Task<bool> ClaimAskAsync(long adminId, long id, CancellationToken ct)
    {
        var name = Clip((await AdminAsync(adminId, ct)).FullName, 200);
        var now = DateTime.UtcNow;
        return await OpenAsks.Where(x => x.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.ResolvedAtUtc, now).SetProperty(x => x.ResolvedByName, name).SetProperty(x => x.DateUpdated, now), ct) == 1;
    }

    private static ApiResponse<object> AlreadyClosed() => Fail(StatusCodes.Status409Conflict, "Someone has already answered or closed this question", "AlreadyClosed");
}
