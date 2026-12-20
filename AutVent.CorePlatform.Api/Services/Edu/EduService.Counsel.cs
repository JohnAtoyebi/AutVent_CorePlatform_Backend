using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// "Speak to a student counsellor": a student asks about courses, subjects, admission or studying, and someone at AutVent
/// answers in their private messages. Not for emotional support.
/// </summary>
public sealed partial class EduService
{
    private const int CounselPerDay = 5;

    /// <summary>What this student has asked, newest first, with the answers. Still readable while the feature is off.</summary>
    public async Task<ApiResponse<object>> MyCounselAsync(long userId, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var rows = await unitOfWork.Query<EduCounselRequest>().AsNoTracking()
            .Where(x => x.UserId == userId && !x.IsDeleted && x.Status != EduCounselStatus.Withdrawn)
            .OrderByDescending(x => x.Id).Take(30).ToListAsync(ct);
        var replies = await CounselRepliesAsync(rows.Select(x => x.Id).ToList(), ct);
        return Ok(new
        {
            enabled = ctx!.Config.Features.Counselling,
            requests = rows.Select(x => new
            {
                x.Id, x.Topic, x.Question, x.CourseWanted, x.SchoolWanted, x.Status,
                askedAt = DateTime.SpecifyKind(x.DateCreated, DateTimeKind.Utc),
                reply = replies.TryGetValue(x.Id, out var m)
                    ? new { body = m.Body, from = FirstWord(m.SenderName), sentAt = DateTime.SpecifyKind(m.DateCreated, DateTimeKind.Utc) } : null,
            }).ToList(),
        });
    }

    public async Task<ApiResponse<object>> AskCounsellorAsync(long userId, AskEduCounsellorRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.Counselling, "Speaking to a student counsellor") is { } off) return off;
        if (ctx.Profile?.IsStudent != true) return Fail(StatusCodes.Status403Forbidden, "Only students can ask a student counsellor", "StudentsOnly");
        if (!EduCounselTopic.All.Contains(r.Topic)) return Bad("Choose what your question is about");
        var text = r.Question?.Trim();
        if (string.IsNullOrEmpty(text)) return Bad("Write your question first");
        if (text.Length > 1000) return Bad("Keep your question under 1,000 characters");
        var mine = unitOfWork.Query<EduCounselRequest>().Where(x => x.UserId == userId && !x.IsDeleted);
        if (await mine.AnyAsync(x => x.Status == EduCounselStatus.Open, ct)) return CounselWaiting();
        var now = DateTime.UtcNow;
        if (await mine.CountAsync(x => x.DateCreated > now.AddDays(-1), ct) >= CounselPerDay)
            return Fail(StatusCodes.Status429TooManyRequests, $"You can ask {CounselPerDay} questions a day. Try again tomorrow.", "DailyLimit");
        await unitOfWork.CreateAsync(new EduCounselRequest
        {
            UserId = userId, UserName = Clip(ctx.User.FullName, 200) ?? "Student", Topic = r.Topic!, Question = text,
            CourseWanted = Clip(r.CourseWanted, 120), SchoolWanted = Clip(r.SchoolWanted, 120),
            IsActive = true, CreatedBy = userId.ToString(), DateCreated = now,
        }, ct);
        try { await unitOfWork.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { return CounselWaiting(); } // Send tapped twice
        return Ok(new { asked = true }, "Question sent");
    }

    /// <summary>Takes back a question nobody has answered yet.</summary>
    public async Task<ApiResponse<object>> WithdrawCounselAsync(long userId, long id, CancellationToken ct)
    {
        var (_, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var now = DateTime.UtcNow;
        var done = await unitOfWork.Query<EduCounselRequest>()
            .Where(x => x.Id == id && x.UserId == userId && x.Status == EduCounselStatus.Open && !x.IsDeleted)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, EduCounselStatus.Withdrawn).SetProperty(x => x.ClosedAtUtc, now).SetProperty(x => x.DateUpdated, now), ct);
        return done == 1 ? Ok(new { id }, "Question taken back")
            : Fail(StatusCodes.Status409Conflict, "This question has already been answered or closed", "AlreadyClosed");
    }

    private static ApiResponse<object> CounselWaiting() =>
        Fail(StatusCodes.Status409Conflict, "You already have a question waiting. You can ask another once it's answered.", "AlreadyAsked");

    /// <summary>Tells an admin that someone gave them a student's question. Skipped when the admin portal's address isn't set.</summary>
    internal void QueueCounselGiven(User counsellor, EduCounselRequest r)
    {
        if (string.IsNullOrWhiteSpace(counsellor.EmailAddress) || !Uri.TryCreate(appOptions.Value.AdminLoginUrl, UriKind.Absolute, out var portal)) return;
        Queue(EmailTemplates.EduNotice(
            counsellor.EmailAddress, counsellor.FullName,
            subject: "A student is waiting for your advice", eyebrow: "Student counselling", heading: "A student question for you",
            intro: "It was given to you in the admin portal.",
            bodyHtml: ChildBlock($"{FirstWord(r.UserName)} asked", r.Question.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)),
            ctaLabel: "Answer it", ctaLink: $"{portal.GetLeftPart(UriPartial.Authority)}/admin/edu/counsel?assigned=me",
            footerHtml: Enc("You're getting this because you help run AutVent Edu. To answer, use the button: replies to this email aren't read."),
            kind: "edu-counsel-given", options: emailOptions), counsellor.Id);
    }

    /// <summary>The message that answered each question.</summary>
    internal async Task<Dictionary<long, EduMessage>> CounselRepliesAsync(List<long> requestIds, CancellationToken ct) =>
        (await unitOfWork.Query<EduMessage>().AsNoTracking()
            .Where(x => x.CounselRequestId != null && requestIds.Contains(x.CounselRequestId.Value) && !x.IsDeleted).OrderBy(x => x.Id).ToListAsync(ct))
        .GroupBy(x => x.CounselRequestId!.Value).ToDictionary(g => g.Key, g => g.Last());
}
