using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.Edu;

public sealed partial class EduService
{
    /// <summary>One question in a session: its id and the order its options are shown in.</summary>
    internal sealed class Item
    {
        public long Q { get; set; }
        public List<int> O { get; set; } = [];
    }

    internal sealed class SubjectScore
    {
        public long SubjectId { get; set; }
        public string Name { get; set; } = string.Empty;
        public int Score { get; set; }
        public int Total { get; set; }
    }

    /// <summary>Seconds after the deadline we still accept answers (slow networks).</summary>
    private const int GraceSeconds = 30;

    private const int MaxPracticeSubjects = 15;

    // ---------------------------------------------------------------- start

    public async Task<ApiResponse<object>> StartPracticeAsync(long userId, StartEduPracticeRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var cfg = ctx!.Config;
        if (Feature(cfg.Features.Practice, "Practice") is { } off) return off;
        var profile = await EnsureStudentAsync(ctx, ct);

        var wanted = (r.SubjectIds is { Count: > 0 } many ? many : [r.SubjectId]).Distinct().ToList();
        if (wanted.Count > MaxPracticeSubjects) return Bad($"Pick at most {MaxPracticeSubjects} subjects at a time");
        var found = await unitOfWork.Query<EduSubject>().Where(x => wanted.Contains(x.Id) && !x.IsDeleted && x.IsActive).ToListAsync(ct);
        if (found.Count != wanted.Count) return NotFound("Subject");
        var subjects = wanted.Select(id => found.First(s => s.Id == id)).ToList();
        if (subjects.Count > 1 && r.TopicId is not null) return Bad("Pick one subject to practise a single topic");
        EduExam? exam = null;
        if (r.ExamId is { } examId)
        {
            exam = await unitOfWork.Query<EduExam>().FirstOrDefaultAsync(x => x.Id == examId && !x.IsDeleted && x.IsActive, ct);
            if (exam is null) return NotFound("Exam");
        }
        EduTopic? topic = null;
        if (r.TopicId is { } topicId)
        {
            topic = await unitOfWork.Query<EduTopic>().FirstOrDefaultAsync(x => x.Id == topicId && x.SubjectId == wanted[0] && !x.IsDeleted, ct);
            if (topic is null) return NotFound("Topic");
        }

        if (TrialOver(cfg, profile) is { } over) return over;
        var (count, spent) = await PracticeCountAsync(userId, cfg, profile, r.Count, ct);
        if (spent is not null) return spent;

        var ids = await DrawMixedAsync(userId, wanted, exam?.Id, topic?.Id, count, ct);
        if (ids.Count == 0) return Fail(StatusCodes.Status409Conflict, "There are no questions for this yet. Try another subject or topic.", "NoQuestions");

        var minutes = Math.Clamp(r.Minutes, 0, 300);
        var title = $"{string.Join(", ", subjects.Select(s => s.Name))}{(topic is null ? "" : $": {topic.Name}")}{(exam is null ? "" : $" ({exam.Code})")}";
        var session = await CreateSessionAsync(userId, "Practice", title, exam?.Id, wanted, null, null, ids, minutes, ct);
        return await SessionViewAsync(ctx, session, ct);
    }

    /// <summary>How many questions a practice may have: what they asked for, within what's left of today. Or why they can't start one.</summary>
    private async Task<(int Count, ApiResponse<object>? Spent)> PracticeCountAsync(long userId, EduConfig cfg, EduProfile? profile, int wanted, CancellationToken ct)
    {
        var count = Math.Clamp(wanted <= 0 ? cfg.DefaultQuestionCount : wanted, 1, cfg.MaxQuestionCount);
        var (_, limits) = PlanFor(cfg, profile);
        if (limits.DailyQuestions <= 0) return (count, null);
        var (used, _) = await UsageTodayAsync(userId, ct);
        var left = limits.DailyQuestions - used;
        return left > 0
            ? (Math.Min(count, left), null)
            : (0, Fail(StatusCodes.Status429TooManyRequests,
                $"You've used today's {limits.DailyQuestions} practice questions. Come back tomorrow{(cfg.PaidPlansEnabled ? " or upgrade your plan" : "")}.", "DailyLimit"));
    }

    // ---------------------------------------------------------------- JAMB's 400

    private const int JambSubjects = 4;

    /// <summary>Fewer questions than this in a subject can't fairly stand for 100 marks.</summary>
    private const int JambLeastQuestions = 10;

    /// <summary>JAMB in the catalogue (a list, in case it was removed and added again).</summary>
    private async Task<List<long>> JambIdsAsync(CancellationToken ct) =>
        await unitOfWork.Query<EduExam>().Where(x => x.Code.ToUpper() == "JAMB").Select(x => x.Id).ToListAsync(ct);

