using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// Private messages between a student and an organisation they joined. One conversation each, which every tutor there can read;
/// no other student can. It closes when the student leaves.
/// </summary>
public sealed partial class EduService
{
    private const int MessageLength = 2000;
    private const int StudentMessagesPerDay = 30;
    private const int ConversationLength = 200;

    private IQueryable<EduOrganisationMessage> Messages => unitOfWork.Query<EduOrganisationMessage>().Where(x => !x.IsDeleted);

    /// <summary>How many students have written something nobody at the organisation has opened.</summary>
    private Task<int> UnreadConversationsAsync(long organisationId, CancellationToken ct) =>
        OrganisationMembers.CountAsync(m => m.OrganisationId == organisationId
            && Messages.Any(x => x.OrganisationId == organisationId && x.StudentUserId == m.UserId && !x.FromOrganisation && x.Id > m.OrganisationReadId), ct);

    /// <summary>Students who are talking with the organisation, latest first.</summary>
    public async Task<ApiResponse<object>> OrganisationConversationsAsync(long userId, long id, CancellationToken ct)
    {
        var (_, err) = await OrganisationForAsync(userId, id, false, ct);
        if (err is not null) return err;
        var rows = await OrganisationMembers.Where(m => m.OrganisationId == id)
            .Join(unitOfWork.Query<User>().Where(u => !u.IsDeleted), m => m.UserId, u => u.Id, (m, u) => new { m, u.FullName })
            .Select(x => new
            {
                x.m.UserId, name = x.FullName, x.m.OrganisationReadId,
                last = Messages.Where(y => y.OrganisationId == id && y.StudentUserId == x.m.UserId).OrderByDescending(y => y.Id).FirstOrDefault(),
                unread = Messages.Count(y => y.OrganisationId == id && y.StudentUserId == x.m.UserId && !y.FromOrganisation && y.Id > x.m.OrganisationReadId),
            })
            .Where(x => x.last != null).OrderByDescending(x => x.last!.Id).Take(200).AsNoTracking().ToListAsync(ct);
        return Ok(new
        {
            conversations = rows.Select(x => new
            {
                x.UserId, x.name, x.unread, preview = x.last!.Body.Length > 120 ? x.last.Body[..120] + "…" : x.last.Body, x.last.FromOrganisation,
                at = DateTime.SpecifyKind(x.last.DateCreated, DateTimeKind.Utc),
            }).ToList(),
        });
    }

    /// <summary>One student's conversation, for a tutor. Opening it marks it read for the whole team.</summary>
    public async Task<ApiResponse<object>> OrganisationConversationAsync(long userId, long id, long studentUserId, CancellationToken ct)
    {
        var (_, err) = await OrganisationForAsync(userId, id, false, ct);
        if (err is not null) return err;
        var m = await OrganisationMembers.FirstOrDefaultAsync(x => x.OrganisationId == id && x.UserId == studentUserId, ct);
        if (m is null) return NotFound("Student");
        var name = await unitOfWork.Query<User>().Where(x => x.Id == studentUserId).Select(x => x.FullName).FirstOrDefaultAsync(ct);
        return Ok(new { studentName = name, messages = await ConversationAsync(m, readByStudent: false, ct) });
    }

    /// <summary>The student's own conversation with an organisation they're in.</summary>
    public async Task<ApiResponse<object>> MyConversationAsync(long userId, long id, CancellationToken ct)
    {
        var (o, m, err) = await MyOrganisationAsync(userId, id, ct);
        if (err is not null) return err;
        return Ok(new { organisation = o!.Name, messages = await ConversationAsync(m!, readByStudent: true, ct) });
    }

