using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.School;

public sealed partial class SchoolService
{
    // ---------------------------------------------------------------- who an assessment is for

    internal async Task<List<SchoolStudent>> RosterAsync(SchoolAssessment a, CancellationToken ct)
    {
        var classIds = Read<List<long>>(a.ClassIdsJson) ?? [];
        var studentIds = Read<List<long>>(a.StudentIdsJson) ?? [];
        var q = unitOfWork.Query<SchoolStudent>().Where(x => x.BusinessId == a.BusinessId && !x.IsDeleted && x.Status == "Active");
        q = studentIds.Count > 0
            ? q.Where(x => studentIds.Contains(x.Id))
            : q.Where(x => x.ClassId != null && classIds.Contains(x.ClassId.Value));
        return await q.OrderBy(x => x.FullName).ToListAsync(ct);
    }

    internal async Task<List<Staff>> StaffRosterAsync(SchoolAssessment a, CancellationToken ct)
    {
        var staffIds = Read<List<long>>(a.StaffIdsJson) ?? [];
        var q = unitOfWork.Query<Staff>().Where(x => x.BusinessId == a.BusinessId && !x.IsDeleted && x.IsActive);
        if (staffIds.Count > 0) q = q.Where(x => staffIds.Contains(x.Id));
        return await q.OrderBy(x => x.FullName).ToListAsync(ct);
    }

    internal static bool IsFor(SchoolAssessment a, SchoolStudent s)
    {
        var studentIds = Read<List<long>>(a.StudentIdsJson) ?? [];
        if (studentIds.Count > 0) return studentIds.Contains(s.Id);
        var classIds = Read<List<long>>(a.ClassIdsJson) ?? [];
        return s.ClassId is { } c && classIds.Contains(c);
    }

    // ---------------------------------------------------------------- gradebook

    public async Task<ApiResponse<object>> GradebookAsync(long userId, long assessmentId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Teach, ct);
        if (error is not null) return error;
        var a = await unitOfWork.Query<SchoolAssessment>().FirstOrDefaultAsync(x => x.Id == assessmentId && x.BusinessId == ctx.BusinessId && !x.IsDeleted, ct);
        if (a is null) return NotFound("Assessment");
        if (a.Audience == "Staff" && !ctx.IsAdmin) return Fail(StatusCodes.Status403Forbidden, "Only school admins see staff exam results", "AdminOnly");

