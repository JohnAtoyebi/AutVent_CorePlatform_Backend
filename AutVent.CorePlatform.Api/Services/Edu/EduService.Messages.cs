using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// Private messages between AutVent and one person on Edu. AutVent always writes first (a reply to a question they
/// asked about or reported, or a message from Students &amp; parents); after that they can write back.
/// </summary>
public sealed partial class EduService
{
    internal const int MaxMessageLength = 2000;
    private const int MessagesShown = 200;
    private const int MessagesPerDay = 100;

    /// <summary>Whether AutVent has ever written to them, and how many of its messages they haven't opened.</summary>
    private async Task<(bool Any, int Unread)> MyMessageCountsAsync(long userId, CancellationToken ct)
    {
        var c = await unitOfWork.Query<EduConversation>().AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        if (c is null) return (false, 0);
        return (true, await unitOfWork.Query<EduMessage>().CountAsync(x => x.ConversationId == c.Id && x.FromAutVent && x.Id > c.StudentReadId && !x.IsDeleted, ct));
    }

    /// <summary>For the alert on every Edu page: how many are unread, and the start of the newest one.</summary>
    public async Task<ApiResponse<object>> MyUnreadMessagesAsync(long userId, CancellationToken ct)
    {
        var (any, unread) = await MyMessageCountsAsync(userId, ct);
        var last = unread == 0 ? null : await unitOfWork.Query<EduMessage>().AsNoTracking()
            .Where(x => x.FromAutVent && !x.IsDeleted && unitOfWork.Query<EduConversation>().Any(c => c.Id == x.ConversationId && c.UserId == userId))
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        return Ok(new
        {
            any, unread,
            latest = last is null ? null : new { last.Id, senderName = $"{FirstWord(last.SenderName)} from AutVent", preview = last.Body.Length > 120 ? last.Body[..120] + "…" : last.Body },
        });
    }

