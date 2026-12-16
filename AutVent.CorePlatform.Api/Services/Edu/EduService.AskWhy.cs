using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// "Ask why": a student asks AutVent to explain an answer they can already see. Kept with question reports
/// (reason <see cref="EduReportReason.AskWhy"/>) but listed apart: nothing is wrong with the question. Replying answers and closes it.
/// </summary>
public sealed partial class EduService
{
    private const int AsksPerDay = 20;

    public async Task<ApiResponse<object>> AskWhyAsync(long userId, long id, AskWhyEduRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var session = await unitOfWork.Query<EduSession>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId && !x.IsDeleted, ct);
        if (session is null) return NotFound("Session");
        var items = Read<List<Item>>(session.ItemsJson) ?? [];
        if (r.Index < 0 || r.Index >= items.Count) return Bad("No such question");
        var text = r.Question?.Trim();
        if (string.IsNullOrEmpty(text)) return Bad("Write your question first");
        if (text.Length > 1000) return Bad("Keep your question under 1,000 characters");
        // Asking before the answer shows would be a way to get help in a running test.
        if (session.Status != "Submitted" && !(Read<List<int>>(session.CheckedJson) ?? []).Contains(r.Index))
            return Bad("You can ask once you've seen the answer");

        var questionId = items[r.Index].Q;
        if (!await unitOfWork.Query<EduQuestion>().AnyAsync(x => x.Id == questionId && !x.IsDeleted, ct)) return NotFound("Question");
        var mine = unitOfWork.Query<EduQuestionReport>().Where(x => x.UserId == userId && x.Reason == EduReportReason.AskWhy && !x.IsDeleted);
        if (await mine.AnyAsync(x => x.QuestionId == questionId && x.ResolvedAtUtc == null, ct))
            return AlreadyAsked();
        var now = DateTime.UtcNow;
        if (await mine.CountAsync(x => x.DateCreated > now.AddDays(-1), ct) >= AsksPerDay)
            return Fail(StatusCodes.Status429TooManyRequests, $"You can ask {AsksPerDay} questions a day. Try again tomorrow.", "DailyLimit");
        await unitOfWork.CreateAsync(new EduQuestionReport
        {
            QuestionId = questionId, UserId = userId, UserName = Clip(ctx!.User.FullName, 200) ?? "Student", Reason = EduReportReason.AskWhy, Note = text,
            SessionId = session.Id, SessionIndex = r.Index, IsActive = true, CreatedBy = userId.ToString(), DateCreated = now,
        }, ct);
        try { await unitOfWork.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { return AlreadyAsked(); } // Send tapped twice
        return Ok(new { asked = true }, "Question sent");
    }

    private static ApiResponse<object> AlreadyAsked() =>
        Fail(StatusCodes.Status409Conflict, "You've already asked about this one. We'll reply in Messages.", "AlreadyAsked");

    /// <summary>Where each question the student asked about stands: Open, or Answered once AutVent has replied.</summary>
    private async Task<Dictionary<long, string>> MyAsksAsync(long userId, List<long> questionIds, CancellationToken ct)
    {
        var rows = await unitOfWork.Query<EduQuestionReport>().AsNoTracking()
            .Where(x => x.UserId == userId && x.Reason == EduReportReason.AskWhy && questionIds.Contains(x.QuestionId) && !x.IsDeleted)
            .Select(x => new { x.Id, x.QuestionId, open = x.ResolvedAtUtc == null, answered = unitOfWork.Query<EduMessage>().Any(m => m.ReportId == x.Id && !m.IsDeleted) })
            .ToListAsync(ct);
        return rows.Where(x => x.open || x.answered).GroupBy(x => x.QuestionId)
            .ToDictionary(g => g.Key, g => g.Any(x => x.open) ? "Open" : "Answered");
    }

    /// <summary>The options in the order this student saw them (each test shuffles them), so "why not A?" means the same A to whoever replies.</summary>
    internal static (List<object> Options, string? Typed) AsStudentSaw(EduQuestion q, EduSession? session, int? index)
    {
        var texts = Read<List<string>>(q.OptionsJson) ?? [];
        var item = index is { } i && session is not null ? (Read<List<Item>>(session.ItemsJson) ?? []).ElementAtOrDefault(i) : null;
        if (item is not null && item.Q != q.Id) item = null;
        int? chosen = item is not null && (Read<Dictionary<int, int>>(session!.AnswersJson) ?? []).TryGetValue(index!.Value, out var c) ? c : null;
        var typed = item is null ? null : (Read<Dictionary<int, string>>(session!.TypedJson) ?? []).GetValueOrDefault(index!.Value);
        if (q.Kind == EduQuestionKind.Typed) return ([], typed);
        var order = item?.O ?? Enumerable.Range(0, texts.Count).ToList();
        return (order.Select((o, shown) => (object)new { text = texts.ElementAtOrDefault(o) ?? "", correct = o == q.AnswerIndex, chosen = chosen == shown }).ToList(), null);
    }
}