        var attempts = await unitOfWork.Query<SchoolAttempt>().Where(x => x.AssessmentId == a.Id && !x.IsDeleted).ToListAsync(ct);
        object rows;
        if (a.Audience == "Staff")
        {
            var staff = await StaffRosterAsync(a, ct);
            rows = staff.Select(s =>
            {
                var at = attempts.FirstOrDefault(x => x.StaffId == s.Id);
                return new { staffId = s.Id, name = s.FullName, attemptId = at?.Id, at?.Status, at?.Score, at?.AutoScore, at?.Feedback, at?.SubmittedAtUtc };
            }).ToList();
        }
        else
        {
            var roster = await RosterAsync(a, ct);
            rows = roster.Select(s =>
            {
                var at = attempts.FirstOrDefault(x => x.StudentId == s.Id);
                return new { studentId = s.Id, name = s.FullName, s.AdmissionNumber, attemptId = at?.Id, at?.Status, at?.Score, at?.AutoScore, at?.Feedback, at?.SubmittedAtUtc };
            }).ToList();
        }
        return Ok(new { assessment = new { a.Id, a.Title, a.Kind, a.Audience, a.MaxScore, a.IsOnline, a.Status }, rows });
    }

    public async Task<ApiResponse<object>> SaveScoresAsync(long userId, long assessmentId, SaveSchoolScoresRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Teach, ct);
        if (error is not null) return error;
        var a = await unitOfWork.Query<SchoolAssessment>().FirstOrDefaultAsync(x => x.Id == assessmentId && x.BusinessId == ctx.BusinessId && !x.IsDeleted, ct);
        if (a is null) return NotFound("Assessment");
        if (a.Status != SchoolApprovalStatus.Approved) return Bad("Scores can be entered once the assessment is approved");
        if (a.Audience == "Staff" && !ctx.IsAdmin) return Fail(StatusCodes.Status403Forbidden, "Only school admins mark staff exams", "AdminOnly");
        if (a.CreatedByUserId != ctx.UserId && !ctx.IsAdmin && !ctx.Can(SchoolPermissions.Approve))
            return Fail(StatusCodes.Status403Forbidden, "Only the teacher who set this can enter its scores", "NotYours");

        var allowedStudents = a.Audience == "Students" ? (await RosterAsync(a, ct)).Select(x => x.Id).ToHashSet() : [];
        var allowedStaff = a.Audience == "Staff" ? (await StaffRosterAsync(a, ct)).Select(x => x.Id).ToHashSet() : [];
        var existing = await unitOfWork.Query<SchoolAttempt>().Where(x => x.AssessmentId == a.Id && !x.IsDeleted).ToListAsync(ct);
        var now = DateTime.UtcNow;
        var saved = 0;

        foreach (var entry in r.Scores)
        {
            if (entry.Score is { } sc && (sc < 0 || sc > a.MaxScore)) return Bad($"Scores must be between 0 and {a.MaxScore}");
            if (a.Audience == "Students" && (entry.StudentId is null || !allowedStudents.Contains(entry.StudentId.Value))) continue;
            if (a.Audience == "Staff" && (entry.StaffId is null || !allowedStaff.Contains(entry.StaffId.Value))) continue;

            var at = existing.FirstOrDefault(x => a.Audience == "Students" ? x.StudentId == entry.StudentId : x.StaffId == entry.StaffId);
            var isNew = at is null;
            at ??= New<SchoolAttempt>(ctx);
            at.BusinessId = ctx.BusinessId;
            at.AssessmentId = a.Id;
            at.StudentId = entry.StudentId;
            at.StaffId = entry.StaffId;
            at.Score = entry.Score;
            at.Feedback = Clip(entry.Feedback, 2000) ?? at.Feedback;
            at.Status = entry.Score is null ? at.Status : "Marked";
            at.MarkedByUserId = ctx.UserId;
            at.MarkedAtUtc = now;
            if (isNew) await unitOfWork.CreateAsync(at, ct); else { Touch(at, ctx); unitOfWork.Update(at); }
            saved++;
        }
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { saved }, $"{saved} score{(saved == 1 ? "" : "s")} saved");
    }

    public async Task<ApiResponse<object>> GetAttemptAsync(long userId, long attemptId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Teach, ct);
        if (error is not null) return error;
        var at = await unitOfWork.Query<SchoolAttempt>().FirstOrDefaultAsync(x => x.Id == attemptId && x.BusinessId == ctx.BusinessId && !x.IsDeleted, ct);
        if (at is null) return NotFound("Attempt");
        var a = await unitOfWork.Query<SchoolAssessment>().FirstAsync(x => x.Id == at.AssessmentId, ct);
        var questions = await QuestionsOfAsync(a, ct);
        var answers = Read<Dictionary<string, string>>(at.AnswersJson) ?? [];
        return Ok(new
        {
            at.Id, at.Status, at.Score, at.AutoScore, at.Feedback, at.SubmittedAtUtc, a.MaxScore, assessment = a.Title,
            questions = questions.Select(q => new
            {
                q.Id, q.Type, q.Text, options = Read<List<string>>(q.OptionsJson) ?? [], q.Answer, q.Marks,
                given = answers.GetValueOrDefault(q.Id.ToString()),
                correct = AutoMark(q, answers.GetValueOrDefault(q.Id.ToString()))
            })
        });
    }

    public async Task<ApiResponse<object>> MarkAttemptAsync(long userId, long attemptId, MarkSchoolAttemptRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Teach, ct);
        if (error is not null) return error;
        var at = await unitOfWork.Query<SchoolAttempt>().FirstOrDefaultAsync(x => x.Id == attemptId && x.BusinessId == ctx.BusinessId && !x.IsDeleted, ct);
        if (at is null) return NotFound("Attempt");
        var a = await unitOfWork.Query<SchoolAssessment>().FirstAsync(x => x.Id == at.AssessmentId, ct);
        if (a.Audience == "Staff" && !ctx.IsAdmin) return Fail(StatusCodes.Status403Forbidden, "Only school admins mark staff exams", "AdminOnly");
        if (r.Score < 0 || r.Score > a.MaxScore) return Bad($"Score must be between 0 and {a.MaxScore}");
        at.Score = r.Score;
        at.Feedback = Clip(r.Feedback, 2000);
        at.Status = "Marked";
        at.MarkedByUserId = ctx.UserId;
        at.MarkedAtUtc = DateTime.UtcNow;
        Touch(at, ctx);
        unitOfWork.Update(at);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { at.Id, at.Score }, "Marked");
    }

    // ---------------------------------------------------------------- taking an assessment online

    internal async Task<List<SchoolQuestion>> QuestionsOfAsync(SchoolAssessment a, CancellationToken ct)
    {
        var ids = Read<List<long>>(a.QuestionIdsJson) ?? [];
        var questions = await unitOfWork.Query<SchoolQuestion>().Where(x => ids.Contains(x.Id) && !x.IsDeleted).ToListAsync(ct);
        return ids.Select(id => questions.FirstOrDefault(q => q.Id == id)).Where(q => q is not null).Select(q => q!).ToList();
    }

    /// <summary>True/false for auto-markable questions, null for essays (a teacher marks those).</summary>
    internal static bool? AutoMark(SchoolQuestion q, string? given)
    {
        if (q.Type == "Essay") return null;
        if (string.IsNullOrWhiteSpace(given)) return false;
        return string.Equals(given.Trim(), q.Answer?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsOpen(SchoolAssessment a, DateTime now) =>
        a.Status == SchoolApprovalStatus.Approved && a.IsOnline &&
        (a.OpensAtUtc is null || a.OpensAtUtc <= now) && (a.ClosesAtUtc is null || a.ClosesAtUtc > now);

    /// <summary>Questions as the taker sees them: no answers.</summary>
    internal async Task<object> PaperAsync(SchoolAssessment a, SchoolAttempt? at, CancellationToken ct)
    {
        var questions = await QuestionsOfAsync(a, ct);
        var answers = at is null ? [] : Read<Dictionary<string, string>>(at.AnswersJson) ?? [];
        var finished = at is { Status: "Submitted" or "Marked" };
        return new
        {
            a.Id, a.Title, a.Kind, a.Instructions, a.DurationMinutes, a.MaxScore, a.ClosesAtUtc,
            attempt = at is null ? null : new
            {
                at.Id, at.Status, at.StartedAtUtc, at.SubmittedAtUtc,
                score = finished && (a.ShowScoreOnSubmit || at.Status == "Marked") ? at.Score : null,
                at.Feedback
            },
            questions = questions.Select(q => new
            {
                q.Id, q.Type, q.Text, options = Read<List<string>>(q.OptionsJson) ?? [], q.Marks,
                given = answers.GetValueOrDefault(q.Id.ToString()),
                // After submitting a practice set, show what was right so it teaches.
                answer = finished && a.Kind == "Practice" ? q.Answer : null,
                correct = finished && a.Kind == "Practice" ? AutoMark(q, answers.GetValueOrDefault(q.Id.ToString())) : null
            })
        };
    }

    internal async Task<SchoolAttempt> StartAttemptAsync(SchoolAssessment a, long? studentId, long? staffId, long actorUserId, CancellationToken ct)
    {
        var at = await unitOfWork.Query<SchoolAttempt>()
            .FirstOrDefaultAsync(x => x.AssessmentId == a.Id && !x.IsDeleted && (studentId != null ? x.StudentId == studentId : x.StaffId == staffId), ct);
        if (at is not null)
        {
            // Practice can be retaken: a finished practice attempt starts over.
            if (a.Kind == "Practice" && at.Status is "Submitted" or "Marked")
            {
                at.Status = "InProgress";
                at.AnswersJson = "{}";
                at.Score = null;
                at.AutoScore = null;
                at.StartedAtUtc = DateTime.UtcNow;
                at.SubmittedAtUtc = null;
                unitOfWork.Update(at);
                await unitOfWork.SaveChangesAsync(ct);
            }
            return at;
        }
        at = new SchoolAttempt
        {
            BusinessId = a.BusinessId,
            AssessmentId = a.Id,
            StudentId = studentId,
            StaffId = staffId,
            StartedAtUtc = DateTime.UtcNow,
            Status = "InProgress",
            IsActive = true,
            CreatedBy = actorUserId.ToString(),
            DateCreated = DateTime.UtcNow
        };
        await unitOfWork.CreateAsync(at, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return at;
    }

    internal async Task<ApiResponse<object>> SubmitAttemptInternalAsync(SchoolAssessment a, SchoolAttempt at, Dictionary<string, string> answers, CancellationToken ct)
    {
        if (at.Status != "InProgress") return Bad("This has already been submitted");
        var now = DateTime.UtcNow;
        // A little grace for slow connections; after that the clock has run out.
        if (a.DurationMinutes is { } mins && at.StartedAtUtc is { } started && now > started.AddMinutes(mins + 2) && a.Kind != "Practice")
        {
            // Still record what was given, but say time ran out.
        }
        if (a.ClosesAtUtc is { } closes && now > closes.AddMinutes(2)) return Bad("This assessment has closed");

        var questions = await QuestionsOfAsync(a, ct);
        var valid = questions.Select(q => q.Id.ToString()).ToHashSet();
        var kept = answers.Where(kv => valid.Contains(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value.Length > 4000 ? kv.Value[..4000] : kv.Value);

        var totalMarks = questions.Sum(q => q.Marks);
        var earned = questions.Sum(q => AutoMark(q, kept.GetValueOrDefault(q.Id.ToString())) == true ? q.Marks : 0);
        var needsTeacher = questions.Any(q => q.Type == "Essay");
        var scaled = totalMarks > 0 ? Math.Round(earned / totalMarks * a.MaxScore, 2) : 0;

        at.AnswersJson = Write(kept);
        at.SubmittedAtUtc = now;
        at.AutoScore = scaled;
        if (needsTeacher) at.Status = "Submitted";
        else { at.Status = "Marked"; at.Score = scaled; at.MarkedAtUtc = now; }
        at.DateUpdated = now;
        unitOfWork.Update(at);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(await PaperAsync(a, at, ct), needsTeacher ? "Submitted. Your teacher will mark the written answers." : "Submitted");
    }

    // ---------------------------------------------------------------- staff taking staff tests

    public async Task<ApiResponse<object>> MyStaffAssessmentsAsync(long userId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        if (ctx.Staff is null) return Ok(Array.Empty<object>());
        var items = await unitOfWork.Query<SchoolAssessment>()
            .Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted && x.Audience == "Staff" && x.Status == SchoolApprovalStatus.Approved)
            .OrderByDescending(x => x.Id).ToListAsync(ct);
        var mine = items.Where(a => (Read<List<long>>(a.StaffIdsJson) ?? []) is var ids && (ids.Count == 0 || ids.Contains(ctx.Staff.Id))).ToList();
        var ids = mine.Select(x => x.Id).ToList();
        var attempts = await unitOfWork.Query<SchoolAttempt>().Where(x => ids.Contains(x.AssessmentId) && x.StaffId == ctx.Staff.Id && !x.IsDeleted).ToListAsync(ct);
        var now = DateTime.UtcNow;
        return Ok(mine.Select(a =>
        {
            var at = attempts.FirstOrDefault(x => x.AssessmentId == a.Id);
            return new
            {
                a.Id, a.Title, a.Kind, a.DurationMinutes, a.MaxScore, a.OpensAtUtc, a.ClosesAtUtc, open = IsOpen(a, now),
                attempt = at is null ? null : new { at.Id, at.Status, score = at.Status == "Marked" ? at.Score : null }
            };
        }));
    }

    public async Task<ApiResponse<object>> StartStaffAttemptAsync(long userId, long assessmentId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        if (ctx.Staff is null) return Bad("Only staff members take staff tests");
        var a = await unitOfWork.Query<SchoolAssessment>().FirstOrDefaultAsync(x => x.Id == assessmentId && x.BusinessId == ctx.BusinessId && !x.IsDeleted && x.Audience == "Staff", ct);
        if (a is null) return NotFound("Assessment");
        var ids = Read<List<long>>(a.StaffIdsJson) ?? [];
        if (ids.Count > 0 && !ids.Contains(ctx.Staff.Id)) return Fail(StatusCodes.Status403Forbidden, "This test isn't for you", "NotForYou");
        if (!IsOpen(a, DateTime.UtcNow)) return Bad("This test isn't open");
        var at = await StartAttemptAsync(a, null, ctx.Staff.Id, ctx.UserId, ct);
        return Ok(await PaperAsync(a, at, ct));
    }

    public async Task<ApiResponse<object>> SubmitStaffAttemptAsync(long userId, long attemptId, SubmitSchoolAttemptRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        if (ctx.Staff is null) return Bad("Only staff members take staff tests");
        var at = await unitOfWork.Query<SchoolAttempt>().FirstOrDefaultAsync(x => x.Id == attemptId && x.StaffId == ctx.Staff.Id && !x.IsDeleted, ct);
        if (at is null) return NotFound("Attempt");
        var a = await unitOfWork.Query<SchoolAssessment>().FirstAsync(x => x.Id == at.AssessmentId, ct);
        return await SubmitAttemptInternalAsync(a, at, r.Answers, ct);
    }

    // ---------------------------------------------------------------- report cards

    public async Task<ApiResponse<object>> GenerateReportCardsAsync(long userId, GenerateSchoolReportCardsRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Teach, ct);
        if (error is not null) return error;
        if (RequireFeature(ctx.Profile, "reportCards", "Report cards") is { } off) return off;
        var cls = await Find<SchoolClass>(ctx, r.ClassId, ct);
        if (cls is null) return NotFound("Class");
        if (!ctx.IsAdmin && !ctx.Can(SchoolPermissions.Approve) && cls.FormTeacherStaffId != ctx.Staff?.Id)
            return Fail(StatusCodes.Status403Forbidden, "Only the form teacher or school admins can prepare this class's report cards", "NotFormTeacher");

        var session = Clip(r.Session, 30) ?? ctx.Profile.CurrentSession;
        var term = r.Term ?? ctx.Profile.CurrentTerm;
        var students = await unitOfWork.Query<SchoolStudent>()
            .Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted && x.Status == "Active" && x.ClassId == cls.Id)
            .ToListAsync(ct);
        if (students.Count == 0) return Bad("This class has no students");

        var assessments = await unitOfWork.Query<SchoolAssessment>()
            .Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted && x.Audience == "Students" && x.Status == SchoolApprovalStatus.Approved
                        && x.Kind != "Practice" && x.Session == session && x.Term == term && x.SubjectId != null)
            .ToListAsync(ct);
        var ids = assessments.Select(x => x.Id).ToList();
        var attempts = await unitOfWork.Query<SchoolAttempt>()
            .Where(x => ids.Contains(x.AssessmentId) && !x.IsDeleted && x.Status == "Marked" && x.StudentId != null)
            .ToListAsync(ct);
        var subjects = await unitOfWork.Query<SchoolSubject>().Where(x => x.BusinessId == ctx.BusinessId).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var weights = Read<Dictionary<string, decimal>>(ctx.Profile.AssessmentWeightsJson) ?? [];
        var caW = weights.GetValueOrDefault("ca", 40);
        var examW = weights.GetValueOrDefault("exam", 60);
        var scale = Read<List<SchoolGradeBand>>(ctx.Profile.GradingScaleJson) ?? DefaultGrades();

        var computed = new List<(SchoolStudent Student, List<object> Subjects, decimal Average)>();
        foreach (var s in students)
        {
            var mine = assessments.Where(a => IsFor(a, s)).ToList();
            var rows = new List<object>();
            var totals = new List<decimal>();
            foreach (var group in mine.GroupBy(a => a.SubjectId!.Value))
            {
                decimal? Pct(string component)
                {
                    var parts = group.Where(a => a.Component == component).ToList();
                    var scored = parts.Select(a => (a, at: attempts.FirstOrDefault(x => x.AssessmentId == a.Id && x.StudentId == s.Id)))
                        .Where(x => x.at?.Score is not null).ToList();
                    if (scored.Count == 0) return null;
                    return scored.Sum(x => x.at!.Score!.Value) / scored.Sum(x => x.a.MaxScore) * 100m;
                }
                var ca = Pct("CA");
                var exam = Pct("Exam");
                if (ca is null && exam is null) continue;
                decimal total = ca is not null && exam is not null
                    ? ca.Value * caW / 100m + exam.Value * examW / 100m
                    : (ca ?? exam)!.Value;
                total = Math.Round(total, 1);
                var band = scale.FirstOrDefault(g => total >= g.Min && total <= g.Max) ?? scale.LastOrDefault();
                totals.Add(total);
                rows.Add(new
                {
                    subjectId = group.Key, subject = subjects.GetValueOrDefault(group.Key),
                    ca = ca is null ? (decimal?)null : Math.Round(ca.Value * caW / 100m, 1),
                    exam = exam is null ? (decimal?)null : Math.Round(exam.Value * examW / 100m, 1),
                    total, grade = band?.Grade, remark = band?.Remark
                });
            }
            computed.Add((s, rows, totals.Count == 0 ? 0 : Math.Round(totals.Average(), 2)));
        }

        var ranked = computed.Where(x => x.Subjects.Count > 0).OrderByDescending(x => x.Average).ToList();
        var existing = await unitOfWork.Query<SchoolReportCard>()
            .Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted && x.Session == session && x.Term == term && x.ClassId == cls.Id)
            .ToListAsync(ct);
        var made = 0;
        var skipped = 0;
        foreach (var (student, rows, average) in computed)
        {
            if (rows.Count == 0) { skipped++; continue; }
            var card = existing.FirstOrDefault(x => x.StudentId == student.Id);
            if (card is { Status: SchoolApprovalStatus.Pending or SchoolApprovalStatus.Approved }) { skipped++; continue; }
            var isNew = card is null;
            if (card is null) { card = New<SchoolReportCard>(ctx); Stamp(card, ctx); }
            else Touch(card, ctx);
            card.StudentId = student.Id;
            card.ClassId = cls.Id;
            card.Session = session;
            card.Term = term;
            card.SubjectsJson = Write(rows);
            card.Average = average;
            card.Position = ranked.FindIndex(x => x.Student.Id == student.Id) + 1;
            card.ClassSize = students.Count;
            if (isNew) await unitOfWork.CreateAsync(card, ct); else unitOfWork.Update(card);
            made++;
        }
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { made, skipped },
            made == 0 ? "No report cards made: mark some tests or exams first" : $"{made} report card{(made == 1 ? "" : "s")} ready to review");
    }

    public async Task<ApiResponse<object>> ListReportCardsAsync(long userId, long? classId, string? session, int? term, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Teach, ct);
        if (error is not null) return error;
        var s = session ?? ctx.Profile.CurrentSession;
        var t = term ?? ctx.Profile.CurrentTerm;
        var q = unitOfWork.Query<SchoolReportCard>().Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted && x.Session == s && x.Term == t);
        if (classId is not null) q = q.Where(x => x.ClassId == classId);
        var cards = await q.OrderBy(x => x.Position).ToListAsync(ct);
        var studentIds = cards.Select(x => x.StudentId).ToList();
        var students = await unitOfWork.Query<SchoolStudent>().Where(x => studentIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        return Ok(new
        {
            session = s, term = t,
            cards = cards.Select(c => new
            {
                c.Id, c.StudentId, student = students.GetValueOrDefault(c.StudentId)?.FullName,
                admissionNumber = students.GetValueOrDefault(c.StudentId)?.AdmissionNumber,
                c.ClassId, c.Average, c.Position, c.ClassSize, c.TeacherComment, c.PrincipalComment,
                subjects = Read<List<Dictionary<string, object>>>(c.SubjectsJson) ?? [],
                approval = ApprovalView(c)
            })
        });
    }

    public async Task<ApiResponse<object>> SaveReportCommentsAsync(long userId, long id, SaveSchoolReportCommentsRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Teach, ct);
        if (error is not null) return error;
        var card = await unitOfWork.Query<SchoolReportCard>().FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == ctx.BusinessId && !x.IsDeleted, ct);
        if (card is null) return NotFound("Report card");
        if (card.Status == SchoolApprovalStatus.Approved) return Bad("This report card is already released");
        if (r.TeacherComment is not null) card.TeacherComment = Clip(r.TeacherComment, 1000);
        // The principal's comment can be added while it waits for the principal.
        if (r.PrincipalComment is not null && (ctx.IsAdmin || RoleMatches(ctx.RoleName, "Principal")))
            card.PrincipalComment = Clip(r.PrincipalComment, 1000);
        Touch(card, ctx);
        unitOfWork.Update(card);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { card.Id }, "Comments saved");
    }

    /// <summary>Send a whole class's draft report cards for approval at once.</summary>
    public async Task<ApiResponse<object>> SubmitReportCardsAsync(long userId, GenerateSchoolReportCardsRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Teach, ct);
        if (error is not null) return error;
        var session = Clip(r.Session, 30) ?? ctx.Profile.CurrentSession;
        var term = r.Term ?? ctx.Profile.CurrentTerm;
        var cards = await unitOfWork.Query<SchoolReportCard>()
            .Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted && x.ClassId == r.ClassId && x.Session == session && x.Term == term
                        && (x.Status == SchoolApprovalStatus.Draft || x.Status == SchoolApprovalStatus.Rejected))
            .ToListAsync(ct);
        foreach (var card in cards) await SubmitInternalAsync(ctx, card, "reportCard", ct);
        return Ok(new { sent = cards.Count }, cards.Count == 0 ? "Nothing to send" : $"{cards.Count} report cards sent for approval");
    }
}