    private async Task<(EduOrganisation? Org, EduOrganisationMember? Member, ApiResponse<object>? Error)> MyOrganisationAsync(long userId, long id, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return (null, null, err);
        if (Feature(ctx!.Config.Features.Organisations, "Organisations") is { } off) return (null, null, off);
        var m = await OrganisationMembers.FirstOrDefaultAsync(x => x.OrganisationId == id && x.UserId == userId, ct);
        var o = m is null ? null : await Organisations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Status == EduOrganisationStatus.Approved, ct);
        return o is null ? (null, null, NotFound("Organisation")) : (o, m, null);
    }

    private async Task<List<object>> ConversationAsync(EduOrganisationMember m, bool readByStudent, CancellationToken ct)
    {
        var rows = await Messages.AsNoTracking().Where(x => x.OrganisationId == m.OrganisationId && x.StudentUserId == m.UserId)
            .OrderByDescending(x => x.Id).Take(ConversationLength).ToListAsync(ct);
        var noticeIds = rows.Where(x => x.NoticeId != null).Select(x => x.NoticeId!.Value).Distinct().ToList();
        var titles = noticeIds.Count == 0 ? [] : await unitOfWork.Query<EduOrganisationNotice>().Where(x => noticeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Title, ct);
        var last = rows.Count == 0 ? 0 : rows[0].Id;
        if (last > (readByStudent ? m.StudentReadId : m.OrganisationReadId))
        {
            if (readByStudent) m.StudentReadId = last; else m.OrganisationReadId = last;
            unitOfWork.Update(m);
            await unitOfWork.SaveChangesAsync(ct);
        }
        rows.Reverse();
        return rows.Select(x => (object)new
        {
            x.Id, x.FromOrganisation, x.AuthorName, x.Body, about = x.NoticeId is { } n ? titles.GetValueOrDefault(n) : null, sentAt = DateTime.SpecifyKind(x.DateCreated, DateTimeKind.Utc),
        }).ToList();
    }

    private static (string? Body, ApiResponse<object>? Error) MessageBody(string? raw)
    {
        var body = raw?.Trim().Replace("\r\n", "\n");
        if (string.IsNullOrEmpty(body)) return (null, Bad("Write a message"));
        return body.Length > MessageLength ? (null, Bad($"Keep a message to {MessageLength:N0} characters")) : (body, null);
    }

    /// <summary>A student writes to their organisation, on their own or in reply to an announcement.</summary>
    public async Task<ApiResponse<object>> MessageOrganisationAsync(long userId, long id, SendEduOrganisationMessageRequest r, CancellationToken ct)
    {
        var (o, m, err) = await MyOrganisationAsync(userId, id, ct);
        if (err is not null) return err;
        var (body, bad) = MessageBody(r.Body);
        if (bad is not null) return bad;
        if (r.NoticeId is { } n && !await Notices.AnyAsync(x => x.Id == n && x.OrganisationId == id, ct)) return NotFound("Announcement");
        if (await Messages.CountAsync(x => x.OrganisationId == id && x.AuthorUserId == userId && x.DateCreated >= DayStartUtc(), ct) >= StudentMessagesPerDay)
            return Fail(StatusCodes.Status429TooManyRequests, "You've sent a lot of messages today. Try again tomorrow.", "TooMany");
        var sent = await AddOrganisationMessageAsync(m!, userId, false, body!, r.NoticeId, ct);
        return Ok(new { sent.Id }, $"Sent to {o!.Name}");
    }

    /// <summary>A tutor writes to one student. The student is emailed that it's there, once, until they open it.</summary>
    public async Task<ApiResponse<object>> MessageStudentAsync(long userId, long id, long studentUserId, SendEduOrganisationMessageRequest r, CancellationToken ct)
    {
        var (o, err) = await OrganisationForAsync(userId, id, false, ct);
        if (err is not null) return err;
        var m = await OrganisationMembers.FirstOrDefaultAsync(x => x.OrganisationId == id && x.UserId == studentUserId, ct);
        if (m is null) return NotFound("Student");
        var (body, bad) = MessageBody(r.Body);
        if (bad is not null) return bad;
        var told = await Messages.AnyAsync(x => x.OrganisationId == id && x.StudentUserId == studentUserId && x.FromOrganisation && x.Id > m.StudentReadId, ct);
        var sent = await AddOrganisationMessageAsync(m, userId, true, body!, null, ct);
        if (!told) await QueueNewMessageAsync(o!, studentUserId, ct);
        return Ok(new { sent.Id }, "Sent");
    }

    private async Task<EduOrganisationMessage> AddOrganisationMessageAsync(EduOrganisationMember m, long authorId, bool fromOrganisation, string body, long? noticeId, CancellationToken ct)
    {
        var message = new EduOrganisationMessage
        {
            OrganisationId = m.OrganisationId, StudentUserId = m.UserId, FromOrganisation = fromOrganisation, AuthorUserId = authorId, NoticeId = noticeId, Body = body,
            AuthorName = await unitOfWork.Query<User>().Where(x => x.Id == authorId).Select(x => x.FullName).FirstAsync(ct),
            IsActive = true, CreatedBy = authorId.ToString(), DateCreated = DateTime.UtcNow
        };
        await unitOfWork.CreateAsync(message, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return message;
    }

    /// <summary>Only says there's a message: what it says stays in Edu.</summary>
    private async Task QueueNewMessageAsync(EduOrganisation o, long studentUserId, CancellationToken ct)
    {
        var p = await unitOfWork.Query<EduProfile>().FirstOrDefaultAsync(x => x.UserId == studentUserId && !x.IsDeleted && !x.IsSuspended && x.EmailNews, ct);
        var u = p is null ? null : await unitOfWork.Query<User>().FirstOrDefaultAsync(x => x.Id == studentUserId && !x.IsDeleted, ct);
        if (u is null) return;
        var token = await EmailTokenAsync(p!, ct);
        TryEmail(u.Id, "edu-organisation-message", () => EmailTemplates.EduNotice(u.EmailAddress, u.FullName,
            subject: $"{o.Name} sent you a message", eyebrow: o.Name, heading: "You have a new message",
            intro: $"{o.Name} wrote to you on AutVent Edu. Sign in to read it and reply.", bodyHtml: "",
            ctaLabel: "Read your message", ctaLink: $"{EduBase()}/announcements?chat={o.Id}",
            footerHtml: Footer($"You're getting this because you joined {o.Name} on AutVent Edu.", token, EmailKinds.News),
            kind: "edu-organisation-message", options: emailOptions));
    }
}