    /// <summary>
    /// A four-subject JAMB mock out of 400, the way JAMB adds up: each subject out of 100, however many questions it had.
    /// Null for anything else, or when a subject had too few questions. It's a practice score: JAMB's own marking isn't public.
    /// </summary>
    private static int? JambScore(string mode, long? examId, string breakdownJson, List<long> jambIds)
    {
        if (mode != "Mock" || examId is not { } id || !jambIds.Contains(id)) return null;
        var subjects = Read<List<SubjectScore>>(breakdownJson) ?? [];
        if (subjects.Count != JambSubjects || subjects.Any(s => s.Total < JambLeastQuestions)) return null;
        return subjects.Sum(s => (int)Math.Round(100.0 * s.Score / s.Total, MidpointRounding.AwayFromZero));
    }

    public async Task<ApiResponse<object>> StartMockAsync(long userId, StartEduMockRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var cfg = ctx!.Config;
        if (Feature(cfg.Features.Mocks, "Mock exams") is { } off) return off;
        var profile = await EnsureStudentAsync(ctx, ct);

        var exam = await unitOfWork.Query<EduExam>().FirstOrDefaultAsync(x => x.Id == r.ExamId && !x.IsDeleted && x.IsActive, ct);
        if (exam is null) return NotFound("Exam");
        var links = await unitOfWork.Query<EduExamSubject>().Where(x => x.ExamId == exam.Id && !x.IsDeleted).ToListAsync(ct);
        var chosen = (r.SubjectIds ?? []).Distinct().ToList();
        foreach (var compulsory in links.Where(l => l.IsCompulsory).Select(l => l.SubjectId))
            if (!chosen.Contains(compulsory)) chosen.Insert(0, compulsory);
        if (chosen.Count == 0) return Bad("Pick at least one subject");
        if (chosen.Count > Math.Max(1, exam.MaxSubjectsPerMock))
            return Bad($"{exam.Name} mocks take at most {exam.MaxSubjectsPerMock} subject{(exam.MaxSubjectsPerMock == 1 ? "" : "s")}");
        if (chosen.Any(id => links.All(l => l.SubjectId != id))) return Bad($"Pick subjects offered in {exam.Name}");

        if (TrialOver(cfg, profile) is { } over) return over;
        var (_, limits) = PlanFor(cfg, profile);
        if (limits.MocksPerDay > 0)
        {
            var (_, mocks) = await UsageTodayAsync(userId, ct);
            if (mocks >= limits.MocksPerDay)
                return Fail(StatusCodes.Status429TooManyRequests,
                    $"You've taken today's {limits.MocksPerDay} mock exam{(limits.MocksPerDay == 1 ? "" : "s")}. Come back tomorrow{(cfg.PaidPlansEnabled ? " or upgrade your plan" : "")}.", "DailyLimit");
        }

        var names = await unitOfWork.Query<EduSubject>().Where(x => chosen.Contains(x.Id) && !x.IsDeleted && x.IsActive)
            .ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var ids = new List<long>();
        double minutes = 0;
        foreach (var subjectId in chosen)
        {
            if (!names.TryGetValue(subjectId, out var name)) return NotFound("Subject");
            var link = links.First(l => l.SubjectId == subjectId);
            var drawn = await DrawAsync(userId, subjectId, exam.Id, null, null, link.QuestionCount, ct);
            if (drawn.Count == 0)
                return Fail(StatusCodes.Status409Conflict, $"There are no {exam.Code} questions for {name} yet. Pick another subject.", "NoQuestions");
            ids.AddRange(drawn);
            // A short bank gets a proportionally shorter clock.
            minutes += link.DurationMinutes * (double)drawn.Count / Math.Max(1, link.QuestionCount);
        }
        var fullDraw = ids.Count == chosen.Sum(id => links.First(l => l.SubjectId == id).QuestionCount);
        var total = chosen.Count > 1 && exam.CombinedDurationMinutes > 0
            ? (fullDraw ? exam.CombinedDurationMinutes : Math.Min(exam.CombinedDurationMinutes, minutes))
            : minutes;
        var title = $"{exam.Name} mock: {string.Join(", ", chosen.Select(id => names[id]))}";
        var session = await CreateSessionAsync(userId, "Mock", title, exam.Id, chosen, null, null, ids, Math.Max(5, (int)Math.Ceiling(total)), ct);
        return await SessionViewAsync(ctx, session, ct);
    }

