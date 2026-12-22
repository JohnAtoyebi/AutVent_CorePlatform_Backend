using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static AutVent.CorePlatform.Api.Services.Edu.EduService;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>AutVent's control of Edu: settings, exams and subjects, tutors, the question review queue, courses and users.</summary>
public sealed partial class AdminEduService(IUnitOfWork unitOfWork, EduService edu, IAuditLogService auditLog, IAdminAccessService access)
{
    private async Task<User> AdminAsync(long adminId, CancellationToken ct) =>
        await unitOfWork.Query<User>().FirstAsync(x => x.Id == adminId, ct);

    // ---------------------------------------------------------------- overview and settings

    public async Task<ApiResponse<object>> OverviewAsync(CancellationToken ct)
    {
        await edu.EnsureCatalogueAsync(ct);
        var config = await edu.GetConfigAsync(ct);
        var since = DayStartUtc();
        var profiles = unitOfWork.Query<EduProfile>().Where(x => !x.IsDeleted);
        var tutors = await unitOfWork.Query<EduTutor>().Where(x => !x.IsDeleted).GroupBy(x => x.Status)
            .Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var questions = await unitOfWork.Query<EduQuestion>().Where(x => !x.IsDeleted && x.CourseId == null).GroupBy(x => x.Status)
            .Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var sessions = unitOfWork.Query<EduSession>().Where(x => !x.IsDeleted);
        var paid = unitOfWork.Query<EduPayment>().Where(x => x.Status == "Paid" && !x.IsGrant && !x.IsDeleted);
        var now = DateTime.UtcNow;
        var bySubject = await unitOfWork.Query<EduQuestion>().Where(x => !x.IsDeleted && x.CourseId == null && x.Status == EduQuestionStatus.Approved)
            .GroupBy(x => x.SubjectId).Select(g => new { subjectId = g.Key, n = g.Count() }).ToListAsync(ct);
        var subjectNames = await unitOfWork.Query<EduSubject>().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        // Free trials (see UsersAsync): for students without a paid plan, running or ended.
        var trialOn = config.FreeTrialDays > 0 && config.PaidPlansEnabled;
        var trialCutoff = now.AddDays(-config.FreeTrialDays);
        var trialSwitchedOnBeforeCutoff = config.FreeTrialStartedAt is null || config.FreeTrialStartedAt <= trialCutoff;
        var noPaidPlan = profiles.Where(x => x.IsStudent && (x.PlanCode == null || x.PlanExpiresAtUtc == null));
        var trialsEnded = trialOn && trialSwitchedOnBeforeCutoff ? await noPaidPlan.CountAsync(x => x.DateCreated <= trialCutoff, ct) : 0;
        var onTrial = trialOn ? await noPaidPlan.CountAsync(ct) - trialsEnded : 0;
        return Ok(new
        {
            config,
            stats = new
            {
                students = await profiles.CountAsync(x => x.IsStudent, ct),
                parents = await profiles.CountAsync(x => x.IsParent, ct),
                suspended = await profiles.CountAsync(x => x.IsSuspended, ct),
                paidStudents = await profiles.CountAsync(x => x.PlanCode != null && x.PlanExpiresAtUtc > now, ct),
                expiredPlans = await profiles.CountAsync(x => x.PlanCode != null && x.PlanExpiresAtUtc != null && x.PlanExpiresAtUtc <= now, ct),
                onTrial, trialsEnded,
                tutors = new
                {
                    applied = tutors.GetValueOrDefault(EduTutorStatus.Applied), approved = tutors.GetValueOrDefault(EduTutorStatus.Approved),
                    rejected = tutors.GetValueOrDefault(EduTutorStatus.Rejected), suspended = tutors.GetValueOrDefault(EduTutorStatus.Suspended),
                },
                questions = new
                {
                    approved = questions.GetValueOrDefault(EduQuestionStatus.Approved), pending = questions.GetValueOrDefault(EduQuestionStatus.Pending),
                    rejected = questions.GetValueOrDefault(EduQuestionStatus.Rejected),
                    asked = await OpenAsks.CountAsync(x => unitOfWork.Query<EduQuestion>().Any(q => q.Id == x.QuestionId), ct),
                    reported = await unitOfWork.Query<EduQuestionReport>().Where(x => !x.IsDeleted && x.ResolvedAtUtc == null && x.Reason != EduReportReason.AskWhy)
                        .Where(x => unitOfWork.Query<EduQuestion>().Any(q => q.Id == x.QuestionId && !q.IsDeleted))
                        .Select(x => x.QuestionId).Distinct().CountAsync(ct),
                },
                courseQuestions = await unitOfWork.Query<EduQuestion>().CountAsync(x => !x.IsDeleted && x.CourseId != null, ct),
                sittings = await sessions.CountAsync(ct),
                sittingsToday = await sessions.CountAsync(x => x.StartedAtUtc >= since, ct),
                mocksToday = await sessions.CountAsync(x => x.StartedAtUtc >= since && x.Mode == "Mock", ct),
                questionsAnswered = await sessions.Where(x => x.Status == "Submitted").SumAsync(x => x.QuestionCount, ct),
                courses = await unitOfWork.Query<EduCourse>().CountAsync(x => !x.IsDeleted, ct),
                enrolments = await unitOfWork.Query<EduEnrollment>().CountAsync(x => !x.IsDeleted, ct),
                certificates = await unitOfWork.Query<EduCertificate>().CountAsync(x => !x.IsDeleted && x.RevokedAtUtc == null, ct),
                revenue = await paid.SumAsync(x => x.Amount, ct),
                payments = await paid.CountAsync(ct),
            },
            bankBySubject = bySubject.OrderByDescending(x => x.n)
                .Select(x => new { x.subjectId, name = subjectNames.GetValueOrDefault(x.subjectId), questions = x.n }).ToList(),
        });
    }

