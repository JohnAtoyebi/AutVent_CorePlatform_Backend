using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.Edu;

public sealed partial class EduService
{
    // ---------------------------------------------------------------- tutor application

    public async Task<ApiResponse<object>> ApplyTutorAsync(long userId, ApplyEduTutorRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var cfg = ctx!.Config;
        var name = Clip(r.DisplayName, 200) ?? ctx.User.FullName;
        var subjects = await ValidIdsAsync<EduSubject>(r.SubjectIds, ct);
        if (subjects.Count == 0) return Bad("Pick the subjects you teach");
        var country = CountryCode(r.Country) ?? ctx.Tutor?.Country ?? ctx.Profile?.Country;
        if (country is null) return Bad("Choose your country");
        var t = ctx.Tutor;
        if (t is null)
        {
            if (!cfg.TutorSignupOpen) return Fail(StatusCodes.Status403Forbidden, "Tutor sign-ups are paused right now", "SignupClosed");
            t = new EduTutor
            {
                UserId = userId, IsActive = true, CreatedBy = userId.ToString(), DateCreated = DateTime.UtcNow,
                Status = cfg.Tutors.RequireApproval ? EduTutorStatus.Applied : EduTutorStatus.Approved,
                ApprovedAtUtc = cfg.Tutors.RequireApproval ? null : DateTime.UtcNow,
            };
            await unitOfWork.CreateAsync(t, ct);
        }
        else
        {
            if (t.Status == EduTutorStatus.Suspended) return Fail(StatusCodes.Status403Forbidden, "Your tutor account is suspended. Contact support.", "TutorSuspended");
            // A rejected tutor can apply again with better details.
            if (t.Status == EduTutorStatus.Rejected) { t.Status = EduTutorStatus.Applied; t.ReviewNote = null; }
            t.DateUpdated = DateTime.UtcNow;
            unitOfWork.Update(t);
        }
        t.DisplayName = name;
        t.Bio = Clip(r.Bio, 2000);
        t.Qualifications = Clip(r.Qualifications, 2000);
        t.SubjectIdsJson = Write(subjects);
        t.Country = country;
        var firstTime = ctx.Tutor is null;
        await unitOfWork.SaveChangesAsync(ct);
        // Students and parents got theirs when they set up; a tutor-only account gets one now.
        if (firstTime && ctx.Profile is null)
            QueueWelcome(ctx.User, EmailTemplates.EduWelcomeRole.Tutor, t.Status != EduTutorStatus.Approved);
        return Ok(new { t.Status }, t.Status == EduTutorStatus.Approved ? "You're set up as a tutor" : "Thanks. AutVent will review your application.");
    }

    private async Task<(EduCtx? Ctx, ApiResponse<object>? Error)> OpenTutorAsync(long userId, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return (null, err);
        if (ctx!.Tutor is null) return (null, Fail(StatusCodes.Status403Forbidden, "Apply to be a tutor first", "NotTutor"));
        if (!ctx.TutorApproved)
            return (null, Fail(StatusCodes.Status403Forbidden, ctx.Tutor.Status switch
            {
                EduTutorStatus.Applied => "Your tutor application is still being reviewed",
                EduTutorStatus.Suspended => "Your tutor account is suspended. Contact support.",
                _ => "Your tutor application wasn't approved",
            }, "TutorNotApproved"));
        return (ctx, null);
    }

    public async Task<ApiResponse<object>> TutorOverviewAsync(long userId, CancellationToken ct)
    {
        var (ctx, err) = await OpenTutorAsync(userId, ct);
        if (err is not null) return err;
        // An AutVent admin can also be a tutor on the same account: what they added from the admin is the bank's, not theirs as a tutor.
        var questions = await unitOfWork.Query<EduQuestion>().Where(x => x.AuthorUserId == userId && x.AuthorKind == "Tutor" && !x.IsDeleted)
            .GroupBy(x => x.Status).Select(g => new { status = g.Key, n = g.Count() }).ToDictionaryAsync(x => x.status, x => x.n, ct);
        var courseIds = await unitOfWork.Query<EduCourse>().Where(x => x.TutorUserId == userId && !x.IsDeleted).Select(x => x.Id).ToListAsync(ct);
        var students = await unitOfWork.Query<EduEnrollment>().Where(x => courseIds.Contains(x.CourseId) && !x.IsDeleted).Select(x => x.UserId).Distinct().CountAsync(ct);
        var served = await unitOfWork.Query<EduQuestion>().Where(x => x.AuthorUserId == userId && x.AuthorKind == "Tutor" && !x.IsDeleted).SumAsync(x => x.TimesServed, ct);
        return Ok(new
        {
            tutor = new { ctx!.Tutor!.DisplayName, ctx.Tutor.Status, subjectIds = Read<List<long>>(ctx.Tutor.SubjectIdsJson) ?? [] },
            rules = ctx.Config.Tutors,
            features = ctx.Config.Features,
            questions = new
            {
                approved = questions.GetValueOrDefault(EduQuestionStatus.Approved),
                pending = questions.GetValueOrDefault(EduQuestionStatus.Pending),
                rejected = questions.GetValueOrDefault(EduQuestionStatus.Rejected),
                timesServed = served,
            },
            courses = courseIds.Count,
            students,
        });
    }

    // ---------------------------------------------------------------- questions

    public async Task<ApiResponse<object>> TutorQuestionsAsync(long userId, string? status, long? subjectId, long? courseId, CancellationToken ct)
    {
        // An organisation's course questions belong to all its staff, whoever wrote them.
        var shared = courseId is { } sharedId && await OrganisationOfCourseAsync(sharedId, ct) is not null;
        var err = shared ? (await OpenCourseAsync(userId, courseId!.Value, ct)).Error : (await OpenTutorAsync(userId, ct)).Error;
        if (err is not null) return err;
        var q = unitOfWork.Query<EduQuestion>().Where(x => (shared || x.AuthorUserId == userId) && x.AuthorKind == "Tutor" && !x.IsDeleted);
        return Ok(new { questions = (await ListQuestionsAsync(q, status, subjectId, courseId, null, 0, 2000, ct)).Rows });
    }

    internal async Task<(List<object> Rows, List<long> Ids, int Total)> ListQuestionsAsync(IQueryable<EduQuestion> q, string? status, long? subjectId, long? courseId, string? search, int skip, int take, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        if (subjectId is { } s) q = q.Where(x => x.SubjectId == s);
        if (courseId is { } c) q = c == 0 ? q.Where(x => x.CourseId == null) : q.Where(x => x.CourseId == c);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            q = q.Where(x => x.Text.ToLower().Contains(term) || x.AuthorName.ToLower().Contains(term));
        }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(x => x.Id).Skip(skip).Take(take).ToListAsync(ct);
        var subjectNames = await unitOfWork.Query<EduSubject>().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var topicIds = rows.Where(x => x.TopicId != null).Select(x => x.TopicId!.Value).Distinct().ToList();
        var topics = await unitOfWork.Query<EduTopic>().Where(x => topicIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var examCodes = await unitOfWork.Query<EduExam>().ToDictionaryAsync(x => x.Id, x => x.Code, ct);
        var courseIds = rows.Where(x => x.CourseId != null).Select(x => x.CourseId!.Value).Distinct().ToList();
        var courseTitles = await unitOfWork.Query<EduCourse>().Where(x => courseIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Title, ct);
        return (rows.Select(x => (object)new
        {
            x.Id, x.SubjectId, subject = subjectNames.GetValueOrDefault(x.SubjectId), x.TopicId,
            topic = x.TopicId is { } t ? topics.GetValueOrDefault(t) : null,
            examIds = ParseTags(x.ExamTags), exams = ParseTags(x.ExamTags).Select(id => examCodes.GetValueOrDefault(id)).Where(c => c != null).ToList(),
            x.Text, x.ImageUrl, x.Kind, accepted = Read<List<string>>(x.AcceptedJson) ?? [], x.MatchCase,
            options = Read<List<string>>(x.OptionsJson) ?? [], x.AnswerIndex, x.Explanation, x.Difficulty, x.Year,
            x.AuthorName, x.AuthorKind, x.CourseId, course = x.CourseId is { } cid ? courseTitles.GetValueOrDefault(cid) : null, x.Status, x.ReviewNote, x.TimesServed, x.TimesCorrect, x.DateCreated,
        }).ToList(), rows.Select(x => x.Id).ToList(), total);
    }