    public async Task<ApiResponse<object>> MyMessagesAsync(long userId, CancellationToken ct)
    {
        var (_, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var c = await unitOfWork.Query<EduConversation>().AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        return Ok(new { canWrite = c is not null, seenUpTo = c?.AdminReadId ?? 0, messages = c is null ? [] : await MessageRowsAsync(c.Id, false, ct) });
    }

    public async Task<ApiResponse<object>> SendMyMessageAsync(long userId, string? body, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (MessageError(body) is { } bad) return bad;
        var c = await unitOfWork.Query<EduConversation>().AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        if (c is null) return Fail(StatusCodes.Status403Forbidden, "You can write here once AutVent has messaged you. Use Contact us instead.", "NotStarted");
        var since = DateTime.UtcNow.AddDays(-1);
        if (await unitOfWork.Query<EduMessage>().CountAsync(x => x.ConversationId == c.Id && !x.FromAutVent && x.DateCreated > since, ct) >= MessagesPerDay)
            return Fail(StatusCodes.Status429TooManyRequests, "You've sent a lot of messages today. Try again tomorrow.", "DailyLimit");
        await AddMessageAsync(c.Id, ctx!.User, false, body!, null, null, ct);
        return Ok(new { sent = true }, "Message sent");
    }

    public async Task<ApiResponse<object>> ReadMyMessagesAsync(long userId, long upTo, CancellationToken ct)
    {
        var c = await unitOfWork.Query<EduConversation>().AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        if (c is not null) await MarkReadAsync(c.Id, false, upTo, ct);
        return Ok(new { read = true });
    }

    // ---------------------------------------------------------------- shared with the admin side

    internal static ApiResponse<object>? MessageError(string? body) =>
        string.IsNullOrWhiteSpace(body) ? Bad("Write a message first")
        : body.Trim().Length > MaxMessageLength ? Bad($"Keep messages under {MaxMessageLength:N0} characters") : null;

    /// <summary>The latest messages, oldest first. Students see an admin's first name only.</summary>
    internal async Task<List<object>> MessageRowsAsync(long conversationId, bool forAdmin, CancellationToken ct)
    {
        var rows = await unitOfWork.Query<EduMessage>().AsNoTracking()
            .Where(x => x.ConversationId == conversationId && !x.IsDeleted).OrderByDescending(x => x.Id).Take(MessagesShown).ToListAsync(ct);
        var reportIds = rows.Where(x => x.ReportId != null).Select(x => x.ReportId!.Value).ToList();
        var asks = await unitOfWork.Query<EduQuestionReport>().Where(x => reportIds.Contains(x.Id) && x.Reason == EduReportReason.AskWhy)
            .ToDictionaryAsync(x => x.Id, x => x.Note, ct);
        var counselIds = rows.Where(x => x.CounselRequestId != null).Select(x => x.CounselRequestId!.Value).ToList();
        var counsel = await unitOfWork.Query<EduCounselRequest>().Where(x => counselIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Question, ct);
        return rows.OrderBy(x => x.Id).Select(x => (object)new
        {
            x.Id, x.FromAutVent, x.Body, x.QuestionText,
            // What the student asked, when this answers an "Ask why" or a question for a counsellor, and not a report.
            ask = x.ReportId is { } rid ? asks.GetValueOrDefault(rid) : x.CounselRequestId is { } cid ? counsel.GetValueOrDefault(cid) : null,
            questionId = forAdmin ? x.QuestionId : null,
            senderName = x.FromAutVent && !forAdmin ? $"{FirstWord(x.SenderName)} from AutVent" : x.SenderName,
            sentAt = DateTime.SpecifyKind(x.DateCreated, DateTimeKind.Utc),
        }).ToList();
    }

    /// <summary>Marks the other side's messages read, up to the last one that was on screen. Never moves backwards.</summary>
    internal async Task MarkReadAsync(long conversationId, bool byAutVent, long upTo, CancellationToken ct)
    {
        var last = await unitOfWork.Query<EduMessage>().Where(x => x.ConversationId == conversationId && x.Id <= upTo).MaxAsync(x => (long?)x.Id, ct) ?? 0;
        if (last == 0) return;
        var q = unitOfWork.Query<EduConversation>().Where(x => x.Id == conversationId);
        if (byAutVent) await q.Where(x => x.AdminReadId < last).ExecuteUpdateAsync(s => s.SetProperty(x => x.AdminReadId, last), ct);
        else await q.Where(x => x.StudentReadId < last).ExecuteUpdateAsync(s => s.SetProperty(x => x.StudentReadId, last), ct);
    }

    /// <summary>AutVent writes to one person, about a question they reported or asked a counsellor when there is one. Emails them unless an earlier message is still waiting.</summary>
    internal async Task SendFromAutVentAsync(User admin, User to, string body, EduQuestionReport? report, EduCounselRequest? counsel, CancellationToken ct)
    {
        var c = await unitOfWork.Query<EduConversation>().AsNoTracking().FirstOrDefaultAsync(x => x.UserId == to.Id && !x.IsDeleted, ct);
        if (c is null)
        {
            c = new EduConversation { UserId = to.Id, IsActive = true, CreatedBy = admin.EmailAddress, DateCreated = DateTime.UtcNow };
            await unitOfWork.CreateAsync(c, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }
        var waiting = await unitOfWork.Query<EduMessage>().AnyAsync(x => x.ConversationId == c.Id && x.FromAutVent && x.Id > c.StudentReadId && !x.IsDeleted, ct);
        var m = await AddMessageAsync(c.Id, admin, true, body, report, counsel, ct);
        // A reply to a report or a counselling question always emails: each one answers a different question.
        if ((waiting && report is null && counsel is null) || string.IsNullOrWhiteSpace(to.EmailAddress)) return;
        var ask = report?.Reason == EduReportReason.AskWhy ? report.Note : counsel?.Question;
        var about = m.QuestionText is null ? "" : ChildBlock(ask is null ? "The question you reported" : "The question", [m.QuestionText.Length > 300 ? m.QuestionText[..300] + "…" : m.QuestionText]);
        if (ask is not null) about += ChildBlock("You asked", ask.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        Queue(EmailTemplates.EduNotice(
            to.EmailAddress, to.FullName,
            subject: counsel is not null ? "Your student counsellor replied" : report is null ? "You have a message from AutVent Edu" : ask is null ? "About the question you reported" : "We answered your question",
            eyebrow: "Message from AutVent",
            heading: counsel is not null ? "Your student counsellor replied" : report is null ? "You have a message" : ask is null ? "We looked at your question" : "We answered your question",
            intro: report is null || ask is not null ? "" : "Thanks for telling us about it.",
            bodyHtml: about + ChildBlock($"{FirstWord(admin.FullName)} from AutVent wrote", m.Body.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)),
            ctaLabel: "Read and reply", ctaLink: $"{EduBase()}/messages",
            footerHtml: Enc("You're getting this because AutVent wrote to you about your AutVent Edu account. To answer, use the button: replies to this email aren't read."),
            kind: "edu-message", options: emailOptions), to.Id);
    }

    private async Task<EduMessage> AddMessageAsync(long conversationId, User sender, bool fromAutVent, string body, EduQuestionReport? report, EduCounselRequest? counsel, CancellationToken ct)
    {
        var text = body.Trim();
        var now = DateTime.UtcNow;
        var m = new EduMessage
        {
            ConversationId = conversationId, SenderUserId = sender.Id, SenderName = Clip(sender.FullName, 200) ?? (fromAutVent ? "AutVent" : "Student"),
            FromAutVent = fromAutVent, Body = text, ReportId = report?.Id, CounselRequestId = counsel?.Id, QuestionId = report?.QuestionId,
            // A copy, so the message still makes sense after the question is fixed or deleted.
            QuestionText = report is null ? null : Clip(await unitOfWork.Query<EduQuestion>().Where(x => x.Id == report.QuestionId).Select(x => x.Text).FirstOrDefaultAsync(ct), 1000),
            IsActive = true, CreatedBy = sender.Id.ToString(), DateCreated = now,
        };
        await unitOfWork.CreateAsync(m, ct);
        await unitOfWork.SaveChangesAsync(ct);
        var preview = text.Length > 160 ? text[..160] + "…" : text;
        // Only these columns, so a read or a message arriving at the same moment isn't undone.
        await unitOfWork.Query<EduConversation>().Where(x => x.Id == conversationId).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.LastMessageAtUtc, now).SetProperty(x => x.LastMessagePreview, preview).SetProperty(x => x.LastFromAutVent, fromAutVent), ct);
        return m;
    }

    private static string FirstWord(string? name) => name?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Someone";
}