    public async Task<ApiResponse<object>> SaveConfigAsync(long adminId, EduConfig config, CancellationToken ct)
    {
        var admin = await AdminAsync(adminId, ct);
        var phone = config.SupportPhone?.Trim();
        if (!string.IsNullOrEmpty(phone) && !System.Text.RegularExpressions.Regex.IsMatch(phone, @"^\+?[0-9][0-9 ()\-]{5,22}[0-9]\z"))
            return Bad("Enter a phone number like +234 802 148 4456, or leave it blank to hide it");
        var email = config.SupportEmail?.Trim();
        if (!string.IsNullOrEmpty(email) && (email.Length > 150 || !System.Text.RegularExpressions.Regex.IsMatch(email, @"^[A-Za-z0-9._+\-]+@[A-Za-z0-9\-]+(\.[A-Za-z0-9\-]+)+\z")))
            return Bad("Enter an email address like edu@autvent.com, or leave it blank to hide it");
        // WhatsApp opens a chat only with the full international number, so a local one (0802…) is refused.
        var whatsApp = config.WhatsAppNumber?.Trim();
        if (string.IsNullOrEmpty(whatsApp) ? config.WhatsAppEnabled : !System.Text.RegularExpressions.Regex.IsMatch(whatsApp, @"^\+[1-9][0-9 ()\-]{6,20}[0-9]\z"))
            return Bad("Enter the WhatsApp number with its country code, like +234 802 148 4456");
        var group = config.WhatsAppGroupLink?.Trim();
        if (!string.IsNullOrEmpty(group) && !System.Text.RegularExpressions.Regex.IsMatch(group, @"^https://(chat\.whatsapp\.com/[A-Za-z0-9]{10,40}|(www\.)?whatsapp\.com/channel/[A-Za-z0-9]{10,60})\z"))
            return Bad("Enter a WhatsApp group link (https://chat.whatsapp.com/…) or channel link (https://whatsapp.com/channel/…), or leave it blank to hide it");
        var saved = await edu.SaveConfigAsync(config, admin.FullName, ct);
        return Ok(saved, "Edu settings saved");
    }

    // ---------------------------------------------------------------- catalogue

    public async Task<ApiResponse<object>> CatalogueAsync(CancellationToken ct)
    {
        await edu.EnsureCatalogueAsync(ct);
        var (exams, subjects) = await edu.CatalogueDataAsync(true, ct);
        return Ok(new { exams, subjects });
    }

    public async Task<ApiResponse<object>> SaveExamAsync(long adminId, long? id, SaveEduExamRequest r, CancellationToken ct)
    {
        var code = Clip(r.Code, 20)?.ToUpperInvariant();
        var name = Clip(r.Name, 120);
        if (code is null || name is null) return Bad("Give the exam a code and a name");
        if (await unitOfWork.Query<EduExam>().AnyAsync(x => x.Code == code && x.Id != (id ?? 0) && !x.IsDeleted, ct)) return Bad("Another exam uses that code");
        EduExam? exam;
        if (id is { } eid)
        {
            exam = await unitOfWork.Query<EduExam>().FirstOrDefaultAsync(x => x.Id == eid && !x.IsDeleted, ct);
            if (exam is null) return NotFound("Exam");
        }
        else exam = new EduExam { CreatedBy = adminId.ToString(), DateCreated = DateTime.UtcNow };
        exam.Code = code;
        exam.Name = name;
        exam.Description = Clip(r.Description, 1000);
        exam.CombinedDurationMinutes = Math.Clamp(r.CombinedDurationMinutes, 0, 600);
        exam.MaxSubjectsPerMock = Math.Clamp(r.MaxSubjectsPerMock, 1, 10);
        exam.SortOrder = r.SortOrder;
        exam.IsActive = r.IsActive;
        exam.DateUpdated = DateTime.UtcNow;
        if (exam.Id == 0) await unitOfWork.CreateAsync(exam, ct); else unitOfWork.Update(exam);
        await unitOfWork.SaveChangesAsync(ct);

        if (r.Subjects is not null)
        {
            var valid = await unitOfWork.Query<EduSubject>().Where(x => !x.IsDeleted).Select(x => x.Id).ToListAsync(ct);
            var wanted = r.Subjects.Where(s => valid.Contains(s.SubjectId)).GroupBy(s => s.SubjectId).Select(g => g.First()).ToList();
            var current = await unitOfWork.Query<EduExamSubject>().Where(x => x.ExamId == exam.Id && !x.IsDeleted).ToListAsync(ct);
            foreach (var old in current.Where(c => wanted.All(w => w.SubjectId != c.SubjectId)))
            {
                old.IsDeleted = true;
                old.DateDeleted = DateTime.UtcNow;
                unitOfWork.Update(old);
            }
            foreach (var w in wanted)
            {
                var link = current.FirstOrDefault(c => c.SubjectId == w.SubjectId);
                var isNew = link is null;
                link ??= new EduExamSubject { ExamId = exam.Id, SubjectId = w.SubjectId, IsActive = true, CreatedBy = adminId.ToString(), DateCreated = DateTime.UtcNow };
                link.QuestionCount = Math.Clamp(w.QuestionCount, 1, 200);
                link.DurationMinutes = Math.Clamp(w.DurationMinutes, 1, 600);
                link.IsCompulsory = w.IsCompulsory;
                link.DateUpdated = DateTime.UtcNow;
                if (isNew) await unitOfWork.CreateAsync(link, ct); else unitOfWork.Update(link);
            }
            await unitOfWork.SaveChangesAsync(ct);
        }
        return Ok(new { exam.Id }, "Exam saved");
    }