    private async Task<EduSession> CreateSessionAsync(
        long userId, string mode, string title, long? examId, List<long> subjectIds, long? courseId, long? setId,
        List<long> questionIds, int minutes, CancellationToken ct)
    {
        var optionCounts = await unitOfWork.Query<EduQuestion>().Where(x => questionIds.Contains(x.Id))
            .Select(x => new { x.Id, x.OptionsJson }).ToDictionaryAsync(x => x.Id, x => (Read<List<string>>(x.OptionsJson) ?? []).Count, ct);
        var items = questionIds.Select(id => new Item { Q = id, O = Shuffle(Enumerable.Range(0, optionCounts.GetValueOrDefault(id)).ToList()) }).ToList();
        var now = DateTime.UtcNow;
        var session = new EduSession
        {
            UserId = userId, Mode = mode, Title = Clip(title, 300) ?? mode, ExamId = examId, SubjectIdsJson = Write(subjectIds),
            CourseId = courseId, PracticeSetId = setId, ItemsJson = Write(items), QuestionCount = items.Count,
            StartedAtUtc = now, DeadlineUtc = minutes > 0 ? now.AddMinutes(minutes) : null,
            IsActive = true, CreatedBy = userId.ToString(), DateCreated = now
        };
        await unitOfWork.CreateAsync(session, ct);
        await MarkSeenAsync(userId, questionIds, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return session;
    }

    private static List<T> Shuffle<T>(List<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = Random.Shared.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }

    /// <summary>
    /// Questions from several subjects, as even a split as their banks allow, then shuffled together.
    /// </summary>
    private async Task<List<long>> DrawMixedAsync(long userId, List<long> subjectIds, long? examId, long? topicId, int count, CancellationToken ct)
    {
        if (subjectIds.Count == 1) return await DrawAsync(userId, subjectIds[0], examId, topicId, null, count, ct);
        var piles = new List<Queue<long>>();
        foreach (var id in subjectIds) piles.Add(new Queue<long>(await DrawAsync(userId, id, examId, null, null, count, ct)));
        // Dealt one from each in turn, in a random order, so a short bank's share goes to the others.
        Shuffle(piles);
        var ids = new List<long>();
        while (ids.Count < count && piles.Any(p => p.Count > 0))
            foreach (var pile in piles)
                if (ids.Count < count && pile.TryDequeue(out var next)) ids.Add(next);
        return Shuffle(ids);
    }

    /// <summary>What makes two questions the same question: the words, the options in any order, and the right answer.</summary>
    internal static string SameAs(string text, string kind, string optionsJson, int answerIndex, string acceptedJson, string? imageUrl)
    {
        var options = Read<List<string>>(optionsJson) ?? [];
        // Two diagrams can share one wording ("What is part X?"), so the picture counts too.
        return string.Join('\u001f', [Squash(text), imageUrl ?? "", kind, options.ElementAtOrDefault(answerIndex) ?? "", .. options.Order(StringComparer.Ordinal), .. (Read<List<string>>(acceptedJson) ?? []).Order(StringComparer.Ordinal)]);
    }

    private static string Squash(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Questions the user hasn't seen come first, then the ones they saw longest ago, random within each, so a
    /// question only comes back once the rest have been used. Copies of one question count as that question.
    /// </summary>
    internal async Task<List<long>> DrawAsync(long userId, long subjectId, long? examId, long? topicId, long? courseId, int count, CancellationToken ct)
    {
        var q = unitOfWork.Query<EduQuestion>().Where(x => !x.IsDeleted && x.SubjectId == subjectId && x.Status == EduQuestionStatus.Approved);
        q = courseId is { } c ? q.Where(x => x.CourseId == null || x.CourseId == c) : q.Where(x => x.CourseId == null);
        if (topicId is { } t) q = q.Where(x => x.TopicId == t);
        if (examId is { } e)
        {
            var tag = $"|{e}|";
            q = q.Where(x => x.ExamTags == "" || x.ExamTags.Contains(tag));
        }
        count = Math.Max(1, count);
        var seen = unitOfWork.Query<EduSeen>().Where(s => s.UserId == userId);
        // More than needed, so copies can be dropped and still leave enough.
        var rows = await q
            .Select(x => new { x.Id, x.Text, x.Kind, x.OptionsJson, x.AnswerIndex, x.AcceptedJson, x.ImageUrl, last = seen.Where(s => s.QuestionId == x.Id).Select(s => (DateTime?)s.SeenAtUtc).FirstOrDefault() })
            .OrderBy(x => x.last == null ? 0 : 1).ThenBy(x => x.last).ThenBy(x => EF.Functions.Random())
            .Take(count * 3 + 20).ToListAsync(ct);

        // A copy of something they've seen isn't new to them, whichever copy they saw.
        var texts = rows.Where(x => x.last == null).Select(x => x.Text).Distinct().ToList();
        var seenCopies = await unitOfWork.Query<EduQuestion>().Where(x => x.SubjectId == subjectId && texts.Contains(x.Text))
            .Join(seen, x => x.Id, s => s.QuestionId, (x, s) => new { x.Text, x.Kind, x.OptionsJson, x.AnswerIndex, x.AcceptedJson, x.ImageUrl, s.SeenAtUtc })
            .ToListAsync(ct);
        var lastSeen = seenCopies.GroupBy(x => SameAs(x.Text, x.Kind, x.OptionsJson, x.AnswerIndex, x.AcceptedJson, x.ImageUrl))
            .ToDictionary(g => g.Key, g => g.Max(x => x.SeenAtUtc));

        return rows
            .Select(x => new { x.Id, x.last, same = SameAs(x.Text, x.Kind, x.OptionsJson, x.AnswerIndex, x.AcceptedJson, x.ImageUrl) })
            .GroupBy(x => x.same)
            .Select(g => new
            {
                g.First().Id,
                last = g.Select(x => x.last).Append(lastSeen.TryGetValue(g.Key, out var at) ? at : (DateTime?)null).Max(),
            })
            .OrderBy(x => x.last ?? DateTime.MinValue) // keeps the random order within each time
            .Take(count).Select(x => x.Id).ToList();
    }

    private async Task MarkSeenAsync(long userId, List<long> ids, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var existing = await unitOfWork.Query<EduSeen>().Where(x => x.UserId == userId && ids.Contains(x.QuestionId)).ToListAsync(ct);
        foreach (var s in existing)
        {
            s.SeenAtUtc = now;
            unitOfWork.Update(s);
        }
        var known = existing.Select(x => x.QuestionId).ToHashSet();
        foreach (var id in ids.Distinct().Where(id => !known.Contains(id)))
            await unitOfWork.CreateAsync(new EduSeen { UserId = userId, QuestionId = id, SeenAtUtc = now, IsActive = true, CreatedBy = userId.ToString(), DateCreated = now }, ct);
    }

    // ---------------------------------------------------------------- take

    public async Task<ApiResponse<object>> GetSessionAsync(long userId, long id, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var session = await unitOfWork.Query<EduSession>().FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId && !x.IsDeleted, ct);
        if (session is null) return NotFound("Session");
        if (session.Status == "InProgress" && session.DeadlineUtc is { } d && DateTime.UtcNow > d.AddSeconds(GraceSeconds))
            await FinishAsync(ctx!, session, null, true, ct);
        return await SessionViewAsync(ctx!, session, ct);
    }

    public async Task<ApiResponse<object>> SaveAnswersAsync(long userId, long id, SaveEduAnswersRequest r, CancellationToken ct)
    {
        var session = await unitOfWork.Query<EduSession>().FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId && !x.IsDeleted, ct);
        if (session is null) return NotFound("Session");
        if (session.Status != "InProgress") return Fail(StatusCodes.Status409Conflict, "This has already been submitted", "Submitted");
        if (session.DeadlineUtc is { } d && DateTime.UtcNow > d.AddSeconds(GraceSeconds))
            return Fail(StatusCodes.Status409Conflict, "Time is up", "TimeUp");
        var answers = Merge(session, r.Answers);
        var typed = MergeTyped(session, r.Typed);
        session.AnswersJson = Write(answers);
        session.TypedJson = Write(typed);
        SaveFlags(session, r.Flagged);
        session.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(session);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { saved = answers.Count + typed.Count });
    }

    /// <summary>New answers over the saved ones; answers already checked in practice can't change.</summary>
    private static Dictionary<int, int> Merge(EduSession session, Dictionary<int, int>? incoming)
    {
        var items = Read<List<Item>>(session.ItemsJson) ?? [];
        var answers = Read<Dictionary<int, int>>(session.AnswersJson) ?? [];
        var locked = (Read<List<int>>(session.CheckedJson) ?? []).ToHashSet();
        foreach (var (index, choice) in incoming ?? [])
        {
            if (index < 0 || index >= items.Count || locked.Contains(index)) continue;
            if (choice < 0) { answers.Remove(index); continue; }
            if (choice >= items[index].O.Count) continue;
            answers[index] = choice;
        }
        return answers;
    }

    /// <summary>The same for typed answers: only items without options take one, and a blank clears it.</summary>
    private static Dictionary<int, string> MergeTyped(EduSession session, Dictionary<int, string?>? incoming)
    {
        var items = Read<List<Item>>(session.ItemsJson) ?? [];
        var typed = Read<Dictionary<int, string>>(session.TypedJson) ?? [];
        var locked = (Read<List<int>>(session.CheckedJson) ?? []).ToHashSet();
        foreach (var (index, text) in incoming ?? [])
        {
            if (index < 0 || index >= items.Count || locked.Contains(index) || items[index].O.Count > 0) continue;
            if (Clip(text, TypedAnswer.MaxLength) is { } kept) typed[index] = kept;
            else typed.Remove(index);
        }
        return typed;
    }

    private static void SaveFlags(EduSession session, List<int>? flagged)
    {
        if (flagged is null) return;
        session.FlaggedJson = Write(flagged.Where(i => i >= 0 && i < session.QuestionCount).Distinct().Order().ToList());
    }

    private static readonly string[] ReportReasons = ["WrongAnswer", "Unclear", "Mistake", "Other"];

    /// <summary>The student says something is wrong with a question in one of their tests. One open report each per question.</summary>
    public async Task<ApiResponse<object>> ReportQuestionAsync(long userId, long id, ReportEduQuestionRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var session = await unitOfWork.Query<EduSession>().FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId && !x.IsDeleted, ct);
        if (session is null) return NotFound("Session");
        var items = Read<List<Item>>(session.ItemsJson) ?? [];
        if (r.Index < 0 || r.Index >= items.Count) return Bad("No such question");
        if (!ReportReasons.Contains(r.Reason)) return Bad("Say what's wrong with it");
        var note = Clip(r.Note, 1000);
        if (r.Reason == "Other" && note is null) return Bad("Tell us what's wrong");

        var questionId = items[r.Index].Q;
        var now = DateTime.UtcNow;
        var open = await unitOfWork.Query<EduQuestionReport>()
            .FirstOrDefaultAsync(x => x.QuestionId == questionId && x.UserId == userId && x.Reason != EduReportReason.AskWhy && x.ResolvedAtUtc == null && !x.IsDeleted, ct);
        if (open is null)
        {
            var today = await unitOfWork.Query<EduQuestionReport>().CountAsync(x => x.UserId == userId && x.Reason != EduReportReason.AskWhy && x.DateCreated > now.AddDays(-1), ct);
            if (today >= 50) return Fail(StatusCodes.Status429TooManyRequests, "You've reported a lot of questions today. Try again tomorrow.", "DailyLimit");
            await unitOfWork.CreateAsync(new EduQuestionReport
            {
                QuestionId = questionId, UserId = userId, UserName = Clip(ctx!.User.FullName, 200) ?? "Student", Reason = r.Reason!, Note = note,
                IsActive = true, CreatedBy = userId.ToString(), DateCreated = now,
            }, ct);
        }
        else
        {
            open.Reason = r.Reason!;
            open.Note = note;
            open.DateUpdated = now;
            unitOfWork.Update(open);
        }
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { reported = true }, "Thanks, we'll check this question");
    }

    private static bool IsRight(EduQuestion q, Item item, int? choice, string? typed) => q.Kind == EduQuestionKind.Typed
        ? TypedAnswer.IsRight(typed, Read<List<string>>(q.AcceptedJson) ?? [], q.MatchCase)
        : choice is { } c && c >= 0 && c < item.O.Count && item.O[c] == q.AnswerIndex;

    /// <summary>Practice only: mark one answer now and show the right one. The answer is then locked.</summary>
    public async Task<ApiResponse<object>> CheckAnswerAsync(long userId, long id, CheckEduAnswerRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var session = await unitOfWork.Query<EduSession>().FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId && !x.IsDeleted, ct);
        if (session is null) return NotFound("Session");
        if (session.Mode != "Practice") return Bad("Answers are shown when you submit");
        if (session.Status != "InProgress") return Fail(StatusCodes.Status409Conflict, "This has already been submitted", "Submitted");
        if (session.DeadlineUtc is { } d && DateTime.UtcNow > d.AddSeconds(GraceSeconds)) return Fail(StatusCodes.Status409Conflict, "Time is up", "TimeUp");
        var items = Read<List<Item>>(session.ItemsJson) ?? [];
        if (r.Index < 0 || r.Index >= items.Count) return Bad("No such question");
        var item = items[r.Index];
        var q = await unitOfWork.Query<EduQuestion>().AsNoTracking().FirstAsync(x => x.Id == item.Q, ct);
        var isTyped = q.Kind == EduQuestionKind.Typed;
        var text = Clip(r.Typed, TypedAnswer.MaxLength);
        if (isTyped && text is null) return Bad("Type your answer");
        if (!isTyped && (r.Choice < 0 || r.Choice >= item.O.Count)) return Bad("Pick an option");
        var locked = Read<List<int>>(session.CheckedJson) ?? [];
        var answers = Read<Dictionary<int, int>>(session.AnswersJson) ?? [];
        var typed = Read<Dictionary<int, string>>(session.TypedJson) ?? [];
        if (!locked.Contains(r.Index))
        {
            if (isTyped) typed[r.Index] = text!;
            else answers[r.Index] = r.Choice;
            locked.Add(r.Index);
            session.AnswersJson = Write(answers);
            session.TypedJson = Write(typed);
            session.CheckedJson = Write(locked);
            session.DateUpdated = DateTime.UtcNow;
            unitOfWork.Update(session);
            await unitOfWork.SaveChangesAsync(ct);
        }
        int? choice = answers.TryGetValue(r.Index, out var c) ? c : null;
        var typedAnswer = typed.GetValueOrDefault(r.Index);
        var (_, limits) = PlanFor(ctx!.Config, ctx.Profile);
        return Ok(new
        {
            index = r.Index, choice, typed = typedAnswer,
            correctChoice = isTyped ? (int?)null : item.O.IndexOf(q.AnswerIndex),
            accepted = isTyped ? Read<List<string>>(q.AcceptedJson) : null,
            isCorrect = IsRight(q, item, choice, typedAnswer),
            explanation = limits.Explanations ? q.Explanation : null,
        });
    }

    public async Task<ApiResponse<object>> SubmitAsync(long userId, long id, SaveEduAnswersRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var session = await unitOfWork.Query<EduSession>().FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId && !x.IsDeleted, ct);
        if (session is null) return NotFound("Session");
        if (session.Status == "InProgress")
        {
            var now = DateTime.UtcNow;
            var late = session.DeadlineUtc is { } d && now > d.AddSeconds(GraceSeconds);
            // The clock sends it at zero, rounded to the second, so a hand-in right at the end is the clock's.
            var ranOut = session.DeadlineUtc is { } end && now >= end.AddSeconds(-1);
            SaveFlags(session, r.Flagged);
            // After the grace period only what was saved in time counts.
            await FinishAsync(ctx!, session, late ? null : r, ranOut, ct);
        }
        return await SessionViewAsync(ctx!, session, ct);
    }

    private async Task FinishAsync(EduCtx ctx, EduSession session, SaveEduAnswersRequest? last, bool timeRanOut, CancellationToken ct)
    {
        var merged = Merge(session, last?.Answers);
        var typed = MergeTyped(session, last?.Typed);
        var items = Read<List<Item>>(session.ItemsJson) ?? [];
        var ids = items.Select(i => i.Q).ToList();
        var questions = await unitOfWork.Query<EduQuestion>().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var subjectNames = await unitOfWork.Query<EduSubject>().ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        var score = 0;
        var bySubject = new Dictionary<long, SubjectScore>();
        for (var i = 0; i < items.Count; i++)
        {
            if (!questions.TryGetValue(items[i].Q, out var q)) continue;
            var right = IsRight(q, items[i], merged.TryGetValue(i, out var choice) ? choice : null, typed.GetValueOrDefault(i));
            if (!bySubject.TryGetValue(q.SubjectId, out var s))
                bySubject[q.SubjectId] = s = new SubjectScore { SubjectId = q.SubjectId, Name = subjectNames.GetValueOrDefault(q.SubjectId) ?? "Subject" };
            s.Total++;
            q.TimesServed++;
            if (right) { score++; s.Score++; q.TimesCorrect++; }
            unitOfWork.Update(q);
        }

        var now = DateTime.UtcNow;
        session.AnswersJson = Write(merged);
        session.TypedJson = Write(typed);
        session.Score = score;
        session.BreakdownJson = Write(bySubject.Values.ToList());
        session.Status = "Submitted";
        session.TimeRanOut = timeRanOut;
        session.SubmittedAtUtc = timeRanOut && session.DeadlineUtc is { } d && d < now ? d : now;
        session.DateUpdated = now;
        unitOfWork.Update(session);
        await unitOfWork.SaveChangesAsync(ct);
        await QueueResultEmailsAsync(ctx, session, ct);
    }

    /// <summary>The session as the student sees it: no answers while it runs, everything once it's submitted.</summary>
    private async Task<ApiResponse<object>> SessionViewAsync(EduCtx ctx, EduSession s, CancellationToken ct)
    {
        var items = Read<List<Item>>(s.ItemsJson) ?? [];
        var ids = items.Select(i => i.Q).ToList();
        var questions = await unitOfWork.Query<EduQuestion>().AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var topicIds = questions.Values.Where(q => q.TopicId != null).Select(q => q.TopicId!.Value).Distinct().ToList();
        var topics = await unitOfWork.Query<EduTopic>().Where(x => topicIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var subjectNames = await unitOfWork.Query<EduSubject>().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var answers = Read<Dictionary<int, int>>(s.AnswersJson) ?? [];
        var typed = Read<Dictionary<int, string>>(s.TypedJson) ?? [];
        var locked = (Read<List<int>>(s.CheckedJson) ?? []).ToHashSet();
        var flagged = (Read<List<int>>(s.FlaggedJson) ?? []).ToHashSet();
        var reported = (await unitOfWork.Query<EduQuestionReport>()
            .Where(x => x.UserId == s.UserId && ids.Contains(x.QuestionId) && x.Reason != EduReportReason.AskWhy && x.ResolvedAtUtc == null && !x.IsDeleted)
            .Select(x => x.QuestionId).ToListAsync(ct)).ToHashSet();
        var asks = await MyAsksAsync(s.UserId, ids, ct);
        var done = s.Status == "Submitted";
        var (_, limits) = PlanFor(ctx.Config, ctx.Profile);
        var explain = limits.Explanations || s.Mode == "Course";

        var rows = items.Select((item, index) =>
        {
            questions.TryGetValue(item.Q, out var q);
            var options = Read<List<string>>(q?.OptionsJson) ?? [];
            var reveal = done || locked.Contains(index);
            int? chosen = answers.TryGetValue(index, out var c) ? c : null;
            var isTyped = q?.Kind == EduQuestionKind.Typed;
            int? correct = reveal && q is not null && !isTyped ? item.O.IndexOf(q.AnswerIndex) : null;
            return new
            {
                index,
                subject = q is null ? null : subjectNames.GetValueOrDefault(q.SubjectId),
                topic = q?.TopicId is { } t ? topics.GetValueOrDefault(t) : null,
                text = q?.Text ?? "(This question was removed.)",
                imageUrl = q?.ImageUrl,
                options = item.O.Select(o => options.ElementAtOrDefault(o) ?? "").ToList(),
                kind = isTyped ? EduQuestionKind.Typed : EduQuestionKind.Choice,
                chosen,
                typed = typed.GetValueOrDefault(index),
                correctChoice = correct,
                accepted = reveal && isTyped ? Read<List<string>>(q!.AcceptedJson) : null,
                matchCase = isTyped && q!.MatchCase,
                isCorrect = reveal ? q is not null && IsRight(q, item, chosen, typed.GetValueOrDefault(index)) : (bool?)null,
                explanation = reveal && explain ? q?.Explanation : null,
                year = q?.Year,
                flagged = flagged.Contains(index),
                reported = reported.Contains(item.Q),
                ask = asks.GetValueOrDefault(item.Q),
            };
        }).ToList();

        var total = items.Count;
        var jambIds = done && s.Mode == "Mock" ? await JambIdsAsync(ct) : [];
        return Ok(new
        {
            s.Id, s.Mode, s.Title, s.Status, s.ExamId, s.CourseId, s.PracticeSetId,
            startedAtUtc = s.StartedAtUtc, deadlineUtc = s.DeadlineUtc, submittedAtUtc = s.SubmittedAtUtc, serverNowUtc = DateTime.UtcNow,
            questionCount = total, answered = answers.Count + typed.Count, canCheck = s.Mode == "Practice" && !done,
            items = rows,
            result = done ? new
            {
                score = s.Score, total, percent = total == 0 ? 0 : (int)Math.Round(100.0 * s.Score / total),
                breakdown = Read<List<SubjectScore>>(s.BreakdownJson) ?? [],
                s.TimeRanOut,
                outOf400 = JambScore(s.Mode, s.ExamId, s.BreakdownJson, jambIds),
                seconds = s.SubmittedAtUtc is { } at ? (int)Math.Max(0, (at - s.StartedAtUtc).TotalSeconds) : 0,
            } : null,
        });
    }

    // ---------------------------------------------------------------- history and progress

    public async Task<ApiResponse<object>> HistoryAsync(long userId, string? mode, int take, CancellationToken ct) =>
        await HistoryAsync(userId, mode, take, 1, ct);

    /// <summary>The student's sittings, newest first: <paramref name="take"/> a page (default 50, at most 200).</summary>
    public async Task<ApiResponse<object>> HistoryAsync(long userId, string? mode, int take, int page, CancellationToken ct)
    {
        var (_, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var q = unitOfWork.Query<EduSession>().Where(x => x.UserId == userId && !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(mode)) q = q.Where(x => x.Mode == mode);
        var pageSize = Math.Clamp(take <= 0 ? 50 : take, 1, 200);
        var total = await q.CountAsync(ct);
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        page = Math.Clamp(page, 1, pages);
        var found = await q.OrderByDescending(x => x.StartedAtUtc).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.Mode, x.Title, x.Status, x.Score, x.QuestionCount, x.ExamId, x.BreakdownJson, x.StartedAtUtc, x.SubmittedAtUtc, x.DeadlineUtc, x.TimeRanOut })
            .ToListAsync(ct);
        var jambIds = await JambIdsAsync(ct);
        var rows = found.Select(x => new
        {
            x.Id, x.Mode, x.Title, x.Status, x.Score, total = x.QuestionCount, x.StartedAtUtc, x.SubmittedAtUtc, x.DeadlineUtc, x.TimeRanOut,
            outOf400 = JambScore(x.Mode, x.ExamId, x.BreakdownJson, jambIds),
        }).ToList();
        return Ok(new { sessions = rows, paging = new { page, pageSize, total, pages } });
    }

    public async Task<ApiResponse<object>> ProgressAsync(long userId, CancellationToken ct)
    {
        var (_, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        return Ok(await ProgressDataAsync(userId, ct));
    }

    /// <summary>Scores by subject, recent sittings and the daily streak. Shown to the student and their parents.</summary>
    internal Task<object> ProgressDataAsync(long userId, CancellationToken ct) => ProgressDataAsync(userId, null, [], ct);

    /// <summary>
    /// With <paramref name="sharedSince"/>, only what an organisation the student joined may see: practice, mocks and that
    /// organisation's own courses (<paramref name="sharedCourses"/>), started from then on. Never a tutor's course.
    /// </summary>
    internal async Task<object> ProgressDataAsync(long userId, DateTime? sharedSince, List<long> sharedCourses, CancellationToken ct)
    {
        var sessions = await unitOfWork.Query<EduSession>()
            .Where(x => x.UserId == userId && !x.IsDeleted && x.Status == "Submitted")
            .Where(x => sharedSince == null || (x.StartedAtUtc >= sharedSince && (x.Mode != "Course" || (x.CourseId != null && sharedCourses.Contains(x.CourseId.Value)))))
            .OrderByDescending(x => x.SubmittedAtUtc).Take(500)
            .Select(x => new { x.Id, x.Mode, x.Title, x.Score, x.QuestionCount, x.SubmittedAtUtc, x.StartedAtUtc, x.ExamId, x.BreakdownJson, x.TimeRanOut })
            .ToListAsync(ct);

        var bySubject = sessions
            .SelectMany(s => (Read<List<SubjectScore>>(s.BreakdownJson) ?? []).Select(b => new { b, s.SubmittedAtUtc }))
            .GroupBy(x => x.b.SubjectId)
            .Select(g =>
            {
                var answered = g.Sum(x => x.b.Total);
                var correct = g.Sum(x => x.b.Score);
                var recent = g.OrderByDescending(x => x.SubmittedAtUtc).Take(5).ToList();
                return new
                {
                    subjectId = g.Key, name = g.First().b.Name, sittings = g.Count(), answered, correct,
                    percent = answered == 0 ? 0 : (int)Math.Round(100.0 * correct / answered),
                    recentPercent = recent.Sum(x => x.b.Total) == 0 ? 0 : (int)Math.Round(100.0 * recent.Sum(x => x.b.Score) / recent.Sum(x => x.b.Total)),
                };
            })
            .OrderByDescending(x => x.answered).ToList();

        // Days in a row (Lagos time) with at least one finished sitting, ending today or yesterday.
        var days = sessions.Where(s => s.SubmittedAtUtc != null).Select(s => s.SubmittedAtUtc!.Value.AddHours(1).Date).Distinct().ToHashSet();
        var today = DateTime.UtcNow.AddHours(1).Date;
        var day = days.Contains(today) ? today : today.AddDays(-1);
        var streak = 0;
        while (days.Contains(day)) { streak++; day = day.AddDays(-1); }

        var answeredAll = sessions.Sum(s => s.QuestionCount);
        var correctAll = sessions.Sum(s => s.Score);
        var mocks = sessions.Where(s => s.Mode == "Mock").ToList();
        var jambIds = await JambIdsAsync(ct);
        return new
        {
            sittings = sessions.Count,
            answered = answeredAll,
            correct = correctAll,
            percent = answeredAll == 0 ? 0 : (int)Math.Round(100.0 * correctAll / answeredAll),
            mocks = mocks.Count,
            mockAverage = mocks.Count == 0 || mocks.Sum(m => m.QuestionCount) == 0 ? 0 : (int)Math.Round(100.0 * mocks.Sum(m => m.Score) / mocks.Sum(m => m.QuestionCount)),
            streak,
            subjects = bySubject,
            recent = sessions.Take(10).Select(s => new
            {
                s.Id, s.Mode, s.Title, s.Score, total = s.QuestionCount,
                percent = s.QuestionCount == 0 ? 0 : (int)Math.Round(100.0 * s.Score / s.QuestionCount),
                s.SubmittedAtUtc, s.TimeRanOut,
                outOf400 = JambScore(s.Mode, s.ExamId, s.BreakdownJson, jambIds),
            }).ToList(),
        };
    }
}
