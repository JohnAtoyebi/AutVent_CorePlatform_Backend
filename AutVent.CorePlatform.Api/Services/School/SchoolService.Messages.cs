using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.School;

/// <summary>The staff side of parent ↔ teacher messaging.</summary>
public sealed partial class SchoolService
{
    public async Task<ApiResponse<object>> ListThreadsAsync(long userId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        if (RequireFeature(ctx.Profile, "messaging", "Messaging") is { } off) return off;
        var q = unitOfWork.Query<SchoolMessageThread>().Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted);
        // Teachers see their own conversations; school admins see them all.
        if (!ctx.IsAdmin) q = ctx.Staff is null ? q.Where(_ => false) : q.Where(x => x.StaffId == ctx.Staff.Id);
        var threads = await q.OrderByDescending(x => x.LastMessageAtUtc).Take(100).ToListAsync(ct);
        return Ok(await ThreadSummariesAsync(ctx.BusinessId, threads, "Staff", ct));
    }

    internal async Task<List<object>> ThreadSummariesAsync(long businessId, List<SchoolMessageThread> threads, string readerKind, CancellationToken ct)
    {
        var ids = threads.Select(x => x.Id).ToList();
        var studentIds = threads.Where(x => x.StudentId != null).Select(x => x.StudentId!.Value).ToList();
        var guardianIds = threads.Where(x => x.GuardianId != null).Select(x => x.GuardianId!.Value).ToList();
        var students = await unitOfWork.Query<SchoolStudent>().Where(x => studentIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var guardians = await unitOfWork.Query<SchoolGuardian>().Where(x => guardianIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var staff = await StaffNamesAsync(businessId, ct);
        var last = await unitOfWork.Query<SchoolMessage>().Where(x => ids.Contains(x.ThreadId) && !x.IsDeleted)
            .GroupBy(x => x.ThreadId)
            .Select(g => new { ThreadId = g.Key, Last = g.OrderByDescending(m => m.Id).Select(m => new { m.Body, m.SenderName, m.SenderKind }).First() })
            .ToListAsync(ct);
        var unread = await unitOfWork.Query<SchoolMessage>()
            .Where(x => ids.Contains(x.ThreadId) && !x.IsDeleted && x.ReadAtUtc == null &&
                        (readerKind == "Staff" ? x.SenderKind != "Staff" : x.SenderKind == "Staff"))
            .GroupBy(x => x.ThreadId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return threads.Select(t => (object)new
        {
            t.Id, t.Subject, t.LastMessageAtUtc, t.StudentId, t.StaffId,
            student = t.StudentId is { } s ? students.GetValueOrDefault(s) : null,
            parent = t.GuardianId is { } g ? guardians.GetValueOrDefault(g) : null,
            teacher = Name(staff, t.StaffId),
            last = last.FirstOrDefault(x => x.ThreadId == t.Id)?.Last,
            unread = unread.GetValueOrDefault(t.Id)
        }).ToList();
    }

    internal async Task<object> ThreadViewAsync(SchoolMessageThread t, string readerKind, CancellationToken ct)
    {
        var messages = await unitOfWork.Query<SchoolMessage>().Where(x => x.ThreadId == t.Id && !x.IsDeleted).OrderBy(x => x.Id).ToListAsync(ct);
        var now = DateTime.UtcNow;
        var toMark = messages.Where(m => m.ReadAtUtc == null && (readerKind == "Staff" ? m.SenderKind != "Staff" : m.SenderKind == "Staff")).ToList();
        foreach (var m in toMark) { m.ReadAtUtc = now; unitOfWork.Update(m); }
        if (toMark.Count > 0) await unitOfWork.SaveChangesAsync(ct);
        var summary = (await ThreadSummariesAsync(t.BusinessId, [t], readerKind, ct)).First();
        return new
        {
            thread = summary,
            messages = messages.Select(m => new { m.Id, m.SenderName, m.SenderKind, m.Body, at = m.DateCreated, mine = m.SenderKind == readerKind || (readerKind != "Staff" && m.SenderKind != "Staff") })
        };
    }

    public async Task<ApiResponse<object>> GetThreadAsync(long userId, long id, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        var t = await StaffThreadAsync(ctx, id, ct);
        if (t is null) return NotFound("Conversation");
        return Ok(await ThreadViewAsync(t, "Staff", ct));
    }

    public async Task<ApiResponse<object>> ReplyAsync(long userId, long id, SendSchoolMessageRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        if (RequireFeature(ctx.Profile, "messaging", "Messaging") is { } off) return off;
        var t = await StaffThreadAsync(ctx, id, ct);
        if (t is null) return NotFound("Conversation");
        var body = Clip(r.Body, 4000);
        if (body is null) return Bad("Write a message");
        await AddMessageAsync(t, ctx.UserId, ctx.UserName, "Staff", body, ct);
        return Ok(new { t.Id }, "Sent");
    }

    private async Task<SchoolMessageThread?> StaffThreadAsync(SchoolCtx ctx, long id, CancellationToken ct)
    {
        var t = await Find<SchoolMessageThread>(ctx, id, ct);
        if (t is null) return null;
        if (!ctx.IsAdmin && t.StaffId != ctx.Staff?.Id) return null;
        return t;
    }

    internal async Task AddMessageAsync(SchoolMessageThread t, long senderUserId, string senderName, string kind, string body, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        await unitOfWork.CreateAsync(new SchoolMessage
        {
            BusinessId = t.BusinessId,
            ThreadId = t.Id,
            SenderUserId = senderUserId,
            SenderName = senderName,
            SenderKind = kind,
            Body = body,
            IsActive = true,
            CreatedBy = senderUserId.ToString(),
            DateCreated = now
        }, ct);
        t.LastMessageAtUtc = now;
        t.DateUpdated = now;
        unitOfWork.Update(t);
        await unitOfWork.SaveChangesAsync(ct);
    }
}