    public async Task<ApiResponse<object>> SaveSubjectAsync(long adminId, long? id, SaveEduSubjectRequest r, CancellationToken ct)
    {
        var name = Clip(r.Name, 120);
        if (name is null) return Bad("Give the subject a name");
        if (await unitOfWork.Query<EduSubject>().AnyAsync(x => x.Name.ToLower() == name.ToLower() && x.Id != (id ?? 0) && !x.IsDeleted, ct))
            return Bad("That subject already exists");
        EduSubject? subject;
        if (id is { } sid)
        {
            subject = await unitOfWork.Query<EduSubject>().FirstOrDefaultAsync(x => x.Id == sid && !x.IsDeleted, ct);
            if (subject is null) return NotFound("Subject");
        }
        else subject = new EduSubject { CreatedBy = adminId.ToString(), DateCreated = DateTime.UtcNow };
        subject.Name = name;
        subject.Code = Clip(r.Code, 20)?.ToUpperInvariant();
        subject.SortOrder = r.SortOrder;
        subject.IsActive = r.IsActive;
        subject.DateUpdated = DateTime.UtcNow;
        if (subject.Id == 0) await unitOfWork.CreateAsync(subject, ct); else unitOfWork.Update(subject);
        await unitOfWork.SaveChangesAsync(ct);

        foreach (var topicName in (r.AddTopics ?? []).Select(t => Clip(t, 160)).Where(t => t != null).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (await unitOfWork.Query<EduTopic>().AnyAsync(x => x.SubjectId == subject.Id && !x.IsDeleted && x.Name.ToLower() == topicName!.ToLower(), ct)) continue;
            await unitOfWork.CreateAsync(new EduTopic { SubjectId = subject.Id, Name = topicName!, IsActive = true, CreatedBy = adminId.ToString(), DateCreated = DateTime.UtcNow }, ct);
        }
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { subject.Id }, "Subject saved");
    }

    public async Task<ApiResponse<object>> DeleteTopicAsync(long id, CancellationToken ct)
    {
        var topic = await unitOfWork.Query<EduTopic>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
        if (topic is null) return NotFound("Topic");
        topic.IsDeleted = true;
        topic.DateDeleted = DateTime.UtcNow;
        unitOfWork.Update(topic);
        // Questions keep working without a topic.
        var questions = await unitOfWork.Query<EduQuestion>().Where(x => x.TopicId == id).ToListAsync(ct);
        foreach (var q in questions) { q.TopicId = null; unitOfWork.Update(q); }
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { removed = true }, "Topic removed");
    }

    /// <summary>Page from 1; size up to 300. No size given means 300, what these lists always returned.</summary>
    internal static (int Page, int Size) Paging(int page, int pageSize) =>
        (Math.Clamp(page, 1, 1_000_000), pageSize <= 0 ? 300 : Math.Min(pageSize, 300));

    // ---------------------------------------------------------------- tutors

    public async Task<ApiResponse<object>> TutorsAsync(string? status, string? search, string? country, CancellationToken ct) =>
        await TutorsAsync(status, search, country, 1, 0, ct);

    public async Task<ApiResponse<object>> TutorsAsync(string? status, string? search, string? country, int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Paging(page, pageSize);
        var q = unitOfWork.Query<EduTutor>().Where(x => !x.IsDeleted);
        var countries = await q.GroupBy(x => x.Country).Select(g => new { code = g.Key, count = g.Count() }).OrderByDescending(x => x.count).ToListAsync(ct);
        if (EduService.CountryCode(country) is { } cc) q = q.Where(x => x.Country == cc);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        // A search made only of phone characters also looks at phone numbers, however it's typed (0803…, +234 803…).
        var phone = search is not null && search.All(c => char.IsDigit(c) || " +-()".Contains(c)) ? string.Concat(search.Where(char.IsDigit)).TrimStart('0') : "";
        if (phone.StartsWith("234")) phone = phone[3..].TrimStart('0');
        var byPhone = phone.Length >= 4;
        var matching = q.Join(unitOfWork.Query<User>(), t => t.UserId, u => u.Id, (t, u) => new { t, u.EmailAddress, u.FullName, u.PhoneNumber })
            .Where(x => string.IsNullOrWhiteSpace(search) || x.t.DisplayName.ToLower().Contains(search.ToLower()) || x.EmailAddress.ToLower().Contains(search.ToLower())
                || (byPhone && x.PhoneNumber.Contains(phone)));
        var total = await matching.CountAsync(ct);
        var rows = await matching.OrderBy(x => x.t.Status == EduTutorStatus.Applied ? 0 : 1).ThenByDescending(x => x.t.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var ids = rows.Select(x => x.t.UserId).ToList();
        var questions = await unitOfWork.Query<EduQuestion>().Where(x => ids.Contains(x.AuthorUserId) && x.AuthorKind == "Tutor" && !x.IsDeleted)
            .GroupBy(x => x.AuthorUserId).Select(g => new { g.Key, n = g.Count(), pending = g.Count(x => x.Status == EduQuestionStatus.Pending) })
            .ToDictionaryAsync(x => x.Key, ct);
        var courses = await unitOfWork.Query<EduCourse>().Where(x => ids.Contains(x.TutorUserId) && !x.IsDeleted)
            .GroupBy(x => x.TutorUserId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var subjectNames = await unitOfWork.Query<EduSubject>().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        return Ok(new
        {
            countries,
            total, page, pageSize,
            tutors = rows.Select(x => new
            {
                x.t.Id, x.t.UserId, x.t.DisplayName, accountName = x.FullName, email = x.EmailAddress, phone = string.IsNullOrWhiteSpace(x.PhoneNumber) ? null : x.PhoneNumber, x.t.Bio, x.t.Qualifications, x.t.Status, x.t.Country,
                x.t.ReviewNote, x.t.ApprovedAtUtc, applied = x.t.DateCreated,
                subjects = (Read<List<long>>(x.t.SubjectIdsJson) ?? []).Select(id => subjectNames.GetValueOrDefault(id)).Where(n => n != null).ToList(),
                questions = questions.TryGetValue(x.t.UserId, out var qn) ? qn.n : 0,
                pendingQuestions = questions.TryGetValue(x.t.UserId, out var qp) ? qp.pending : 0,
                courses = courses.GetValueOrDefault(x.t.UserId),
            }).ToList(),
        });
    }

    public async Task<ApiResponse<object>> DecideTutorAsync(long id, EduDecisionRequest r, CancellationToken ct)
    {
        var t = await unitOfWork.Query<EduTutor>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
        if (t is null) return NotFound("Tutor");
        var decision = (r.Decision ?? "").Trim().ToLowerInvariant();
        switch (decision)
        {
            case "approve":
            case "reinstate":
                t.Status = EduTutorStatus.Approved;
                t.ApprovedAtUtc ??= DateTime.UtcNow;
                break;
            case "reject":
                t.Status = EduTutorStatus.Rejected;
                break;
            case "suspend":
                t.Status = EduTutorStatus.Suspended;
                break;
            default:
                return Bad("Choose approve, reject, suspend or reinstate");
        }
        var before = (await unitOfWork.Query<EduTutor>().AsNoTracking().Where(x => x.Id == id).Select(x => x.Status).FirstAsync(ct));
        t.ReviewNote = Clip(r.Note, 1000);
        t.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(t);
        await unitOfWork.SaveChangesAsync(ct);
        // Only when the answer changes: approving twice, or reinstating a suspended tutor, sends nothing new.
        if (before == EduTutorStatus.Applied && t.Status != before) await edu.QueueTutorDecisionAsync(t, ct);
        return Ok(new { t.Status }, $"{t.DisplayName} is now {t.Status.ToLowerInvariant()}");
    }

    // ---------------------------------------------------------------- questions

    public async Task<ApiResponse<object>> QuestionsAsync(string? status, long? subjectId, long? courseId, string? search, bool includeCourse, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Clamp(page, 1, 1_000_000);
        pageSize = pageSize <= 0 ? 300 : Math.Min(pageSize, 300); // 300 is what callers that send no page always got
        var q = unitOfWork.Query<EduQuestion>().Where(x => !x.IsDeleted);
        var open = unitOfWork.Query<EduQuestionReport>().Where(x => !x.IsDeleted && x.ResolvedAtUtc == null && x.Reason != EduReportReason.AskWhy);
        if (status == "Reported")
        {
            // Students can report a course question too, so these show whether or not course questions are included.
            q = q.Where(x => open.Any(o => o.QuestionId == x.Id));
            status = null;
        }
        else if (!includeCourse && courseId is null) q = q.Where(x => x.CourseId == null);
        var (rows, ids, total) = await edu.ListQuestionsAsync(q, status, subjectId, courseId, search, (page - 1) * pageSize, pageSize, ct);
        var reports = await open.Where(x => ids.Contains(x.QuestionId)).OrderByDescending(x => x.Id)
            .Select(x => new
            {
                x.Id, x.QuestionId, x.UserId, x.UserName, x.Reason, x.Note, x.DateCreated,
                repliedAt = unitOfWork.Query<EduMessage>().Where(m => m.ReportId == x.Id && !m.IsDeleted).Max(m => (DateTime?)m.DateCreated),
            }).Take(500).ToListAsync(ct);
        return Ok(new { questions = rows, total, page, pageSize, reports });
    }

    public async Task<ApiResponse<object>> SaveQuestionAsync(long adminId, long? id, SaveEduQuestionRequest r, CancellationToken ct)
    {
        var admin = await AdminAsync(adminId, ct);
        EduQuestion? existing = null;
        if (id is { } qid)
        {
            existing = await unitOfWork.Query<EduQuestion>().FirstOrDefaultAsync(x => x.Id == qid && !x.IsDeleted, ct);
            if (existing is null) return NotFound("Question");
        }
        // AutVent's own questions are for the open bank; an edit keeps a tutor's course question in its course.
        var (question, error) = await edu.BuildQuestionAsync(existing, new SaveEduQuestionRequest
        {
            SubjectId = r.SubjectId, TopicId = r.TopicId, TopicName = r.TopicName, ExamIds = r.ExamIds, Text = r.Text, Options = r.Options,
            Kind = r.Kind, Accepted = r.Accepted, MatchCase = r.MatchCase,
            AnswerIndex = r.AnswerIndex, Explanation = r.Explanation, ImageUrl = r.ImageUrl, Difficulty = r.Difficulty, Year = r.Year, CourseId = existing?.CourseId,
        }, admin, "Admin", ct);
        if (error is not null) return Bad(error);
        if (existing is null)
        {
            question!.Status = EduQuestionStatus.Approved;
            question.ReviewedByName = admin.FullName;
            question.ReviewedAtUtc = DateTime.UtcNow;
            await unitOfWork.CreateAsync(question, ct);
        }
        else unitOfWork.Update(question!);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { question!.Id }, "Question saved");
    }

    public Task<ApiResponse<object>> UploadImageAsync(UploadEduImageRequest r, CancellationToken ct) => edu.UploadImageAsync(r, ct);

    public async Task<ApiResponse<object>> BulkAsync(long adminId, BulkEduQuestionsRequest r, CancellationToken ct)
    {
        var admin = await AdminAsync(adminId, ct);
        return await edu.BulkAsync(new BulkEduQuestionsRequest { Rows = r.Rows }, admin, "Admin", EduQuestionStatus.Approved, ct);
    }

    public async Task<ApiResponse<object>> DecideQuestionsAsync(long adminId, EduBulkDecisionRequest r, CancellationToken ct)
    {
        var decision = (r.Decision ?? "").Trim().ToLowerInvariant();
        if (decision is not ("approve" or "reject" or "delete" or "resolve")) return Bad("Choose approve, reject, delete or resolve");
        if (decision == "reject" && string.IsNullOrWhiteSpace(r.Note)) return Bad("Say why, so the tutor can fix it");
        var ids = r.Ids.Distinct().Take(500).ToList();
        var questions = await unitOfWork.Query<EduQuestion>().Where(x => ids.Contains(x.Id) && !x.IsDeleted).ToListAsync(ct);
        if (questions.Count == 0) return NotFound("Questions");
        var admin = await AdminAsync(adminId, ct);
        var now = DateTime.UtcNow;
        // Deleting or sending back a question deals with what students reported about it. "Ask why" still needs its answer.
        if (decision is "resolve" or "delete" or "reject")
        {
            var reports = await unitOfWork.Query<EduQuestionReport>().Where(x => ids.Contains(x.QuestionId) && x.Reason != EduReportReason.AskWhy && x.ResolvedAtUtc == null && !x.IsDeleted).ToListAsync(ct);
            foreach (var report in reports)
            {
                report.ResolvedAtUtc = now;
                report.ResolvedByName = Clip(admin.FullName, 200);
                report.DateUpdated = now;
                unitOfWork.Update(report);
            }
        }
        foreach (var q in decision == "resolve" ? [] : questions)
        {
            if (decision == "delete")
            {
                q.IsDeleted = true;
                q.IsActive = false;
                q.DateDeleted = now;
            }
            else
            {
                q.Status = decision == "approve" ? EduQuestionStatus.Approved : EduQuestionStatus.Rejected;
                q.ReviewNote = Clip(r.Note, 1000);
                q.ReviewedByName = admin.FullName;
                q.ReviewedAtUtc = now;
            }
            q.DateUpdated = now;
            unitOfWork.Update(q);
        }
        await unitOfWork.SaveChangesAsync(ct);
        var verb = decision switch { "approve" => "approved", "reject" => "rejected", "resolve" => "marked as checked", _ => "deleted" };
        return Ok(new { count = questions.Count }, $"{questions.Count} question{(questions.Count == 1 ? "" : "s")} {verb}");
    }

    // ---------------------------------------------------------------- courses

    public async Task<ApiResponse<object>> CoursesAsync(string? search, CancellationToken ct) => await CoursesAsync(search, 1, 0, ct);

    public async Task<ApiResponse<object>> CoursesAsync(string? search, int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Paging(page, pageSize);
        var q = unitOfWork.Query<EduCourse>().Where(x => !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(x => x.Title.ToLower().Contains(search.Trim().ToLower()) || x.JoinCode == search.Trim().ToUpper());
        var total = await q.CountAsync(ct);
        var courses = await q.OrderByDescending(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return Ok(new { courses = await edu.CourseRowsAsync(courses, ct), total, page, pageSize });
    }

    public async Task<ApiResponse<object>> CourseAsync(long id, CancellationToken ct)
    {
        var course = await unitOfWork.Query<EduCourse>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
        if (course is null) return NotFound("Course");
        string? setUpBy = null;
        if (long.TryParse(course.CreatedBy, out var by) && by != course.TutorUserId)
            setUpBy = await unitOfWork.Query<User>().Where(x => x.Id == by).Select(x => x.FullName).FirstOrDefaultAsync(ct);
        return Ok(await edu.CourseDetailAsync(course, ct, setUpBy));
    }

    /// <summary>What a course may have right now, for the admin's course form.</summary>
    public async Task<ApiResponse<object>> CourseRulesAsync(CancellationToken ct)
    {
        var config = await edu.GetConfigAsync(ct);
        return Ok(new
        {
            canCreate = config.Features.Courses && config.Tutors.CanCreateCourses,
            certificatesAllowed = config.Features.Certificates && config.Tutors.CanIssueCertificates,
            config.Tutors.MaxCoursesPerTutor,
            fees = (await edu.GetEarningsSettingsAsync(ct)).CourseFees,
        });
    }

    /// <summary>Sets up a course for an approved tutor. It's theirs from the start; they're emailed the join code.</summary>
    public async Task<ApiResponse<object>> CreateCourseAsync(long adminId, CreateEduCourseForTutorRequest r, CancellationToken ct)
    {
        var tutor = await edu.CtxAsync(r.TutorUserId, ct);
        if (tutor?.Tutor is null) return Bad("Pick a tutor");
        if (!tutor.TutorApproved) return Fail(StatusCodes.Status409Conflict, $"{tutor.Tutor.DisplayName} isn't an approved tutor, so they can't run a course", "TutorNotApproved");
        if (tutor.Profile?.IsSuspended == true) return Fail(StatusCodes.Status409Conflict, $"{tutor.Tutor.DisplayName} is suspended from AutVent Edu", "EduSuspended");
        if (!tutor.Config.Features.Courses || !tutor.Config.Tutors.CanCreateCourses)
            return Fail(StatusCodes.Status403Forbidden, "Courses are switched off. Turn them on in Overview & settings first.", "FeatureOff");
        var (course, error) = await edu.SaveCourseAsync(tutor.Config, r.TutorUserId, null, r, adminId, ct);
        if (error is not null) return error;
        await auditLog.LogAsync(adminId, AuditAction.EduCourseCreated, "EduCourse", $"Set up the Edu course \"{course!.Title}\" for {tutor.Tutor.DisplayName}",
            entityId: course.Id, newValues: CourseValues(course), cancellationToken: ct);
        var emailed = await edu.QueueCourseSetUpAsync(course, ct);
        return Ok(new { course.Id, course.JoinCode, emailed }, $"Course created for {tutor.Tutor.DisplayName}");
    }

    public async Task<ApiResponse<object>> EditCourseAsync(long adminId, long id, SaveEduCourseRequest r, CancellationToken ct)
    {
        var before = await unitOfWork.Query<EduCourse>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
        if (before is null) return NotFound("Course");
        var (course, error) = await edu.SaveCourseAsync(await edu.GetConfigAsync(ct), before.TutorUserId, id, r, adminId, ct);
        if (error is not null) return error;
        await auditLog.LogAsync(adminId, AuditAction.EduCourseUpdated, "EduCourse", $"Changed the Edu course \"{course!.Title}\"",
            entityId: course.Id, oldValues: CourseValues(before), newValues: CourseValues(course), cancellationToken: ct);
        return Ok(new { course.Id, course.JoinCode }, "Course saved");
    }

    public async Task<ApiResponse<object>> SaveCourseSetAsync(long adminId, long courseId, long? setId, SaveEduPracticeSetRequest r, CancellationToken ct)
    {
        var course = await unitOfWork.Query<EduCourse>().FirstOrDefaultAsync(x => x.Id == courseId && !x.IsDeleted, ct);
        if (course is null) return NotFound("Course");
        var saved = await edu.SaveSetAsync(course, setId, r, adminId, ct);
        if (saved.StatusCode != StatusCodes.Status200OK) return saved;
        await auditLog.LogAsync(adminId, AuditAction.EduCourseUpdated, "EduCourse",
            $"{(setId is null ? "Added" : "Changed")} the practice set \"{Clip(r.Title, 200)}\" in the Edu course \"{course.Title}\"", entityId: course.Id, cancellationToken: ct);
        return saved;
    }

    /// <summary>
    /// Adds a sheet of questions to a tutor's course. They become the tutor's own course questions, so the tutor can
    /// see, change and reuse them; only this course's students get them.
    /// </summary>
    public async Task<ApiResponse<object>> BulkCourseQuestionsAsync(long adminId, long courseId, BulkEduQuestionsRequest r, CancellationToken ct)
    {
        var course = await unitOfWork.Query<EduCourse>().FirstOrDefaultAsync(x => x.Id == courseId && !x.IsDeleted, ct);
        if (course is null) return NotFound("Course");
        var tutor = await unitOfWork.Query<User>().FirstOrDefaultAsync(x => x.Id == course.TutorUserId && !x.IsDeleted, ct);
        if (tutor is null) return Fail(StatusCodes.Status409Conflict, "This course's tutor no longer has an account", "NoTutor");
        var before = await unitOfWork.Query<EduQuestion>().CountAsync(x => x.CourseId == courseId, ct);
        var saved = await edu.BulkAsync(new BulkEduQuestionsRequest { CourseId = courseId, Rows = r.Rows }, tutor, "Tutor", EduQuestionStatus.Approved, ct, course, adminId);
        var added = await unitOfWork.Query<EduQuestion>().CountAsync(x => x.CourseId == courseId, ct) - before;
        if (added > 0)
            await auditLog.LogAsync(adminId, AuditAction.EduCourseUpdated, "EduCourse", $"Uploaded {added} question{(added == 1 ? "" : "s")} to the Edu course \"{course.Title}\"",
                entityId: course.Id, cancellationToken: ct);
        return saved;
    }

    /// <summary>
    /// Live questions a practice set in this course can use: the open bank for its subject, and the course's own.
    /// With a set, also the questions already picked for it, in order. Newest first.
    /// </summary>
    /// <param name="courseOnly">Only the course's own questions.</param>
    public async Task<ApiResponse<object>> SetQuestionsAsync(long courseId, long? setId, string? search, bool courseOnly, int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Paging(page, pageSize);
        var course = await unitOfWork.Query<EduCourse>().FirstOrDefaultAsync(x => x.Id == courseId && !x.IsDeleted, ct);
        if (course is null) return NotFound("Course");
        var usable = unitOfWork.Query<EduQuestion>().Where(x => !x.IsDeleted && x.Status == EduQuestionStatus.Approved);
        var (rows, _, total) = await edu.ListQuestionsAsync(
            usable.Where(x => x.CourseId == courseId || (!courseOnly && x.CourseId == null && x.SubjectId == course.SubjectId)), null, null, null, search, (page - 1) * pageSize, pageSize, ct);
        List<object> picked = [];
        if (setId is { } sid)
        {
            var json = await unitOfWork.Query<EduPracticeSet>().Where(x => x.Id == sid && x.CourseId == courseId && !x.IsDeleted).Select(x => x.QuestionIdsJson).FirstOrDefaultAsync(ct);
            var ids = Read<List<long>>(json) ?? [];
            // A question deleted or turned down since it was picked can't be saved again, so it's left out.
            var found = await edu.ListQuestionsAsync(usable.Where(x => ids.Contains(x.Id) && (x.CourseId == null || x.CourseId == courseId)), null, null, null, null, 0, ids.Count, ct);
            picked = found.Ids.Zip(found.Rows).OrderBy(x => ids.IndexOf(x.First)).Select(x => x.Second).ToList();
        }
        return Ok(new { questions = rows, total, page, pageSize, picked });
    }

    private static string CourseValues(EduCourse c) =>
        Write(new { c.Title, c.SubjectId, c.ExamId, c.IsListed, c.CertificatesEnabled, c.PassMark, c.PriceNaira });

    public async Task<ApiResponse<object>> SuspendCourseAsync(long id, SuspendEduRequest r, CancellationToken ct)
    {
        var course = await unitOfWork.Query<EduCourse>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
        if (course is null) return NotFound("Course");
        course.IsSuspended = r.Suspended;
        course.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(course);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { course.IsSuspended }, r.Suspended ? "Course suspended" : "Course restored");
    }

    // ---------------------------------------------------------------- users and payments

    public async Task<ApiResponse<object>> UsersAsync(string? search, string? country, CancellationToken ct) => await UsersAsync(search, country, 1, 0, ct);

    /// <param name="plan">
    /// active (paid plan running), trial (student with no paid plan, free trial still running), expired (a paid plan that
    /// ran out, or a student's free trial that ended), none (no paid plan); anything else shows everyone.
    /// </param>
    public async Task<ApiResponse<object>> UsersAsync(string? search, string? country, int page, int pageSize, CancellationToken ct, string? plan = null)
    {
        (page, pageSize) = Paging(page, pageSize);
        var now = DateTime.UtcNow;
        var profiles = unitOfWork.Query<EduProfile>().Where(x => !x.IsDeleted);
        var countries = await profiles.GroupBy(x => x.Country).Select(g => new { code = g.Key, count = g.Count() }).OrderByDescending(x => x.count).ToListAsync(ct);
        if (EduService.CountryCode(country) is { } cc) profiles = profiles.Where(x => x.Country == cc);
        var q = profiles
            .Join(unitOfWork.Query<User>(), p => p.UserId, u => u.Id, (p, u) => new { p, u.EmailAddress, u.FullName, u.PhoneNumber });

        // The free trial (EduService.FreeTrialEndsAt): runs FreeTrialDays from joining, or from when it was switched on
        // if later, and only while paid plans are on. It has ended for anyone whose start is on or before the cutoff.
        var config = await edu.GetConfigAsync(ct);
        var trialOn = config.FreeTrialDays > 0 && config.PaidPlansEnabled;
        var trialCutoff = now.AddDays(-config.FreeTrialDays);
        var trialSwitchedOnBeforeCutoff = config.FreeTrialStartedAt is null || config.FreeTrialStartedAt <= trialCutoff;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(x => x.FullName.ToLower().Contains(s) || x.EmailAddress.ToLower().Contains(s)
                || (x.PhoneNumber != null && x.PhoneNumber.Contains(s)));
        }
        // An expired plan keeps its code and end date; removing a plan clears both.
        switch (plan?.Trim().ToLowerInvariant())
        {
            case "active": q = q.Where(x => x.p.PlanCode != null && x.p.PlanExpiresAtUtc > now); break;
            case "expired":
                q = q.Where(x => (x.p.PlanCode != null && x.p.PlanExpiresAtUtc != null && x.p.PlanExpiresAtUtc <= now)
                    || (trialOn && x.p.IsStudent && (x.p.PlanCode == null || x.p.PlanExpiresAtUtc == null)
                        && trialSwitchedOnBeforeCutoff && x.p.DateCreated <= trialCutoff));
                break;
            case "trial":
                q = trialOn
                    ? q.Where(x => x.p.IsStudent && (x.p.PlanCode == null || x.p.PlanExpiresAtUtc == null)
                        && !(trialSwitchedOnBeforeCutoff && x.p.DateCreated <= trialCutoff))
                    : q.Where(x => false);
                break;
            case "none": q = q.Where(x => x.p.PlanCode == null || x.p.PlanExpiresAtUtc == null); break;
        }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(x => x.p.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var ids = rows.Select(x => x.p.UserId).ToList();
        var sittings = await unitOfWork.Query<EduSession>().Where(x => ids.Contains(x.UserId) && !x.IsDeleted && x.Status == "Submitted")
            .GroupBy(x => x.UserId).Select(g => new { g.Key, n = g.Count(), score = g.Sum(x => x.Score), total = g.Sum(x => x.QuestionCount), last = g.Max(x => x.SubmittedAtUtc) })
            .ToDictionaryAsync(x => x.Key, ct);
        var tutors = await unitOfWork.Query<EduTutor>().Where(x => ids.Contains(x.UserId) && !x.IsDeleted).ToDictionaryAsync(x => x.UserId, x => x.Status, ct);
        var children = (await unitOfWork.Query<EduParentLink>().Where(x => ids.Contains(x.ParentUserId) && !x.IsDeleted)
                .Join(unitOfWork.Query<User>(), l => l.StudentUserId, u => u.Id, (l, u) => new { l.ParentUserId, userId = u.Id, name = u.FullName })
                .OrderBy(x => x.name).ToListAsync(ct))
            .ToLookup(x => x.ParentUserId, x => new { x.userId, x.name });
        return Ok(new
        {
            countries,
            total, page, pageSize,
            users = rows.Select(x =>
            {
                sittings.TryGetValue(x.p.UserId, out var st);
                // Only for a student with no paid plan, running or run out: their access is the free trial's.
                // Parents don't practise, so the trial means nothing for them.
                var trialEnds = trialOn && x.p.IsStudent && (x.p.PlanCode == null || x.p.PlanExpiresAtUtc == null) ? EduService.FreeTrialEndsAt(config, x.p) : null;
                return new
                {
                    x.p.UserId, name = x.FullName, email = x.EmailAddress,
                    phone = string.IsNullOrWhiteSpace(x.PhoneNumber) ? null : x.PhoneNumber, x.p.Country, x.p.IsStudent, x.p.IsParent, tutor = tutors.GetValueOrDefault(x.p.UserId),
                    plan = x.p.PlanCode != null && x.p.PlanExpiresAtUtc > now ? x.p.PlanCode : null, x.p.PlanExpiresAtUtc,
                    // The plan that ran out (its end date is planExpiresAtUtc); null if the plan is running or there never was one.
                    expiredPlan = x.p.PlanCode != null && x.p.PlanExpiresAtUtc <= now ? x.p.PlanCode : null,
                    // The free trial, for someone without a paid plan: when it ends or ended. Null when there's no trial.
                    trialEndsAtUtc = trialEnds, trialEnded = trialEnds <= now,
                    x.p.IsSuspended, x.p.SuspendedReason, joined = x.p.DateCreated,
                    sittings = st?.n ?? 0, percent = st is null || st.total == 0 ? 0 : (int)Math.Round(100.0 * st.score / st.total), lastActive = st?.last,
                    children = children[x.p.UserId].ToList(),
                };
            }).ToList(),
        });
    }

    public async Task<ApiResponse<object>> GrantPlanAsync(long adminId, long userId, GrantEduPlanRequest r, CancellationToken ct)
    {
        if (!await unitOfWork.Query<User>().AnyAsync(x => x.Id == userId, ct)) return NotFound("User");
        var config = await edu.GetConfigAsync(ct);
        var code = string.IsNullOrWhiteSpace(r.PlanCode) ? null : r.PlanCode.Trim().ToLowerInvariant();
        var plan = code is null ? null : config.Plans.FirstOrDefault(p => p.Code == code);
        if (code is not null && plan is null) return NotFound("Plan");
        var days = Math.Clamp(r.Days, 1, 3660);
        await edu.ApplyPlanAsync(userId, code, days, ct);
        if (plan is not null)
        {
            var now = DateTime.UtcNow;
            await unitOfWork.CreateAsync(new EduPayment
            {
                UserId = userId, Reference = $"grant_{now:yyyyMMddHHmmss}_{userId}_{Random.Shared.Next(1000, 9999)}", PlanCode = plan.Code, PlanName = plan.Name,
                Days = days, Amount = 0, Status = "Paid", PaidAtUtc = now, IsGrant = true, IsActive = true, CreatedBy = adminId.ToString(), DateCreated = now
            }, ct);
        }
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { plan = code }, plan is null ? "Moved to the free plan" : $"Gave {plan.Name} for {days} days");
    }

    /// <summary>The ways a payment made outside the app can come in, as the admin picks them.</summary>
    private static readonly Dictionary<string, string> OfflineMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BankTransfer"] = "bank transfer", ["Cash"] = "cash", ["Pos"] = "POS", ["Other"] = "other",
    };

    /// <summary>
    /// Records a payment a student (or someone for them) made to AutVent outside the app, and gives the plan it paid for.
    /// Unlike a grant it's real money: it counts in revenue and earns the student's referrer, the same as paying in the app.
    /// </summary>
    public async Task<ApiResponse<object>> RecordPaymentAsync(long adminId, long userId, RecordEduPaymentRequest r, CancellationToken ct)
    {
        var user = await unitOfWork.Query<User>().Where(x => x.Id == userId).Select(x => new { x.FullName }).FirstOrDefaultAsync(ct);
        if (user is null) return NotFound("User");
        var config = await edu.GetConfigAsync(ct);
        var code = (r.PlanCode ?? string.Empty).Trim().ToLowerInvariant();
        var plan = config.Plans.FirstOrDefault(p => p.Code == code);
        if (plan is null) return NotFound("Plan");
        if (!OfflineMethods.TryGetValue(r.Method?.Trim() ?? string.Empty, out var methodLabel))
            return Fail(StatusCodes.Status400BadRequest, "Choose how they paid: bank transfer, cash, POS or other", "BadMethod");
        if (r.Amount <= 0 || r.Amount > 10_000_000m) return Fail(StatusCodes.Status400BadRequest, "Enter the amount they paid, in naira", "BadAmount");
        var now = DateTime.UtcNow;
        var paidAt = r.PaidAtUtc is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : now;
        if (paidAt > now.AddMinutes(5)) return Fail(StatusCodes.Status400BadRequest, "The payment date can't be in the future", "BadDate");
        if (paidAt < now.AddYears(-1)) return Fail(StatusCodes.Status400BadRequest, "The payment date is more than a year ago", "BadDate");
        var days = Math.Clamp(r.Days > 0 ? r.Days : plan.Days, 1, 3660);
        var method = OfflineMethods.Keys.First(k => k.Equals(r.Method!.Trim(), StringComparison.OrdinalIgnoreCase));

        var payment = await edu.RecordOfflinePaymentAsync(new EduPayment
        {
            UserId = userId, Reference = $"manual_{now:yyyyMMddHHmmss}_{userId}_{Random.Shared.Next(1000, 9999)}", PlanCode = plan.Code, PlanName = plan.Name,
            Days = days, Amount = Math.Round(r.Amount, 2), PaidAtUtc = paidAt, Method = method,
            ExternalReference = Clip(r.ExternalReference?.Trim(), 100) is { Length: > 0 } ext ? ext : null, Note = Clip(r.Note?.Trim(), 500) is { Length: > 0 } note ? note : null,
            IsActive = true, CreatedBy = adminId.ToString(), DateCreated = now,
        }, ct);
        if (payment is null)
            return Fail(StatusCodes.Status409Conflict, $"A payment with the reference \"{r.ExternalReference!.Trim()}\" has already been recorded", "DuplicatePayment");

        await auditLog.LogAsync(adminId, AuditAction.EduPaymentRecorded, "EduPayment",
            $"Recorded a {methodLabel} payment of NGN {payment.Amount:N0} from {user.FullName} for {plan.Name} ({days} days)", entityId: payment.Id,
            newValues: System.Text.Json.JsonSerializer.Serialize(new { payment.Reference, userId, payment.PlanCode, payment.Amount, days, payment.Method, payment.ExternalReference, payment.Note, payment.PaidAtUtc }),
            cancellationToken: ct);
        return Ok(new { payment.Reference, payment.PlanCode, payment.Amount, days }, $"Recorded ₦{payment.Amount:N0} from {user.FullName}. {plan.Name} is active.");
    }

    /// <summary>
    /// Undoes a grant or a payment an admin recorded, when it was a mistake. Paystack payments can't be voided here:
    /// their money really moved, so they're refunded through Paystack instead.
    /// </summary>
    public async Task<ApiResponse<object>> VoidPaymentAsync(long adminId, long paymentId, VoidEduPaymentRequest r, CancellationToken ct)
    {
        var reason = Clip(r.Reason?.Trim(), 500);
        if (string.IsNullOrEmpty(reason)) return Fail(StatusCodes.Status400BadRequest, "Say why you're voiding it", "ReasonRequired");
        var payment = await unitOfWork.Query<EduPayment>().FirstOrDefaultAsync(x => x.Id == paymentId && !x.IsDeleted, ct);
        if (payment is null) return NotFound("Payment");
        if (!payment.IsGrant && payment.Method is null)
            return Fail(StatusCodes.Status409Conflict, "Only grants and payments recorded by an admin can be voided. Refund a card payment through Paystack.", "NotVoidable");
        if (payment.Status != "Paid") return Fail(StatusCodes.Status409Conflict, "This payment is already voided", "AlreadyVoided");
        var name = await unitOfWork.Query<User>().Where(x => x.Id == payment.UserId).Select(x => x.FullName).FirstOrDefaultAsync(ct) ?? "the student";

        var (changed, endsAt, reversed) = await edu.VoidPaymentAsync(payment, adminId, reason, ct);
        var what = payment.IsGrant ? $"grant of {payment.PlanName}" : $"NGN {payment.Amount:N0} {payment.PlanName} payment";
        await auditLog.LogAsync(adminId, AuditAction.EduPaymentVoided, "EduPayment", $"Voided {name}'s {what} ({payment.Days} days): {reason}", entityId: payment.Id,
            newValues: System.Text.Json.JsonSerializer.Serialize(new { payment.Reference, payment.Status, reason, planChanged = changed, planEndsAtUtc = endsAt, earningsReversed = reversed }),
            cancellationToken: ct);
        var plan = !changed ? $"Their plan wasn't changed: they're no longer on {payment.PlanName}."
            : endsAt <= DateTime.UtcNow.AddMinutes(1) ? $"Their {payment.PlanName} plan has ended."
            : $"{payment.Days} days came off their {payment.PlanName} plan.";
        return Ok(new { payment.Reference, planChanged = changed, planEndsAtUtc = endsAt, earningsReversed = reversed },
            $"Voided. {plan}{(reversed > 0 ? $" ₦{reversed:N0} of referral earnings reversed." : "")}");
    }

    public async Task<ApiResponse<object>> SuspendUserAsync(long userId, SuspendEduRequest r, CancellationToken ct)
    {
        var p = await unitOfWork.Query<EduProfile>().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        if (p is null) return NotFound("Edu user");
        p.IsSuspended = r.Suspended;
        p.SuspendedReason = r.Suspended ? Clip(r.Reason, 500) : null;
        p.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(p);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { p.IsSuspended }, r.Suspended ? "Suspended from Edu" : "Restored");
    }

    public async Task<ApiResponse<object>> PaymentsAsync(CancellationToken ct) => await PaymentsAsync(1, 0, ct);

    public async Task<ApiResponse<object>> PaymentsAsync(int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Paging(page, pageSize);
        var q = unitOfWork.Query<EduPayment>().Where(x => !x.IsDeleted);
        var total = await q.CountAsync(ct);
        var rows = await q
            .Join(unitOfWork.Query<User>(), p => p.UserId, u => u.Id, (p, u) => new { p, u.FullName, u.EmailAddress })
            .OrderByDescending(x => x.p.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                x.p.Id, x.p.Reference, x.p.UserId, name = x.FullName, email = x.EmailAddress, x.p.PlanName, x.p.Amount, x.p.Days, x.p.Status, x.p.PaidAtUtc, x.p.IsGrant, x.p.DateCreated,
                x.p.CourseId, x.p.PaidByUserId, byLink = x.p.PayLinkId != null, x.p.PayerEmail,
                x.p.Method, x.p.ExternalReference, x.p.Note, x.p.VoidedAtUtc, x.p.VoidReason,
                // The admin who gave a grant or recorded an offline payment.
                recordedBy = x.p.IsGrant || x.p.Method != null ? unitOfWork.Query<User>().Where(u => u.Id.ToString() == x.p.CreatedBy).Select(u => u.FullName).FirstOrDefault() : null,
                paidBy = x.p.PaidByUserId == null ? null : unitOfWork.Query<User>().Where(u => u.Id == x.p.PaidByUserId).Select(u => u.FullName).FirstOrDefault(),
            })
            .ToListAsync(ct);
        return Ok(new { payments = rows, total, page, pageSize });
    }
}
