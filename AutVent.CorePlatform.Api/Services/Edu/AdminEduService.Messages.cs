using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static AutVent.CorePlatform.Api.Services.Edu.EduService;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>AutVent's side of private messages with people on Edu. See EduService.Messages.</summary>
public sealed partial class AdminEduService
{
    /// <summary>Conversations, those with something new from the student first.</summary>
    public async Task<ApiResponse<object>> MessagesAsync(string? search, bool unreadOnly, int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Paging(page, pageSize <= 0 ? 25 : pageSize);
        var messages = unitOfWork.Query<EduMessage>().Where(m => !m.IsDeleted && !m.FromAutVent);
        var q = unitOfWork.Query<EduConversation>().AsNoTracking().Where(x => !x.IsDeleted && x.LastMessageAtUtc != null)
            .Join(unitOfWork.Query<User>(), c => c.UserId, u => u.Id, (c, u) => new
            {
                c, u.FullName, u.EmailAddress, unread = messages.Count(m => m.ConversationId == c.Id && m.Id > c.AdminReadId),
            });
        if (unreadOnly) q = q.Where(x => x.unread > 0);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = $"%{search.Trim()}%";
            q = q.Where(x => EF.Functions.ILike(x.FullName, term) || EF.Functions.ILike(x.EmailAddress, term));
        }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(x => x.unread > 0).ThenByDescending(x => x.c.LastMessageAtUtc)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return Ok(new
        {
            total, page, pageSize,
            conversations = rows.Select(x => new
            {
                x.c.UserId, name = x.FullName, email = x.EmailAddress, x.unread, preview = x.c.LastMessagePreview, x.c.LastFromAutVent,
                lastMessageAt = x.c.LastMessageAtUtc,
            }).ToList(),
        });
    }

    /// <summary>
    /// Everything on Edu waiting for AutVent, for the counts on the admin's menu and tabs: messages nobody has opened, questions
    /// without a reply, and applications, questions, reviews, course requests and withdrawals to decide.
    /// </summary>
    public async Task<ApiResponse<object>> UnreadMessagesAsync(CancellationToken ct) =>
        Ok(new
        {
            unread = await unitOfWork.Query<EduConversation>().CountAsync(c => !c.IsDeleted
                && unitOfWork.Query<EduMessage>().Any(m => m.ConversationId == c.Id && !m.FromAutVent && m.Id > c.AdminReadId && !m.IsDeleted), ct),
            asks = await OpenAsks.CountAsync(x => unitOfWork.Query<EduQuestion>().Any(q => q.Id == x.QuestionId), ct),
            counsel = await OpenCounsel.CountAsync(ct),
            organisations = await unitOfWork.Query<EduOrganisation>().CountAsync(x => !x.IsDeleted && x.Status == EduOrganisationStatus.Applied, ct),
            tutors = await unitOfWork.Query<EduTutor>().CountAsync(x => !x.IsDeleted && x.Status == EduTutorStatus.Applied, ct),
            questions = await unitOfWork.Query<EduQuestion>().CountAsync(x => !x.IsDeleted && x.CourseId == null && x.Status == EduQuestionStatus.Pending, ct),
            reported = await ReportedQuestions.CountAsync(ct),
            reviews = await ReviewsToDecide.CountAsync(ct),
            // Several students can ask for the same course; that's one thing to do.
            courseGuide = await unitOfWork.Query<EduCourseGuideRequest>().Where(x => !x.IsDeleted && x.Status == EduCourseGuideRequestStatus.Open)
                .Select(x => x.CourseKey).Distinct().CountAsync(ct),
            withdrawals = await unitOfWork.Query<EduWithdrawal>()
                .CountAsync(x => !x.IsDeleted && (x.Status == EduWithdrawalStatus.PendingApproval || x.Status == EduWithdrawalStatus.AwaitingOtp), ct),
        });

    /// <summary>Questions with a report nobody has dealt with, each once.</summary>
    private IQueryable<long> ReportedQuestions => unitOfWork.Query<EduQuestionReport>()
        .Where(x => !x.IsDeleted && x.ResolvedAtUtc == null && x.Reason != EduReportReason.AskWhy)
        .Where(x => unitOfWork.Query<EduQuestion>().Any(q => q.Id == x.QuestionId && !q.IsDeleted))
        .Select(x => x.QuestionId).Distinct();

    public async Task<ApiResponse<object>> MessageThreadAsync(long userId, CancellationToken ct)
    {
        var (user, profile) = await PersonAsync(userId, ct);
        if (user is null || profile is null) return NotFound("Person");
        var c = await unitOfWork.Query<EduConversation>().AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        return Ok(new
        {
            userId, name = user.FullName, email = user.EmailAddress, profile.IsStudent, profile.IsParent, profile.IsSuspended,
            seenUpTo = c?.StudentReadId ?? 0,
            messages = c is null ? [] : await edu.MessageRowsAsync(c.Id, true, ct),
        });
    }

    public async Task<ApiResponse<object>> SendMessageAsync(long adminId, long userId, string? body, CancellationToken ct) =>
        await SendAsync(adminId, userId, body, null, null, ct);

    /// <summary>Answers the one student who sent this report. Nobody else sees it, even if others reported the same question.</summary>
    public async Task<ApiResponse<object>> ReplyToReportAsync(long adminId, long reportId, string? body, CancellationToken ct)
    {
        var report = await unitOfWork.Query<EduQuestionReport>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == reportId && !x.IsDeleted, ct);
        return report is null ? NotFound("Report")
            : report.Reason == EduReportReason.AskWhy ? await AnswerAskAsync(adminId, report, body, ct)
            : await SendAsync(adminId, report.UserId, body, report, null, ct);
    }

    public async Task<ApiResponse<object>> ReadMessagesAsync(long userId, long upTo, CancellationToken ct)
    {
        var c = await unitOfWork.Query<EduConversation>().AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        if (c is not null) await edu.MarkReadAsync(c.Id, true, upTo, ct);
        return Ok(new { read = true });
    }

    private async Task<ApiResponse<object>> SendAsync(long adminId, long userId, string? body, EduQuestionReport? report, EduCounselRequest? counsel, CancellationToken ct)
    {
        if (MessageError(body) is { } bad) return bad;
        var (user, profile) = await PersonAsync(userId, ct);
        if (user is null || profile is null) return NotFound("Person");
        if (profile.IsSuspended) return Bad($"{user.FullName} is suspended from Edu, so they can't open messages. Restore them first.");
        await edu.SendFromAutVentAsync(await AdminAsync(adminId, ct), user, body!, report, counsel, ct);
        return Ok(new { userId }, $"Sent to {user.FullName}");
    }

    private async Task<(User? User, EduProfile? Profile)> PersonAsync(long userId, CancellationToken ct) =>
        (await unitOfWork.Query<User>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId && !x.IsDeleted, ct),
         await unitOfWork.Query<EduProfile>().AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct));
}
