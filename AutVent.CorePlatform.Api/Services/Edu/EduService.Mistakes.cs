using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// The questions a student last got wrong. Nothing is stored for this: it's read from the answers in their finished
/// tests, so it covers tests from before it existed and follows a corrected answer key.
/// </summary>
public sealed partial class EduService
{
    /// <summary>How many finished tests to look back through. Mistakes older than these drop off.</summary>
    private const int MistakeSittings = 300;

    private sealed record Mistake(long QuestionId, long SubjectId, DateTime At);

    /// <summary>
    /// Every question whose latest answer was wrong, longest ago first. Getting it right takes it off. A question they
    /// skipped is neither: it doesn't go on, and it doesn't come off.
    /// </summary>
    private async Task<List<Mistake>> MistakesOfAsync(long userId, CancellationToken ct)
    {
        var sittings = await unitOfWork.Query<EduSession>().AsNoTracking()
            .Where(x => x.UserId == userId && !x.IsDeleted && x.Status == "Submitted")
            .OrderByDescending(x => x.SubmittedAtUtc).ThenByDescending(x => x.Id).Take(MistakeSittings)
            .Select(x => new { x.ItemsJson, x.AnswersJson, x.TypedJson, at = x.SubmittedAtUtc ?? x.StartedAtUtc })
            .ToListAsync(ct);

        // Newest first, so the first answer found for a question is the latest one.
        var latest = new Dictionary<long, (Item Item, int? Choice, string? Typed, DateTime At)>();
        foreach (var s in sittings)
        {
            var items = Read<List<Item>>(s.ItemsJson) ?? [];
            var answers = Read<Dictionary<int, int>>(s.AnswersJson) ?? [];
            var typed = Read<Dictionary<int, string>>(s.TypedJson) ?? [];
            for (var i = 0; i < items.Count; i++)
            {
                int? choice = answers.TryGetValue(i, out var c) ? c : null;
                var text = typed.GetValueOrDefault(i);
                if (choice is null && string.IsNullOrWhiteSpace(text)) continue;
                latest.TryAdd(items[i].Q, (items[i], choice, text, s.at));
            }
        }
        if (latest.Count == 0) return [];

        // Only questions they could still be given: a tutor's own questions stay in that tutor's course.
        var ids = latest.Keys.ToList();
        var questions = await unitOfWork.Query<EduQuestion>().AsNoTracking()
            .Where(x => ids.Contains(x.Id) && !x.IsDeleted && x.Status == EduQuestionStatus.Approved && x.CourseId == null)
            .Where(x => unitOfWork.Query<EduSubject>().Any(s => s.Id == x.SubjectId && !s.IsDeleted && s.IsActive))
            .Select(x => new EduQuestion { Id = x.Id, SubjectId = x.SubjectId, Kind = x.Kind, AnswerIndex = x.AnswerIndex, AcceptedJson = x.AcceptedJson, MatchCase = x.MatchCase })
            .ToListAsync(ct);
        return questions
            .Select(q => (q, a: latest[q.Id]))
            .Where(x => !IsRight(x.q, x.a.Item, x.a.Choice, x.a.Typed))
            .Select(x => new Mistake(x.q.Id, x.q.SubjectId, x.a.At))
            .OrderBy(x => x.At).ThenBy(x => x.QuestionId).ToList();
    }

    /// <summary>How many mistakes the student has to fix, in all and by subject.</summary>
    public async Task<ApiResponse<object>> MistakesAsync(long userId, CancellationToken ct)
    {
        var (_, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var mistakes = await MistakesOfAsync(userId, ct);
        var names = await unitOfWork.Query<EduSubject>().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        return Ok(new
        {
            total = mistakes.Count,
            subjects = mistakes.GroupBy(x => x.SubjectId)
                .Select(g => new { subjectId = g.Key, name = names.GetValueOrDefault(g.Key) ?? "Subject", count = g.Count() })
                .OrderByDescending(x => x.count).ThenBy(x => x.name).ToList(),
        });
    }

    /// <summary>A practice made only of the student's mistakes. It counts towards the day's practice questions like any other.</summary>
    public async Task<ApiResponse<object>> StartMistakesAsync(long userId, StartEduMistakesRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var cfg = ctx!.Config;
        if (Feature(cfg.Features.Practice, "Practice") is { } off) return off;
        var profile = await EnsureStudentAsync(ctx, ct);

        EduSubject? subject = null;
        if (r.SubjectId is { } subjectId)
        {
            subject = await unitOfWork.Query<EduSubject>().FirstOrDefaultAsync(x => x.Id == subjectId && !x.IsDeleted && x.IsActive, ct);
            if (subject is null) return NotFound("Subject");
        }
        if (TrialOver(cfg, profile) is { } over) return over;
        var (count, spent) = await PracticeCountAsync(userId, cfg, profile, r.Count, ct);
        if (spent is not null) return spent;

        var mistakes = (await MistakesOfAsync(userId, ct)).Where(x => subject is null || x.SubjectId == subject.Id).Take(count).ToList();
        if (mistakes.Count == 0)
            return Fail(StatusCodes.Status409Conflict, $"You have no {(subject is null ? "" : $"{subject.Name} ")}mistakes to practise. Try some new questions.", "NoQuestions");

        var session = await CreateSessionAsync(
            userId, "Practice", $"Your mistakes{(subject is null ? "" : $": {subject.Name}")}", null,
            mistakes.Select(x => x.SubjectId).Distinct().ToList(), null, null, Shuffle(mistakes.Select(x => x.QuestionId).ToList()), 0, ct);
        return await SessionViewAsync(ctx, session, ct);
    }
}