    public async Task<ApiResponse<object>> TutorSaveQuestionAsync(long userId, long? id, SaveEduQuestionRequest r, CancellationToken ct)
    {
        EduQuestion? existing = null;
        if (id is { } qid)
        {
            (existing, var closed) = await OpenQuestionAsync(userId, qid, ct);
            if (closed is not null) return closed;
        }
        var (ctx, err) = await OpenTeachingAsync(userId, r.CourseId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.TutorUploads, "Question uploads") is { } off) return off;
        var (question, error) = await BuildQuestionAsync(existing, r, ctx.User, "Tutor", ct);
        if (error is not null) return Bad(error);
        // Course-only questions are the tutor's own business; open-bank ones may need AutVent's review.
        question!.Status = question.CourseId != null || !ctx.Config.Tutors.RequireQuestionReview ? EduQuestionStatus.Approved : EduQuestionStatus.Pending;
        question.ReviewNote = null;
        if (existing is null) await unitOfWork.CreateAsync(question, ct); else unitOfWork.Update(question);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { question.Id, question.Status }, question.Status == EduQuestionStatus.Pending ? "Saved. It goes live once AutVent approves it." : "Saved");
    }

    public async Task<ApiResponse<object>> TutorDeleteQuestionAsync(long userId, long id, CancellationToken ct)
    {
        var (q, err) = await OpenQuestionAsync(userId, id, ct);
        if (err is not null) return err;
        q!.IsDeleted = true;
        q.IsActive = false;
        q.DateDeleted = DateTime.UtcNow;
        unitOfWork.Update(q);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { removed = true }, "Deleted");
    }

    public async Task<ApiResponse<object>> TutorBulkAsync(long userId, BulkEduQuestionsRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenTeachingAsync(userId, r.CourseId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.TutorUploads, "Question uploads") is { } off) return off;
        var status = r.CourseId != null || !ctx.Config.Tutors.RequireQuestionReview ? EduQuestionStatus.Approved : EduQuestionStatus.Pending;
        return await BulkAsync(r, ctx.User, "Tutor", status, ct);
    }

    /// <summary>Creates questions from CSV rows. Good rows are saved; bad ones come back with the reason.</summary>
    /// <param name="course">The course they're for, when AutVent's admin adds them: a row without a subject gets the course's.</param>
    /// <param name="uploadedBy">Who uploaded them, when it isn't the author.</param>
    internal async Task<ApiResponse<object>> BulkAsync(BulkEduQuestionsRequest r, User author, string kind, string status, CancellationToken ct, EduCourse? course = null, long? uploadedBy = null)
    {
        if (r.Rows.Count == 0) return Bad("The file has no questions");
        if (r.Rows.Count > 1000) return Bad("Upload at most 1,000 questions at a time");
        var subjects = await unitOfWork.Query<EduSubject>().Where(x => !x.IsDeleted).ToListAsync(ct);
        var exams = await unitOfWork.Query<EduExam>().Where(x => !x.IsDeleted).ToListAsync(ct);
        var errors = new List<object>();
        var created = 0;
        // Uploading a file twice would fill the bank with copies, so a question that's already there is skipped.
        // One that was sent back doesn't count: the tutor may be putting it up again.
        var texts = r.Rows.Select(x => Clip(x.Question, 4000)).OfType<string>().Distinct().ToList();
        var have = (await unitOfWork.Query<EduQuestion>()
                .Where(x => !x.IsDeleted && x.Status != EduQuestionStatus.Rejected && x.CourseId == r.CourseId && texts.Contains(x.Text))
                .Select(x => new { x.SubjectId, x.Text, x.Kind, x.OptionsJson, x.AnswerIndex, x.AcceptedJson, x.ImageUrl }).ToListAsync(ct))
            .Select(x => (x.SubjectId, SameAs(x.Text, x.Kind, x.OptionsJson, x.AnswerIndex, x.AcceptedJson, x.ImageUrl))).ToHashSet();
        for (var i = 0; i < r.Rows.Count; i++)
        {
            var row = r.Rows[i];
            var subjectKey = (row.Subject ?? "").Trim();
            var subject = subjectKey.Length == 0 && course is not null ? subjects.FirstOrDefault(s => s.Id == course.SubjectId)
                : subjects.FirstOrDefault(s => string.Equals(s.Name, subjectKey, StringComparison.OrdinalIgnoreCase)
                                                       || string.Equals(s.Code, subjectKey, StringComparison.OrdinalIgnoreCase));
            if (subject is null) { errors.Add(new { row = i + 1, message = $"Unknown subject \"{subjectKey}\"" }); continue; }
            var examIds = new List<long>();
            var badExam = (string?)null;
            foreach (var part in (row.Exams ?? "").Split(['|', ',', ';', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var exam = exams.FirstOrDefault(e => string.Equals(e.Code, part, StringComparison.OrdinalIgnoreCase) || string.Equals(e.Name, part, StringComparison.OrdinalIgnoreCase));
                if (exam is null) { badExam = part; break; }
                examIds.Add(exam.Id);
            }
            if (badExam is not null) { errors.Add(new { row = i + 1, message = $"Unknown exam \"{badExam}\"" }); continue; }
            var options = new[] { row.OptionA, row.OptionB, row.OptionC, row.OptionD, row.OptionE }
                .Select(o => o?.Trim() ?? "").ToList();
            while (options.Count > 0 && options[^1].Length == 0) options.RemoveAt(options.Count - 1);
            var letter = (row.Answer ?? "").Trim().ToUpperInvariant();
            var loneLetter = letter.Length == 1 && letter[0] is >= 'A' and <= 'E';
            var saysTyped = (row.Type ?? "").Trim().ToLowerInvariant() is "typed" or "type" or "text" or "gap";
            if (saysTyped && options.Count > 0) { errors.Add(new { row = i + 1, message = "Leave the options blank when students type the answer" }); continue; }
            // A lone letter with no options is far more likely a forgotten set of options than a typed answer.
            var typed = saysTyped || (options.Count == 0 && letter.Length > 0 && !loneLetter);
            var answerIndex = letter.Length == 1 ? letter[0] - 'A' : -1;
            var (question, error) = await BuildQuestionAsync(null, new SaveEduQuestionRequest
            {
                SubjectId = subject.Id, TopicName = row.Topic, ExamIds = examIds, Text = row.Question ?? "", Options = options,
                Kind = typed ? EduQuestionKind.Typed : EduQuestionKind.Choice,
                Accepted = typed ? (row.Answer ?? "").Split('|').ToList() : null,
                MatchCase = typed && (row.MatchCase ?? "").Trim().ToLowerInvariant() is "yes" or "y" or "true" or "1",
                AnswerIndex = typed ? 0 : answerIndex, Explanation = row.Explanation, Difficulty = row.Difficulty, Year = row.Year, CourseId = r.CourseId,
            }, author, kind, ct);
            if (error is not null) { errors.Add(new { row = i + 1, message = error }); continue; }
            if (!have.Add((question!.SubjectId, SameAs(question.Text, question.Kind, question.OptionsJson, question.AnswerIndex, question.AcceptedJson, question.ImageUrl))))
            {
                errors.Add(new { row = i + 1, message = r.CourseId is null ? "Already in the bank, so it was skipped" : "Already in this course, so it was skipped" });
                continue;
            }
            question.Status = status;
            if (uploadedBy is { } by) question.CreatedBy = by.ToString();
            if (status == EduQuestionStatus.Approved && kind == "Admin") { question.ReviewedByName = author.FullName; question.ReviewedAtUtc = DateTime.UtcNow; }
            await unitOfWork.CreateAsync(question, ct);
            created++;
        }
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { created, failed = errors.Count, errors },
            created == 0 ? "No questions were added" : $"Added {created} question{(created == 1 ? "" : "s")}{(errors.Count > 0 ? $"; {errors.Count} row{(errors.Count == 1 ? "" : "s")} had problems" : "")}");
    }

    public async Task<ApiResponse<object>> TutorUploadImageAsync(long userId, UploadEduImageRequest r, CancellationToken ct)
    {
        var (ctx, err) = await RunsAnOrganisationAsync(userId, ct) ? await OpenAsync(userId, ct) : await OpenTutorAsync(userId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.TutorUploads, "Question uploads") is { } off) return off;
        return await UploadImageAsync(r, ct);
    }

    /// <summary>Stores a diagram and returns its address, to save on a question.</summary>
    internal Task<ApiResponse<object>> UploadImageAsync(UploadEduImageRequest r, CancellationToken ct) =>
        SaveImageAsync(r, "question", "edu/questions", "Diagram uploaded", true, ct);

    private async Task<ApiResponse<object>> SaveImageAsync(UploadEduImageRequest r, string name, string folder, string done, bool webp, CancellationToken ct)
    {
        var data = r.Data ?? "";
        if (data.Length > MaxImageBytes * 4 / 3 + 4) return Bad("That picture is too big. Use one under 600 KB.");
        var bytes = new byte[data.Length];
        if (data.Length == 0 || !Convert.TryFromBase64String(data, bytes, out var length)) return Bad("Choose a picture");
        bytes = bytes[..length];
        if (ImageExtension(bytes) is not { } extension || (extension == "webp" && !webp)) return Bad(webp ? "Use a PNG, JPEG or WebP picture" : "Use a PNG or JPEG picture");
        try
        {
            var saved = await images.UploadToFolderAsync(bytes, $"{name}.{extension}", folder, ct);
            return Ok(new { url = saved.Url }, done);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Edu picture upload to {Folder} failed", folder);
            return Fail(StatusCodes.Status502BadGateway, "We couldn't save the picture. Try again in a moment.", "UploadFailed");
        }
    }

    private const int MaxImageBytes = 600 * 1024;

    /// <summary>The type a picture really is, from its first bytes; null when it isn't one we show.</summary>
    private static string? ImageExtension(ReadOnlySpan<byte> b) =>
        b.StartsWith<byte>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "png"
        : b.StartsWith<byte>([0xFF, 0xD8, 0xFF]) ? "jpg"
        : b.Length > 12 && b.StartsWith("RIFF"u8) && b[8..].StartsWith("WEBP"u8) ? "webp"
        : null;

    /// <summary>Checks and fills a question from a request. Returns the reason when it's not valid.</summary>
    internal async Task<(EduQuestion? Question, string? Error)> BuildQuestionAsync(EduQuestion? q, SaveEduQuestionRequest r, User author, string kind, CancellationToken ct)
    {
        var text = Clip(r.Text, 4000);
        if (text is null) return (null, "Type the question");
        var typed = r.Kind == EduQuestionKind.Typed;
        // Sittings already taken were laid out for one kind, so a question can't switch.
        if (q is not null && r.Kind is not null && r.Kind != q.Kind) return (null, "A question can't change between options and typing. Add a new question instead.");
        if (q is not null) typed = q.Kind == EduQuestionKind.Typed;
        var options = typed ? [] : (r.Options ?? []).Select(o => o?.Trim() ?? "").ToList();
        var accepted = typed ? (r.Accepted ?? []).Select(a => a?.Trim() ?? "").Where(a => a.Length > 0).Distinct().ToList() : [];
        if (typed)
        {
            if (accepted.Count == 0) return (null, "Type the right answer");
            if (accepted.Count > TypedAnswer.MaxAccepted) return (null, $"Give at most {TypedAnswer.MaxAccepted} accepted answers");
            if (accepted.Any(a => a.Length > TypedAnswer.MaxLength)) return (null, $"An accepted answer is too long (at most {TypedAnswer.MaxLength} characters)");
        }
        else
        {
            if (options.Count < 2 || options.Count > 5) return (null, "Give 2 to 5 options, or have students type the answer");
            if (options.Any(o => o.Length == 0)) return (null, "An option is empty");
            if (options.Any(o => o.Length > 1000)) return (null, "An option is too long");
            // Capitals count: German "sie" and "Sie" are different answers.
            if (options.Distinct().Count() != options.Count) return (null, "Two options are the same");
            if (r.AnswerIndex < 0 || r.AnswerIndex >= options.Count) return (null, "Mark the right answer (A–" + (char)('A' + options.Count - 1) + ")");
        }
        // Only pictures uploaded here: an outside address could change later, or track the students who open it.
        var image = string.IsNullOrWhiteSpace(r.ImageUrl) ? null : r.ImageUrl.Trim();
        if (image is not null && image != q?.ImageUrl && (image.Length > 500 || !images.IsOwnImage(image))) return (null, "Upload the diagram here instead of linking to it");
        if (!await unitOfWork.Query<EduSubject>().AnyAsync(x => x.Id == r.SubjectId && !x.IsDeleted, ct)) return (null, "Pick a subject");
        if (r.Year is { } y && (y < 1950 || y > DateTime.UtcNow.Year + 1)) return (null, "That year doesn't look right");
        var difficulty = (r.Difficulty ?? "").Trim().ToLowerInvariant() switch
        {
            "easy" or "e" or "1" => "Easy",
            "hard" or "h" or "3" => "Hard",
            _ => "Medium",
        };

        long? topicId = null;
        if (r.TopicId is { } tid)
        {
            if (!await unitOfWork.Query<EduTopic>().AnyAsync(x => x.Id == tid && x.SubjectId == r.SubjectId && !x.IsDeleted, ct)) return (null, "That topic isn't in this subject");
            topicId = tid;
        }
        else if (Clip(r.TopicName, 160) is { } topicName)
        {
            var topic = await unitOfWork.Query<EduTopic>()
                .FirstOrDefaultAsync(x => x.SubjectId == r.SubjectId && !x.IsDeleted && x.Name.ToLower() == topicName.ToLower(), ct);
            if (topic is null)
            {
                topic = new EduTopic { SubjectId = r.SubjectId, Name = topicName, IsActive = true, CreatedBy = author.Id.ToString(), DateCreated = DateTime.UtcNow };
                await unitOfWork.CreateAsync(topic, ct);
                await unitOfWork.SaveChangesAsync(ct);
            }
            topicId = topic.Id;
        }
        var examIds = r.ExamIds is { Count: > 0 } ? await ValidIdsAsync<EduExam>(r.ExamIds, ct) : [];

        var now = DateTime.UtcNow;
        q ??= new EduQuestion { AuthorUserId = author.Id, AuthorName = author.FullName, AuthorKind = kind, IsActive = true, CreatedBy = author.Id.ToString(), DateCreated = now };
        q.SubjectId = r.SubjectId;
        q.TopicId = topicId;
        q.ExamTags = Tags(examIds);
        q.Text = text;
        q.ImageUrl = image;
        q.OptionsJson = Write(options);
        q.AnswerIndex = typed ? 0 : r.AnswerIndex;
        q.Kind = typed ? EduQuestionKind.Typed : EduQuestionKind.Choice;
        q.AcceptedJson = Write(accepted);
        q.MatchCase = typed && r.MatchCase;
        q.Explanation = Clip(r.Explanation, 4000);
        q.Difficulty = difficulty;
        q.Year = r.Year;
        q.CourseId = r.CourseId;
        q.DateUpdated = now;
        return (q, null);
    }

    // ---------------------------------------------------------------- courses (tutor)

    public async Task<ApiResponse<object>> TutorCoursesAsync(long userId, CancellationToken ct)
    {
        var (_, err) = await OpenTutorAsync(userId, ct);
        if (err is not null) return err;
        var courses = await unitOfWork.Query<EduCourse>().Where(x => x.TutorUserId == userId && !x.IsDeleted).OrderByDescending(x => x.Id).ToListAsync(ct);
        return Ok(new { courses = await CourseRowsAsync(courses, ct) });
    }

    internal async Task<List<object>> CourseRowsAsync(List<EduCourse> courses, CancellationToken ct)
    {
        var ids = courses.Select(x => x.Id).ToList();
        var students = await unitOfWork.Query<EduEnrollment>().Where(x => ids.Contains(x.CourseId) && !x.IsDeleted)
            .GroupBy(x => x.CourseId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var sets = await unitOfWork.Query<EduPracticeSet>().Where(x => ids.Contains(x.CourseId) && !x.IsDeleted)
            .GroupBy(x => x.CourseId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var subjectNames = await unitOfWork.Query<EduSubject>().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var examNames = await unitOfWork.Query<EduExam>().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var tutorIds = courses.Select(x => x.TutorUserId).Distinct().ToList();
        var tutors = await unitOfWork.Query<EduTutor>().Where(x => tutorIds.Contains(x.UserId)).ToDictionaryAsync(x => x.UserId, x => x.DisplayName, ct);
        var organisationIds = courses.Where(x => x.OrganisationId != null).Select(x => x.OrganisationId!.Value).Distinct().ToList();
        var organisations = organisationIds.Count == 0 ? [] : await unitOfWork.Query<EduOrganisation>().Where(x => organisationIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        return courses.Select(c => (object)new
        {
            c.Id, c.Title, c.Description, c.SubjectId, subject = subjectNames.GetValueOrDefault(c.SubjectId), c.ExamId,
            exam = c.ExamId is { } e ? examNames.GetValueOrDefault(e) : null, c.JoinCode, c.IsListed, c.CertificatesEnabled, c.PassMark,
            c.IsSuspended, students = students.GetValueOrDefault(c.Id), sets = sets.GetValueOrDefault(c.Id), price = c.PriceNaira,
            tutor = c.OrganisationId is { } org ? organisations.GetValueOrDefault(org) : tutors.GetValueOrDefault(c.TutorUserId), c.TutorUserId, c.OrganisationId, c.DateCreated,
        }).ToList();
    }

    public async Task<ApiResponse<object>> TutorSaveCourseAsync(long userId, long? id, SaveEduCourseRequest r, CancellationToken ct)
    {
        if (id is { } cid && await OrganisationOfCourseAsync(cid, ct) is not null)
        {
            var (staff, own, closed) = await OpenCourseAsync(userId, cid, ct);
            if (closed is not null) return closed;
            if (Feature(staff!.Config.Features.Courses, "Courses") is { } shut) return shut;
            var (changed, problem) = await SaveCourseAsync(staff.Config, own!.TutorUserId, cid, r, userId, ct);
            return problem ?? Ok(new { changed!.Id, changed.JoinCode }, "Saved");
        }
        var (ctx, err) = await OpenTutorAsync(userId, ct);
        if (err is not null) return err;
        var cfg = ctx!.Config;
        if (Feature(cfg.Features.Courses, "Courses") is { } off) return off;
        if (!cfg.Tutors.CanCreateCourses) return Fail(StatusCodes.Status403Forbidden, "Tutors can't run courses on AutVent Edu right now", "FeatureOff");
        var (course, error) = await SaveCourseAsync(cfg, userId, id, r, userId, ct);
        return error ?? Ok(new { course!.Id, course.JoinCode }, "Saved");
    }

    /// <summary>
    /// Creates or changes a tutor's course under one set of rules, whoever saves it: the tutor, or AutVent's admin for them.
    /// The caller checks the tutor is allowed to run courses.
    /// </summary>
    /// <param name="tutorUserId">Whose course it is: they get the join code, the students and the earnings.</param>
    /// <param name="actorId">Who is saving it, kept on the course.</param>
    /// <param name="organisationId">A new course for an organisation's own students, with no tutor (tutorUserId 0).</param>
    internal async Task<(EduCourse? Course, ApiResponse<object>? Error)> SaveCourseAsync(
        EduConfig cfg, long tutorUserId, long? id, SaveEduCourseRequest r, long actorId, CancellationToken ct, long? organisationId = null)
    {
        var title = Clip(r.Title, 200);
        if (title is null) return (null, Bad("Give the course a title"));
        if (!await unitOfWork.Query<EduSubject>().AnyAsync(x => x.Id == r.SubjectId && !x.IsDeleted, ct)) return (null, Bad("Pick a subject"));
        if (r.ExamId is { } eid && !await unitOfWork.Query<EduExam>().AnyAsync(x => x.Id == eid && !x.IsDeleted, ct)) return (null, Bad("Pick an exam"));

        EduCourse? course;
        if (id is { } cid)
        {
            course = await unitOfWork.Query<EduCourse>().FirstOrDefaultAsync(x => x.Id == cid && x.TutorUserId == tutorUserId && !x.IsDeleted, ct);
            if (course is null) return (null, NotFound("Course"));
        }
        else
        {
            var count = await unitOfWork.Query<EduCourse>().CountAsync(x => x.TutorUserId == tutorUserId && x.OrganisationId == organisationId && !x.IsDeleted, ct);
            if (organisationId is not null && count >= OrganisationMaxCourses)
                return (null, Fail(StatusCodes.Status409Conflict, $"An organisation can run at most {OrganisationMaxCourses} courses", "CourseLimit"));
            if (organisationId is null && cfg.Tutors.MaxCoursesPerTutor > 0 && count >= cfg.Tutors.MaxCoursesPerTutor)
                return (null, Fail(StatusCodes.Status409Conflict, $"Tutors can run at most {cfg.Tutors.MaxCoursesPerTutor} courses", "CourseLimit"));
            string code;
            do code = RandomCode(6);
            while (await unitOfWork.Query<EduCourse>().AnyAsync(x => x.JoinCode == code, ct));
            course = new EduCourse { TutorUserId = tutorUserId, OrganisationId = organisationId, JoinCode = code, IsActive = true, CreatedBy = actorId.ToString(), DateCreated = DateTime.UtcNow };
        }
        course.Title = title;
        course.Description = Clip(r.Description, 4000);
        course.SubjectId = r.SubjectId;
        course.ExamId = r.ExamId;
        var shared = course.OrganisationId is not null; // only for its own students, and always free
        course.IsListed = r.IsListed && !shared;
        course.CertificatesEnabled = r.CertificatesEnabled;
        course.PassMark = Math.Clamp(r.PassMark, 0, 100);
        var price = shared ? 0 : Math.Round(r.PriceNaira ?? 0, 2);
        if (price < 0) return (null, Bad("The price can't be negative"));
        // Only a new price has to fit today's rules, so other details can still be changed after the rules move.
        if (price > 0 && price != course.PriceNaira)
        {
            var fees = (await GetEarningsSettingsAsync(ct)).CourseFees;
            if (!fees.Enabled) return (null, Fail(StatusCodes.Status403Forbidden, "Paid courses aren't available right now. Make it free.", "CourseFeesOff"));
            if (price < fees.MinPriceNaira || price > fees.MaxPriceNaira)
                return (null, Bad($"Set a price between NGN {fees.MinPriceNaira:N0} and NGN {fees.MaxPriceNaira:N0}, or 0 for free"));
        }
        course.PriceNaira = price;
        course.UpdatedBy = actorId.ToString();
        course.DateUpdated = DateTime.UtcNow;
        if (course.Id == 0) await unitOfWork.CreateAsync(course, ct); else unitOfWork.Update(course);
        await unitOfWork.SaveChangesAsync(ct);
        return (course, null);
    }

    public async Task<ApiResponse<object>> TutorCourseAsync(long userId, long id, CancellationToken ct)
    {
        var (_, course, err) = await OpenCourseAsync(userId, id, ct);
        if (err is not null) return err;
        return Ok(await CourseDetailAsync(course!, ct));
    }

    /// <summary>A course with its sets, students (with scores) and certificates. For the tutor and AutVent's admin.</summary>
    /// <param name="setUpBy">Admin only: who at AutVent set the course up, when the tutor didn't.</param>
    internal async Task<object> CourseDetailAsync(EduCourse course, CancellationToken ct, string? setUpBy = null)
    {
        var row = (await CourseRowsAsync([course], ct))[0];
        var sets = await unitOfWork.Query<EduPracticeSet>().Where(x => x.CourseId == course.Id && !x.IsDeleted).OrderBy(x => x.Id).ToListAsync(ct);
        var sessions = await unitOfWork.Query<EduSession>().Where(x => x.CourseId == course.Id && !x.IsDeleted && x.Status == "Submitted")
            .Select(x => new { x.UserId, x.PracticeSetId, x.Score, x.QuestionCount, x.SubmittedAtUtc }).ToListAsync(ct);
        var enrolled = await unitOfWork.Query<EduEnrollment>().Where(x => x.CourseId == course.Id && !x.IsDeleted)
            .Join(unitOfWork.Query<User>(), e => e.UserId, u => u.Id, (e, u) => new { u.Id, u.FullName, u.EmailAddress, e.JoinedAtUtc })
            .ToListAsync(ct);
        var certificates = await unitOfWork.Query<EduCertificate>().Where(x => x.CourseId == course.Id && !x.IsDeleted)
            .OrderByDescending(x => x.IssuedAtUtc).ToListAsync(ct);
        var courseQuestions = await unitOfWork.Query<EduQuestion>().CountAsync(x => x.CourseId == course.Id && !x.IsDeleted, ct);

        return new
        {
            course = row,
            setUpBy,
            courseQuestions,
            sets = sets.Select(s => new
            {
                s.Id, s.Title, s.Instructions, questionIds = Read<List<long>>(s.QuestionIdsJson) ?? [], s.RandomCount, s.DurationMinutes,
                s.MaxAttempts, s.OpensAtUtc, s.ClosesAtUtc, s.IsPublished,
                attempts = sessions.Count(x => x.PracticeSetId == s.Id),
                average = Percent(sessions.Where(x => x.PracticeSetId == s.Id).Sum(x => x.Score), sessions.Where(x => x.PracticeSetId == s.Id).Sum(x => x.QuestionCount)),
            }).ToList(),
            students = enrolled.Select(u =>
            {
                var mine = sessions.Where(x => x.UserId == u.Id).ToList();
                var cert = certificates.FirstOrDefault(c => c.UserId == u.Id && c.RevokedAtUtc == null);
                return new
                {
                    userId = u.Id, name = u.FullName,
                    // Students share scores with an organisation, not how to reach them.
                    email = course.OrganisationId is null ? u.EmailAddress : null, u.JoinedAtUtc, attempts = mine.Count,
                    setsDone = mine.Select(x => x.PracticeSetId).Distinct().Count(),
                    average = AveragePercent(mine.Select(x => (x.PracticeSetId, x.Score, x.QuestionCount))),
                    lastAt = mine.Max(x => x.SubmittedAtUtc),
                    certificate = cert?.Code,
                };
            }).OrderBy(x => x.name).ToList(),
            certificates = certificates.Select(c => new { c.Code, c.UserId, c.StudentName, c.ScorePercent, c.IssuedAtUtc, c.RevokedAtUtc, c.Note }).ToList(),
        };
    }

    private static int Percent(int score, int total) => total == 0 ? 0 : (int)Math.Round(100.0 * score / total);

    /// <summary>A student's course average: their best attempt at each set, averaged.</summary>
    private static int AveragePercent(IEnumerable<(long? SetId, int Score, int Total)> attempts)
    {
        var best = attempts.Where(a => a.Total > 0).GroupBy(a => a.SetId).Select(g => g.Max(a => 100.0 * a.Score / a.Total)).ToList();
        return best.Count == 0 ? 0 : (int)Math.Round(best.Average());
    }

    public async Task<ApiResponse<object>> TutorSaveSetAsync(long userId, long courseId, long? setId, SaveEduPracticeSetRequest r, CancellationToken ct)
    {
        var (_, course, err) = await OpenCourseAsync(userId, courseId, ct);
        if (err is not null) return err;
        return await SaveSetAsync(course!, setId, r, userId, ct);
    }

    /// <summary>Creates or changes a practice set, for the tutor or for AutVent's admin on their behalf.</summary>
    internal async Task<ApiResponse<object>> SaveSetAsync(EduCourse course, long? setId, SaveEduPracticeSetRequest r, long actorId, CancellationToken ct)
    {
        var title = Clip(r.Title, 200);
        if (title is null) return Bad("Give the set a title");
        var picked = (r.QuestionIds ?? []).Distinct().ToList();
        if (picked.Count > 0)
        {
            // Open-bank questions that are live, or the tutor's own questions for this course.
            var allowed = await unitOfWork.Query<EduQuestion>()
                .Where(x => picked.Contains(x.Id) && !x.IsDeleted && x.Status == EduQuestionStatus.Approved && (x.CourseId == null || x.CourseId == course.Id))
                .Select(x => x.Id).ToListAsync(ct);
            if (allowed.Count != picked.Count) return Bad("Some picked questions can't be used in this course");
        }
        else if (r.RandomCount <= 0) return Bad("Pick questions, or say how many to draw at random");
        if (r.OpensAtUtc is { } o && r.ClosesAtUtc is { } c && c <= o) return Bad("The set must close after it opens");

        EduPracticeSet? set;
        if (setId is { } sid)
        {
            set = await unitOfWork.Query<EduPracticeSet>().FirstOrDefaultAsync(x => x.Id == sid && x.CourseId == course.Id && !x.IsDeleted, ct);
            if (set is null) return NotFound("Practice set");
        }
        else set = new EduPracticeSet { CourseId = course.Id, IsActive = true, CreatedBy = actorId.ToString(), DateCreated = DateTime.UtcNow };
        set.Title = title;
        set.Instructions = Clip(r.Instructions, 2000);
        set.QuestionIdsJson = Write(picked);
        set.RandomCount = picked.Count > 0 ? 0 : Math.Clamp(r.RandomCount, 1, 200);
        set.DurationMinutes = Math.Clamp(r.DurationMinutes, 0, 600);
        set.MaxAttempts = Math.Clamp(r.MaxAttempts, 0, 100);
        set.OpensAtUtc = r.OpensAtUtc;
        set.ClosesAtUtc = r.ClosesAtUtc;
        set.IsPublished = r.IsPublished;
        set.UpdatedBy = actorId.ToString();
        set.DateUpdated = DateTime.UtcNow;
        if (set.Id == 0) await unitOfWork.CreateAsync(set, ct); else unitOfWork.Update(set);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { set.Id }, "Saved");
    }

    public async Task<ApiResponse<object>> TutorAddStudentAsync(long userId, long courseId, AddEduCourseStudentRequest r, CancellationToken ct)
    {
        var (_, course, err) = await OpenCourseAsync(userId, courseId, ct);
        if (err is not null) return err;
        if (course!.OrganisationId is not null) return Bad("Only your own students can join this course. They'll find it on their Courses page.");
        var email = (r.Email ?? "").Trim().ToLowerInvariant();
        var student = await unitOfWork.Query<User>().FirstOrDefaultAsync(x => x.EmailAddress.ToLower() == email && !x.IsDeleted, ct);
        if (student is null)
            return Fail(StatusCodes.Status404NotFound, $"No AutVent Edu account uses that email. Ask them to sign up, or share the join code {course.JoinCode}.", "NotFound");
        await EnrollAsync(course, student.Id, ct);
        return Ok(new { userId = student.Id, name = student.FullName }, $"{student.FullName} added");
    }

    public async Task<ApiResponse<object>> TutorRemoveStudentAsync(long userId, long courseId, long studentId, CancellationToken ct)
    {
        var (_, _, err) = await OpenCourseAsync(userId, courseId, ct);
        if (err is not null) return err;
        return await LeaveAsync(courseId, studentId, ct);
    }

    private async Task EnrollAsync(EduCourse course, long studentId, CancellationToken ct)
    {
        if (await unitOfWork.Query<EduEnrollment>().AnyAsync(x => x.CourseId == course.Id && x.UserId == studentId && !x.IsDeleted, ct)) return;
        var now = DateTime.UtcNow;
        await unitOfWork.CreateAsync(new EduEnrollment { CourseId = course.Id, UserId = studentId, JoinedAtUtc = now, IsActive = true, CreatedBy = studentId.ToString(), DateCreated = now }, ct);
        if (!await unitOfWork.Query<EduProfile>().AnyAsync(x => x.UserId == studentId, ct))
        {
            var user = await unitOfWork.Query<User>().FirstAsync(x => x.Id == studentId, ct);
            var p = NewProfile(user);
            p.IsStudent = true;
            p.SubjectIdsJson = Write(new List<long> { course.SubjectId });
            await unitOfWork.CreateAsync(p, ct);
        }
        await unitOfWork.SaveChangesAsync(ct);
    }

    private async Task<ApiResponse<object>> LeaveAsync(long courseId, long studentId, CancellationToken ct)
    {
        var e = await unitOfWork.Query<EduEnrollment>().FirstOrDefaultAsync(x => x.CourseId == courseId && x.UserId == studentId && !x.IsDeleted, ct);
        if (e is null) return NotFound("Enrolment");
        e.IsDeleted = true;
        e.DateDeleted = DateTime.UtcNow;
        unitOfWork.Update(e);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { removed = true }, "Removed");
    }

    // ---------------------------------------------------------------- certificates

    public async Task<ApiResponse<object>> IssueCertificateAsync(long userId, long courseId, IssueEduCertificateRequest r, CancellationToken ct)
    {
        var (ctx, course, err) = await OpenCourseAsync(userId, courseId, ct);
        if (err is not null) return err;
        var cfg = ctx!.Config;
        if (Feature(cfg.Features.Certificates, "Certificates") is { } off) return off;
        if (!cfg.Tutors.CanIssueCertificates) return Fail(StatusCodes.Status403Forbidden, "Tutors can't issue certificates right now", "FeatureOff");
        if (!course!.CertificatesEnabled) return Bad("Turn on certificates for this course first");
        if (!await unitOfWork.Query<EduEnrollment>().AnyAsync(x => x.CourseId == courseId && x.UserId == r.UserId && !x.IsDeleted, ct))
            return NotFound("Student");
        if (await unitOfWork.Query<EduCertificate>().AnyAsync(x => x.CourseId == courseId && x.UserId == r.UserId && x.RevokedAtUtc == null && !x.IsDeleted, ct))
            return Fail(StatusCodes.Status409Conflict, "This student already has a certificate for this course", "Exists");
        var attempts = await unitOfWork.Query<EduSession>().Where(x => x.CourseId == courseId && x.UserId == r.UserId && x.Status == "Submitted" && !x.IsDeleted)
            .Select(x => new { x.PracticeSetId, x.Score, x.QuestionCount }).ToListAsync(ct);
        if (attempts.Count == 0) return Bad("The student hasn't finished any practice set in this course yet");
        var average = AveragePercent(attempts.Select(a => (a.PracticeSetId, a.Score, a.QuestionCount)));
        if (average < course.PassMark) return Bad($"The student's average is {average}%. The pass mark is {course.PassMark}%.");

        var student = await unitOfWork.Query<User>().FirstAsync(x => x.Id == r.UserId, ct);
        string code;
        do code = "AVE-" + RandomCode(8);
        while (await unitOfWork.Query<EduCertificate>().AnyAsync(x => x.Code == code, ct));
        var now = DateTime.UtcNow;
        var cert = new EduCertificate
        {
            Code = code, CourseId = course.Id, UserId = student.Id, StudentName = student.FullName, CourseTitle = course.Title,
            TutorName = course.OrganisationId is { } org ? (await OrganisationNameAsync(org, ct))! : ctx.Tutor!.DisplayName, ScorePercent = average, Note = Clip(r.Note, 500), IssuedAtUtc = now,
            IsActive = true, CreatedBy = userId.ToString(), DateCreated = now
        };
        await unitOfWork.CreateAsync(cert, ct);
        await unitOfWork.SaveChangesAsync(ct);
        await QueueCertificateEmailAsync(cert, student, ct);
        return Ok(new { code }, $"Certificate issued to {student.FullName}");
    }

    public async Task<ApiResponse<object>> RevokeCertificateAsync(long userId, string code, bool asAdmin, CancellationToken ct)
    {
        var cert = await unitOfWork.Query<EduCertificate>().FirstOrDefaultAsync(x => x.Code == code && !x.IsDeleted, ct);
        if (cert is null) return NotFound("Certificate");
        if (!asAdmin && !await unitOfWork.Query<EduCourse>().AnyAsync(x => x.Id == cert.CourseId && x.TutorUserId == userId, ct)
            && (await OrganisationOfCourseAsync(cert.CourseId, ct) is null || (await OpenCourseAsync(userId, cert.CourseId, ct)).Error is not null)) return NotFound("Certificate");
        if (cert.RevokedAtUtc != null) return Ok(new { revoked = true }, "Already revoked");
        cert.RevokedAtUtc = DateTime.UtcNow;
        cert.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(cert);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { revoked = true }, "Certificate revoked");
    }

    /// <summary>Public: anyone with the code can check a certificate.</summary>
    public async Task<ApiResponse<object>> VerifyCertificateAsync(string code, CancellationToken ct)
    {
        var clean = (code ?? "").Trim().ToUpperInvariant();
        var cert = await unitOfWork.Query<EduCertificate>().AsNoTracking().FirstOrDefaultAsync(x => x.Code == clean && !x.IsDeleted, ct);
        if (cert is null) return NotFound("Certificate");
        return Ok(new { cert.Code, cert.StudentName, cert.CourseTitle, cert.TutorName, cert.ScorePercent, cert.IssuedAtUtc, cert.RevokedAtUtc, valid = cert.RevokedAtUtc == null });
    }

    public async Task<ApiResponse<object>> MyCertificatesAsync(long userId, CancellationToken ct)
    {
        var rows = await unitOfWork.Query<EduCertificate>().Where(x => x.UserId == userId && !x.IsDeleted)
            .OrderByDescending(x => x.IssuedAtUtc)
            .Select(x => new { x.Code, x.CourseTitle, x.TutorName, x.ScorePercent, x.IssuedAtUtc, x.RevokedAtUtc }).ToListAsync(ct);
        return Ok(new { certificates = rows });
    }

    // ---------------------------------------------------------------- courses (student)

    public const int OpenCoursesPageSize = 12;

    /// <summary>The student's courses, plus a page of open courses they haven't joined (newest first, optionally searched).</summary>
    public async Task<ApiResponse<object>> StudentCoursesAsync(long userId, int page, string? search, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.Courses, "Courses") is { } off) return off;
        var mine = await unitOfWork.Query<EduEnrollment>().Where(x => x.UserId == userId && !x.IsDeleted).Select(x => x.CourseId).ToListAsync(ct);
        var enrolled = await unitOfWork.Query<EduCourse>().Where(x => mine.Contains(x.Id) && !x.IsDeleted && !x.IsSuspended).ToListAsync(ct);
        // Courses only this student's organisations' students can join.
        var myOrganisations = await StudentOrganisationIdsAsync(ctx.Config, userId, ct);
        enrolled = enrolled.Where(x => x.OrganisationId is not { } org || myOrganisations.Contains(org)).ToList();
        var fromOrganisations = myOrganisations.Count == 0 ? [] : await unitOfWork.Query<EduCourse>()
            .Where(x => x.OrganisationId != null && myOrganisations.Contains(x.OrganisationId.Value) && !x.IsDeleted && !x.IsSuspended && !mine.Contains(x.Id)).OrderByDescending(x => x.Id).ToListAsync(ct);
        var open = unitOfWork.Query<EduCourse>().Where(x => x.IsListed && !x.IsDeleted && !x.IsSuspended && !mine.Contains(x.Id) && x.TutorUserId != userId)
            .Where(x => unitOfWork.Query<EduTutor>().Any(t => t.UserId == x.TutorUserId && t.Status == EduTutorStatus.Approved));
        var q = (search ?? string.Empty).Trim();
        if (q.Length > 0)
        {
            var like = $"%{q.Replace("%", "").Replace("_", "")}%";
            open = open.Where(x => EF.Functions.ILike(x.Title, like) || (x.Description != null && EF.Functions.ILike(x.Description, like)));
        }
        var total = await open.CountAsync(ct);
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)OpenCoursesPageSize));
        page = Math.Clamp(page, 1, pages);
        var listed = await open.OrderByDescending(x => x.Id).Skip((page - 1) * OpenCoursesPageSize).Take(OpenCoursesPageSize).ToListAsync(ct);
        var fees = (await GetEarningsSettingsAsync(ct)).CourseFees;
        return Ok(new
        {
            enrolled = await CourseRowsAsync(enrolled, ct),
            listed = await CourseRowsAsync(listed, ct),
            fromOrganisations = await CourseRowsAsync(fromOrganisations, ct),
            paging = new { page, pageSize = OpenCoursesPageSize, total, pages },
            paidCourses = fees.Enabled,
        });
    }

    public async Task<ApiResponse<object>> JoinCourseAsync(long userId, string? code, long? courseId, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.Courses, "Courses") is { } off) return off;
        if (TrialOver(ctx.Config, ctx.Profile) is { } over) return over;
        var (course, closed) = await FindJoinableCourseAsync(userId, code, courseId, ct);
        if (closed is not null) return closed;
        if (await CoursePriceAsync(course!, ct) is { } price)
            return Fail(StatusCodes.Status402PaymentRequired, $"{course!.Title} costs NGN {price:N0}. Pay to join.", "PaymentRequired");
        await EnsureStudentAsync(ctx, ct);
        await EnrollAsync(course!, userId, ct);
        return Ok(new { course!.Id, course.Title }, $"You've joined {course.Title}");
    }

    /// <summary>The price a student must pay, or null when the course is free (or paid courses are switched off).</summary>
    private async Task<decimal?> CoursePriceAsync(EduCourse course, CancellationToken ct)
    {
        if (course.PriceNaira <= 0) return null;
        return (await GetEarningsSettingsAsync(ct)).CourseFees.Enabled ? course.PriceNaira : null;
    }

    private async Task<(EduCourse? Course, ApiResponse<object>? Error)> FindJoinableCourseAsync(long userId, string? code, long? courseId, CancellationToken ct)
    {
        EduCourse? course;
        if (courseId is { } id)
            course = await unitOfWork.Query<EduCourse>().FirstOrDefaultAsync(x => x.Id == id && (x.IsListed || x.OrganisationId != null) && !x.IsDeleted && !x.IsSuspended, ct);
        else
        {
            var clean = (code ?? "").Trim().ToUpperInvariant();
            course = await unitOfWork.Query<EduCourse>().FirstOrDefaultAsync(x => x.JoinCode == clean && !x.IsDeleted && !x.IsSuspended, ct);
        }
        if (course is null) return (null, Fail(StatusCodes.Status404NotFound, "No open course matches that code", "NotFound"));
        if (course.TutorUserId == userId) return (null, Bad("That's your own course"));
        if (course.OrganisationId is not null)
        {
            // The same answer as for a course that doesn't exist, so its id gives nothing away.
            if (!await CanTakeCourseAsync(course, userId, ct)) return (null, Fail(StatusCodes.Status404NotFound, "No open course matches that code", "NotFound"));
        }
        else if (!await unitOfWork.Query<EduTutor>().AnyAsync(x => x.UserId == course.TutorUserId && x.Status == EduTutorStatus.Approved, ct))
            return (null, Fail(StatusCodes.Status409Conflict, "This course isn't open right now", "CourseClosed"));
        if (await unitOfWork.Query<EduEnrollment>().AnyAsync(x => x.CourseId == course.Id && x.UserId == userId && !x.IsDeleted, ct))
            return (null, Fail(StatusCodes.Status409Conflict, "You're already in this course", "AlreadyJoined"));
        return (course, null);
    }

    /// <summary>Starts a Paystack checkout for a paid course. AutVent keeps its share; the tutor earns the rest.</summary>
    public async Task<ApiResponse<object>> CourseCheckoutAsync(long userId, string? code, long? courseId, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.Courses, "Courses") is { } off) return off;
        if (TrialOver(ctx.Config, ctx.Profile) is { } over) return over;
        var (course, closed) = await FindJoinableCourseAsync(userId, code, courseId, ct);
        if (closed is not null) return closed;
        if (await CoursePriceAsync(course!, ct) is not { } price) return Bad("This course is free. Join it instead.");
        if (!paystack.IsConfigured) return Fail(StatusCodes.Status503ServiceUnavailable, "Online payment isn't available right now", "PaystackOff");
        await EnsureStudentAsync(ctx, ct);

        var payment = new EduPayment
        {
            UserId = userId, CourseId = course!.Id, PlanCode = "course", PlanName = course.Title.Length > 100 ? course.Title[..100] : course.Title,
            Days = 0, Amount = price, Status = "Pending",
            Reference = PaymentReferencePrefix + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(10)).ToLowerInvariant(),
            IsActive = true, CreatedBy = userId.ToString(), DateCreated = DateTime.UtcNow,
        };
        await unitOfWork.CreateAsync(payment, ct);
        await unitOfWork.SaveChangesAsync(ct);
        try
        {
            var url = await paystack.InitializeTransactionAsync(ctx.User.EmailAddress, ToMinor(price), payment.Reference,
                $"{EduBase()}/plans/return?reference={payment.Reference}",
                new Dictionary<string, string> { ["purpose"] = "edu_course", ["course"] = course.Id.ToString(), ["payment_reference"] = payment.Reference }, ct);
            return Ok(new { paymentUrl = url, reference = payment.Reference, amount = price }, "Continue to payment");
        }
        catch (Exception ex) when (ex is Infrastructure.Payments.PaystackApiException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Paystack checkout for Edu course payment {Reference} could not start.", payment.Reference);
            payment.Status = "Failed";
            unitOfWork.Update(payment);
            await unitOfWork.SaveChangesAsync(ct);
            return Fail(StatusCodes.Status502BadGateway, "We couldn't start the payment. Please try again.", "PaymentStartFailed");
        }
    }

    public async Task<ApiResponse<object>> LeaveCourseAsync(long userId, long courseId, CancellationToken ct) => await LeaveAsync(courseId, userId, ct);

    public async Task<ApiResponse<object>> StudentCourseAsync(long userId, long courseId, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.Courses, "Courses") is { } off) return off;
        if (!await unitOfWork.Query<EduEnrollment>().AnyAsync(x => x.CourseId == courseId && x.UserId == userId && !x.IsDeleted, ct)) return NotFound("Course");
        var course = await unitOfWork.Query<EduCourse>().FirstOrDefaultAsync(x => x.Id == courseId && !x.IsDeleted && !x.IsSuspended, ct);
        if (course is null || !await CanTakeCourseAsync(course, userId, ct)) return NotFound("Course");
        var now = DateTime.UtcNow;
        var sets = await unitOfWork.Query<EduPracticeSet>().Where(x => x.CourseId == courseId && !x.IsDeleted && x.IsPublished).OrderBy(x => x.Id).ToListAsync(ct);
        var attempts = await unitOfWork.Query<EduSession>().Where(x => x.CourseId == courseId && x.UserId == userId && !x.IsDeleted)
            .Select(x => new { x.Id, x.PracticeSetId, x.Status, x.Score, x.QuestionCount, x.SubmittedAtUtc }).ToListAsync(ct);
        var cert = await unitOfWork.Query<EduCertificate>().Where(x => x.CourseId == courseId && x.UserId == userId && !x.IsDeleted && x.RevokedAtUtc == null)
            .Select(x => new { x.Code, x.IssuedAtUtc, x.ScorePercent }).FirstOrDefaultAsync(ct);
        var tutor = await unitOfWork.Query<EduTutor>().Where(x => x.UserId == course.TutorUserId).Select(x => new { x.DisplayName, x.Bio, x.Qualifications }).FirstOrDefaultAsync(ct);
        var done = attempts.Where(a => a.Status == "Submitted").ToList();
        return Ok(new
        {
            course = (await CourseRowsAsync([course], ct))[0],
            tutor,
            average = AveragePercent(done.Select(a => (a.PracticeSetId, a.Score, a.QuestionCount))),
            certificate = cert,
            sets = sets.Select(s =>
            {
                var mine = attempts.Where(a => a.PracticeSetId == s.Id).ToList();
                var finished = mine.Where(a => a.Status == "Submitted").ToList();
                var open = (s.OpensAtUtc == null || s.OpensAtUtc <= now) && (s.ClosesAtUtc == null || s.ClosesAtUtc > now);
                return new
                {
                    s.Id, s.Title, s.Instructions, s.DurationMinutes, s.MaxAttempts, s.OpensAtUtc, s.ClosesAtUtc,
                    questionCount = s.RandomCount > 0 ? s.RandomCount : (Read<List<long>>(s.QuestionIdsJson) ?? []).Count,
                    attempts = mine.Count,
                    best = finished.Count == 0 ? (int?)null : finished.Max(a => Percent(a.Score, a.QuestionCount)),
                    inProgressId = mine.FirstOrDefault(a => a.Status == "InProgress")?.Id,
                    canStart = open && (s.MaxAttempts == 0 || mine.Count < s.MaxAttempts),
                    open,
                };
            }).ToList(),
        });
    }

    public async Task<ApiResponse<object>> StartSetAsync(long userId, long courseId, long setId, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.Courses, "Courses") is { } off) return off;
        if (TrialOver(ctx.Config, ctx.Profile) is { } over) return over;
        if (!await unitOfWork.Query<EduEnrollment>().AnyAsync(x => x.CourseId == courseId && x.UserId == userId && !x.IsDeleted, ct)) return NotFound("Course");
        var course = await unitOfWork.Query<EduCourse>().FirstOrDefaultAsync(x => x.Id == courseId && !x.IsDeleted && !x.IsSuspended, ct);
        if (course is null || !await CanTakeCourseAsync(course, userId, ct)) return NotFound("Course");
        var set = await unitOfWork.Query<EduPracticeSet>().FirstOrDefaultAsync(x => x.Id == setId && x.CourseId == courseId && !x.IsDeleted && x.IsPublished, ct);
        if (set is null) return NotFound("Practice set");
        var now = DateTime.UtcNow;
        if (set.OpensAtUtc is { } o && o > now) return Fail(StatusCodes.Status409Conflict, "This set hasn't opened yet", "NotOpen");
        if (set.ClosesAtUtc is { } c && c <= now) return Fail(StatusCodes.Status409Conflict, "This set has closed", "Closed");
        var running = await unitOfWork.Query<EduSession>()
            .FirstOrDefaultAsync(x => x.PracticeSetId == setId && x.UserId == userId && x.Status == "InProgress" && !x.IsDeleted, ct);
        if (running is not null) return await GetSessionAsync(userId, running.Id, ct);
        var tries = await unitOfWork.Query<EduSession>().CountAsync(x => x.PracticeSetId == setId && x.UserId == userId && !x.IsDeleted, ct);
        if (set.MaxAttempts > 0 && tries >= set.MaxAttempts) return Fail(StatusCodes.Status409Conflict, "You've used all your attempts at this set", "NoAttempts");

        List<long> ids;
        var picked = Read<List<long>>(set.QuestionIdsJson) ?? [];
        if (picked.Count > 0)
        {
            var live = await unitOfWork.Query<EduQuestion>().Where(x => picked.Contains(x.Id) && !x.IsDeleted).Select(x => x.Id).ToListAsync(ct);
            ids = picked.Where(live.Contains).ToList();
        }
        else ids = await DrawAsync(userId, course.SubjectId, course.ExamId, null, course.Id, set.RandomCount, ct);
        if (ids.Count == 0) return Fail(StatusCodes.Status409Conflict, "This set has no questions yet. Let your tutor know.", "NoQuestions");

        // Keep the tutor's order for picked questions; random draws are already mixed.
        var session = await CreateSessionAsync(userId, "Course", $"{course.Title}: {set.Title}", course.ExamId, [course.SubjectId], course.Id, set.Id, ids, set.DurationMinutes, ct);
        return await SessionViewAsync(ctx, session, ct);
    }
}
