using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Common.Security;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static AutVent.CorePlatform.Api.Services.School.SchoolService;

namespace AutVent.CorePlatform.Api.Services.School;

/// <summary>
/// The parent and student portal. Separate from the staff workspace: a portal user has no workspace of
/// their own, only links to students (their children, or themselves) in one or more schools.
/// </summary>
public sealed class SchoolPortalService(
    IUnitOfWork unitOfWork,
    SchoolService school,
    IJwtTokenService jwtTokenService)
{
    private const string SystemActor = "school-portal";

    /// <summary>One student the portal user can see, and as whom.</summary>
    private sealed record Link(string Kind, Business Business, SchoolProfile Profile, SchoolStudent Student, SchoolGuardian? Guardian);

    // ---------------------------------------------------------------- invites

    public async Task<ApiResponse<object>> GetInviteAsync(string token, CancellationToken ct)
    {
        var invite = await OpenInviteAsync(token, ct);
        if (invite is null) return NotFound("Invite");
        var business = await unitOfWork.Query<Business>().FirstAsync(x => x.Id == invite.BusinessId, ct);
        var name = invite.Kind == "Parent"
            ? await unitOfWork.Query<SchoolGuardian>().Where(x => x.Id == invite.GuardianId).Select(x => x.FullName).FirstOrDefaultAsync(ct)
            : await unitOfWork.Query<SchoolStudent>().Where(x => x.Id == invite.StudentId).Select(x => x.FullName).FirstOrDefaultAsync(ct);
        var hasAccount = await unitOfWork.Query<User>().AnyAsync(x => x.EmailAddress.ToLower() == invite.EmailAddress, ct);
        return Ok(new { school = business.BusinessName, invite.Kind, name, email = invite.EmailAddress, invite.ExpiresAtUtc, hasAccount });
    }

    private Task<SchoolPortalInvite?> OpenInviteAsync(string token, CancellationToken ct)
    {
        var clean = (token ?? "").Trim();
        var now = DateTime.UtcNow;
        return unitOfWork.Query<SchoolPortalInvite>()
            .FirstOrDefaultAsync(x => x.Token == clean && !x.IsDeleted && x.AcceptedAtUtc == null && x.ExpiresAtUtc > now, ct);
    }

    public async Task<ApiResponse<VerifyOtpResponse>> AcceptInviteAsync(string token, AcceptSchoolPortalInviteRequest r, CancellationToken ct)
    {
        static ApiResponse<VerifyOtpResponse> Err(int status, string message, string code) =>
            ApiResponse<VerifyOtpResponse>.Failed(status, message, [new ApiError(code, message, null)]);

        var invite = await OpenInviteAsync(token, ct);
        if (invite is null) return Err(StatusCodes.Status404NotFound, "This invite has expired or was already used", "InviteNotFound");

        var email = invite.EmailAddress.Trim().ToLowerInvariant();
        var existing = await unitOfWork.Query<User>().FirstOrDefaultAsync(x => x.EmailAddress.ToLower() == email, ct);
        var now = DateTime.UtcNow;
        string fullName;
        SchoolGuardian? guardian = null;
        SchoolStudent? student = null;
        if (invite.Kind == "Parent")
        {
            guardian = await unitOfWork.Query<SchoolGuardian>().FirstOrDefaultAsync(x => x.Id == invite.GuardianId && !x.IsDeleted, ct);
            if (guardian is null) return Err(StatusCodes.Status404NotFound, "This invite is no longer valid", "InviteNotFound");
            fullName = guardian.FullName;
        }
        else
        {
            student = await unitOfWork.Query<SchoolStudent>().FirstOrDefaultAsync(x => x.Id == invite.StudentId && !x.IsDeleted, ct);
            if (student is null) return Err(StatusCodes.Status404NotFound, "This invite is no longer valid", "InviteNotFound");
            fullName = student.FullName;
        }

        User user;
        var linkedExisting = false;
        if (existing is not null)
        {
            // Never change an account someone already has (their password, their own workspace):
            // link it and ask them to sign in as usual.
            user = existing;
            linkedExisting = true;
        }
        else
        {
            if (!string.Equals(r.Password, r.ConfirmPassword, StringComparison.Ordinal))
                return Err(StatusCodes.Status400BadRequest, "Passwords do not match", "PasswordMismatch");
            if (r.Password.Length < 8 || !r.Password.Any(char.IsLetter) || !r.Password.Any(char.IsDigit))
                return Err(StatusCodes.Status400BadRequest, "Use at least 8 characters with letters and numbers", "WeakPassword");
            var phone = !string.IsNullOrWhiteSpace(r.PhoneNumber) ? r.PhoneNumber.Trim()
                : guardian?.Phone is { Length: > 0 } gp ? gp : $"+234{9_000_000_000 + invite.Id:D10}";
            if (await unitOfWork.Query<User>().AnyAsync(x => x.PhoneNumber == phone, ct))
                phone = $"+234{9_100_000_000 + invite.Id:D10}";
            user = new User
            {
                FullName = fullName,
                EmailAddress = email,
                PhoneNumber = phone,
                Password = PasswordHasher.Hash(r.Password),
                IsEmailVerified = true,
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = now
            };
            await unitOfWork.CreateAsync(user, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }

        if (guardian is not null) { guardian.UserId = user.Id; guardian.DateUpdated = now; unitOfWork.Update(guardian); }
        if (student is not null) { student.UserId = user.Id; student.DateUpdated = now; unitOfWork.Update(student); }
        invite.AcceptedAtUtc = now;
        invite.DateUpdated = now;
        unitOfWork.Update(invite);

        if (linkedExisting)
        {
            await unitOfWork.SaveChangesAsync(ct);
            return ApiResponse<VerifyOtpResponse>.Ok(new VerifyOtpResponse { EmailAddress = email, IsVerified = true },
                "Linked to your existing AutVent account. Sign in to open the portal.");
        }

        var (accessToken, accessExpiresAt) = jwtTokenService.GenerateAccessTokenWithExpiry(user);
        var (rawRefresh, refreshExpiresAt) = jwtTokenService.GenerateRefreshToken();
        await unitOfWork.CreateAsync(new RefreshToken
        {
            UserId = user.Id,
            Token = SecretHasher.Sha256(rawRefresh),
            DateExpired = refreshExpiresAt,
            IsUsed = false,
            IsRevoked = false,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        }, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return ApiResponse<VerifyOtpResponse>.Ok(new VerifyOtpResponse
        {
            EmailAddress = email,
            IsVerified = true,
            AccessToken = accessToken,
            AccessTokenExpiresAtUtc = accessExpiresAt,
            RefreshToken = rawRefresh,
            RefreshTokenExpiresAtUtc = refreshExpiresAt
        }, "Welcome to the portal");
    }

    // ---------------------------------------------------------------- who am I

    private static bool Suspended(Business b) =>
        b.IsDeleted || (b.DateSuspended is not null && (b.RestrictedUntil is null || b.RestrictedUntil > DateTime.UtcNow));

    private async Task<List<Link>> LinksAsync(long userId, CancellationToken ct)
    {
        var links = new List<(string Kind, long BusinessId, SchoolStudent Student, SchoolGuardian? Guardian)>();
        var guardians = await unitOfWork.Query<SchoolGuardian>().Where(x => x.UserId == userId && !x.IsDeleted).ToListAsync(ct);
        var gIds = guardians.Select(x => x.Id).ToList();
        var pairs = await unitOfWork.Query<SchoolStudentGuardian>().Where(x => gIds.Contains(x.GuardianId) && !x.IsDeleted).ToListAsync(ct);
        var childIds = pairs.Select(x => x.StudentId).Distinct().ToList();
        var children = await unitOfWork.Query<SchoolStudent>().Where(x => childIds.Contains(x.Id) && !x.IsDeleted).ToListAsync(ct);
        foreach (var p in pairs)
        {
            var c = children.FirstOrDefault(x => x.Id == p.StudentId);
            var g = guardians.First(x => x.Id == p.GuardianId);
            if (c is not null && links.All(l => l.Student.Id != c.Id)) links.Add(("Parent", c.BusinessId, c, g));
        }
        var selves = await unitOfWork.Query<SchoolStudent>().Where(x => x.UserId == userId && !x.IsDeleted).ToListAsync(ct);
        foreach (var s in selves) links.Add(("Student", s.BusinessId, s, null));

        var bIds = links.Select(x => x.BusinessId).Distinct().ToList();
        var businesses = await unitOfWork.Query<Business>().Where(x => bIds.Contains(x.Id)).ToListAsync(ct);
        var profiles = await unitOfWork.Query<SchoolProfile>().Where(x => bIds.Contains(x.BusinessId)).ToListAsync(ct);
        var result = new List<Link>();
        foreach (var l in links)
        {
            var b = businesses.FirstOrDefault(x => x.Id == l.BusinessId);
            var p = profiles.FirstOrDefault(x => x.BusinessId == l.BusinessId);
            if (b is null || p is null || Suspended(b)) continue;
            var feature = l.Kind == "Parent" ? "parentPortal" : "studentPortal";
            if (!FeatureOn(p, feature)) continue;
            result.Add(new Link(l.Kind, b, p, l.Student, l.Guardian));
        }
        return result;
    }

    private async Task<(Link? Link, ApiResponse<object>? Error)> LinkAsync(long userId, long studentId, CancellationToken ct)
    {
        var link = (await LinksAsync(userId, ct)).FirstOrDefault(x => x.Student.Id == studentId);
        return link is null ? (null, NotFound("Student")) : (link, null);
    }

    public async Task<ApiResponse<object>> MeAsync(long userId, CancellationToken ct)
    {
        var user = await unitOfWork.Query<User>().FirstOrDefaultAsync(x => x.Id == userId, ct);
        if (user is null) return NotFound("Account");
        var links = await LinksAsync(userId, ct);
        var classIds = links.Where(x => x.Student.ClassId != null).Select(x => x.Student.ClassId!.Value).ToList();
        var classes = await unitOfWork.Query<SchoolClass>().Where(x => classIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var hasWorkspace = await unitOfWork.Query<Business>().AnyAsync(x => x.UserId == userId && !x.IsDeleted, ct)
                           || await unitOfWork.Query<Staff>().AnyAsync(x => x.UserId == userId && !x.IsDeleted && x.IsActive, ct);
        return Ok(new
        {
            user = new { user.FullName, user.EmailAddress },
            hasWorkspace,
            children = links.Select(l => new
            {
                id = l.Student.Id, l.Student.FullName, l.Student.AdmissionNumber, viewAs = l.Kind,
                @class = l.Student.ClassId is { } c ? classes.GetValueOrDefault(c) : null,
                school = l.Business.BusinessName, schoolId = l.Business.Id,
                l.Profile.CurrentSession, l.Profile.CurrentTerm, l.Profile.TermLabel,
                features = new
                {
                    fees = FeatureOn(l.Profile, "onlineFees") && l.Kind == "Parent" && !string.IsNullOrEmpty(l.Business.PaystackSubaccountCode),
                    tests = l.Kind == "Student",
                    practice = FeatureOn(l.Profile, "practice") && l.Kind == "Student",
                    tutorials = FeatureOn(l.Profile, "tutorials"),
                    reportCards = FeatureOn(l.Profile, "reportCards"),
                    messaging = FeatureOn(l.Profile, "messaging") && l.Kind == "Parent",
                }
            })
        });
    }

    // ---------------------------------------------------------------- a child at a glance

    public async Task<ApiResponse<object>> ChildAsync(long userId, long studentId, CancellationToken ct)
    {
        var (link, error) = await LinkAsync(userId, studentId, ct);
        if (error is not null) return error;
        var s = link!.Student;
        var p = link.Profile;
        var b = link.Business.Id;

        var cls = s.ClassId is { } cid ? await unitOfWork.Query<SchoolClass>().FirstOrDefaultAsync(x => x.Id == cid, ct) : null;
        var staff = await school.StaffNamesAsync(b, ct);
        var subjects = await unitOfWork.Query<SchoolSubject>().Where(x => x.BusinessId == b).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var teachers = cls is null ? [] : await unitOfWork.Query<SchoolClassSubject>()
            .Where(x => x.ClassId == cls.Id && !x.IsDeleted && x.TeacherStaffId != null).ToListAsync(ct);

        var bills = await unitOfWork.Query<SchoolFeeBill>().Where(x => x.StudentId == s.Id && !x.IsDeleted)
            .OrderByDescending(x => x.Session).ThenByDescending(x => x.Term).ToListAsync(ct);

        // Results: marked scores on approved assessments (not practice).
        var assessments = await unitOfWork.Query<SchoolAssessment>()
            .Where(x => x.BusinessId == b && !x.IsDeleted && x.Audience == "Students" && x.Status == SchoolApprovalStatus.Approved)
            .ToListAsync(ct);
        var mine = assessments.Where(a => IsFor(a, s)).ToList();
        var ids = mine.Select(x => x.Id).ToList();
        var attempts = await unitOfWork.Query<SchoolAttempt>().Where(x => ids.Contains(x.AssessmentId) && x.StudentId == s.Id && !x.IsDeleted).ToListAsync(ct);
        var now = DateTime.UtcNow;

        var cards = FeatureOn(p, "reportCards")
            ? await unitOfWork.Query<SchoolReportCard>().Where(x => x.StudentId == s.Id && !x.IsDeleted && x.Status == SchoolApprovalStatus.Approved)
                .OrderByDescending(x => x.Session).ThenByDescending(x => x.Term).ToListAsync(ct)
            : [];

        var tutorials = FeatureOn(p, "tutorials") ? await TutorialsForAsync(s, ct) : [];

        return Ok(new
        {
            student = new { s.Id, s.FullName, s.AdmissionNumber, s.Gender, s.Status, @class = cls?.Name, kind = link.Kind },
            school = new { link.Business.BusinessName, p.CurrentSession, p.CurrentTerm, p.TermLabel, p.InstitutionType },
            formTeacher = Name(staff, cls?.FormTeacherStaffId),
            teachers = teachers.Select(t => new { staffId = t.TeacherStaffId, name = Name(staff, t.TeacherStaffId), subject = subjects.GetValueOrDefault(t.SubjectId) })
                .Concat(cls?.FormTeacherStaffId is { } ft ? [new { staffId = (long?)ft, name = Name(staff, ft), subject = (string?)"Form teacher" }] : [])
                .DistinctBy(x => (x.staffId, x.subject)),
            fees = bills.Select(x => new
            {
                x.Id, x.Session, x.Term, x.Total, x.AmountPaid, balance = x.Total - x.AmountPaid, x.Status,
                lines = Read<List<BillLine>>(x.LinesJson) ?? []
            }),
            results = mine.Where(a => a.Kind != "Practice")
                .Select(a => (a, at: attempts.FirstOrDefault(x => x.AssessmentId == a.Id)))
                .Where(x => x.at is { Status: "Marked" })
                .OrderByDescending(x => x.at!.MarkedAtUtc)
                .Select(x => new { x.a.Id, x.a.Title, x.a.Kind, subject = x.a.SubjectId is { } sid ? subjects.GetValueOrDefault(sid) : null, x.a.MaxScore, x.at!.Score, x.at.Feedback, x.a.Session, x.a.Term }),
            tests = link.Kind == "Student"
                ? mine.Where(a => a.IsOnline && (a.Kind != "Practice" || FeatureOn(p, "practice")) && (IsOpen(a, now) || attempts.Any(x => x.AssessmentId == a.Id)))
                    .Select(a =>
                    {
                        var at = attempts.FirstOrDefault(x => x.AssessmentId == a.Id);
                        return (object)new
                        {
                            a.Id, a.Title, a.Kind, subject = a.SubjectId is { } sid ? subjects.GetValueOrDefault(sid) : null,
                            a.DurationMinutes, a.MaxScore, a.ClosesAtUtc, open = IsOpen(a, now),
                            attempt = at is null ? null : new { at.Id, at.Status, score = at.Status == "Marked" || a.ShowScoreOnSubmit ? at.Score : null }
                        };
                    }).ToList()
                : [],
            upcomingTests = mine.Where(a => a.Kind is "Test" or "Exam" && a.OpensAtUtc > now).OrderBy(a => a.OpensAtUtc)
                .Select(a => new { a.Id, a.Title, a.Kind, a.OpensAtUtc, subject = a.SubjectId is { } sid ? subjects.GetValueOrDefault(sid) : null }),
            reportCards = cards.Select(c => new
            {
                c.Id, c.Session, c.Term, c.Average, c.Position, c.ClassSize, c.TeacherComment, c.PrincipalComment,
                subjects = Read<List<Dictionary<string, object>>>(c.SubjectsJson) ?? []
            }),
            tutorials
        });
    }

    private async Task<List<object>> TutorialsForAsync(SchoolStudent s, CancellationToken ct)
    {
        var since = DateTime.UtcNow.AddDays(-14);
        var all = await unitOfWork.Query<SchoolTutorial>()
            .Where(x => x.BusinessId == s.BusinessId && !x.IsDeleted && x.Status == SchoolApprovalStatus.Approved && (x.StartsAtUtc == null || x.StartsAtUtc > since))
            .OrderBy(x => x.StartsAtUtc).ToListAsync(ct);
        var staff = await school.StaffNamesAsync(s.BusinessId, ct);
        return all.Where(t => t.AudienceType switch
            {
                "Classes" => s.ClassId is { } c && (Read<List<long>>(t.ClassIdsJson) ?? []).Contains(c),
                "Students" => (Read<List<long>>(t.StudentIdsJson) ?? []).Contains(s.Id),
                _ => true
            })
            .Select(t => (object)new { t.Id, t.Title, t.Description, t.MeetingUrl, t.StartsAtUtc, t.DurationMinutes, host = Name(staff, t.HostStaffId) })
            .ToList();
    }

    // ---------------------------------------------------------------- tests (students take them)

    public async Task<ApiResponse<object>> StartTestAsync(long userId, long studentId, long assessmentId, CancellationToken ct)
    {
        var (link, error) = await LinkAsync(userId, studentId, ct);
        if (error is not null) return error;
        if (link!.Kind != "Student") return Fail(StatusCodes.Status403Forbidden, "Students take tests from their own portal sign-in", "StudentsOnly");
        var a = await unitOfWork.Query<SchoolAssessment>().FirstOrDefaultAsync(x => x.Id == assessmentId && x.BusinessId == link.Business.Id && !x.IsDeleted && x.Audience == "Students", ct);
        if (a is null || !IsFor(a, link.Student)) return NotFound("Test");
        if (a.Kind == "Practice" && !FeatureOn(link.Profile, "practice")) return Fail(StatusCodes.Status403Forbidden, "Practice is switched off", "FeatureOff");
        var existing = await unitOfWork.Query<SchoolAttempt>().FirstOrDefaultAsync(x => x.AssessmentId == a.Id && x.StudentId == studentId && !x.IsDeleted, ct);
        if (!IsOpen(a, DateTime.UtcNow))
            return existing is null ? Bad("This test isn't open") : Ok(await school.PaperAsync(a, existing, ct));
        if (existing is { Status: "Submitted" or "Marked" } && a.Kind != "Practice") return Ok(await school.PaperAsync(a, existing, ct));
        var at = await school.StartAttemptAsync(a, studentId, null, userId, ct);
        return Ok(await school.PaperAsync(a, at, ct));
    }

    public async Task<ApiResponse<object>> SubmitTestAsync(long userId, long studentId, long attemptId, SubmitSchoolAttemptRequest r, CancellationToken ct)
    {
        var (link, error) = await LinkAsync(userId, studentId, ct);
        if (error is not null) return error;
        if (link!.Kind != "Student") return Fail(StatusCodes.Status403Forbidden, "Students take tests from their own portal sign-in", "StudentsOnly");
        var at = await unitOfWork.Query<SchoolAttempt>().FirstOrDefaultAsync(x => x.Id == attemptId && x.StudentId == studentId && !x.IsDeleted, ct);
        if (at is null) return NotFound("Attempt");
        var a = await unitOfWork.Query<SchoolAssessment>().FirstAsync(x => x.Id == at.AssessmentId, ct);
        return await school.SubmitAttemptInternalAsync(a, at, r.Answers, ct);
    }

    // ---------------------------------------------------------------- fees

    public async Task<ApiResponse<object>> PayBillAsync(long userId, long studentId, long billId, PaySchoolFeeOnlineRequest r, CancellationToken ct)
    {
        var (link, error) = await LinkAsync(userId, studentId, ct);
        if (error is not null) return error;
        if (link!.Kind != "Parent") return Fail(StatusCodes.Status403Forbidden, "Parents pay fees from the parent portal", "ParentsOnly");
        var bill = await unitOfWork.Query<SchoolFeeBill>().FirstOrDefaultAsync(x => x.Id == billId && x.StudentId == studentId && !x.IsDeleted, ct);
        if (bill is null) return NotFound("Bill");
        var user = await unitOfWork.Query<User>().FirstAsync(x => x.Id == userId, ct);
        return await school.StartOnlinePaymentAsync(link.Business, link.Profile, bill, r.Amount, user.EmailAddress, link.Guardian?.FullName ?? user.FullName, userId, ct);
    }

    // ---------------------------------------------------------------- messages (parents ↔ teachers)

    public async Task<ApiResponse<object>> ThreadsAsync(long userId, CancellationToken ct)
    {
        var links = (await LinksAsync(userId, ct)).Where(l => l.Kind == "Parent" && FeatureOn(l.Profile, "messaging")).ToList();
        var guardianIds = links.Select(l => l.Guardian!.Id).Distinct().ToList();
        var threads = await unitOfWork.Query<SchoolMessageThread>()
            .Where(x => x.GuardianId != null && guardianIds.Contains(x.GuardianId.Value) && !x.IsDeleted)
            .OrderByDescending(x => x.LastMessageAtUtc).ToListAsync(ct);
        var result = new List<object>();
        foreach (var g in threads.GroupBy(x => x.BusinessId))
            result.AddRange(await school.ThreadSummariesAsync(g.Key, g.ToList(), "Parent", ct));
        return Ok(result);
    }

    public async Task<ApiResponse<object>> StartThreadAsync(long userId, StartSchoolThreadRequest r, CancellationToken ct)
    {
        var (link, error) = await LinkAsync(userId, r.StudentId, ct);
        if (error is not null) return error;
        if (link!.Kind != "Parent") return Fail(StatusCodes.Status403Forbidden, "Parents message teachers from the parent portal", "ParentsOnly");
        if (!FeatureOn(link.Profile, "messaging")) return Fail(StatusCodes.Status403Forbidden, "Messaging is switched off for this school", "FeatureOff");
        var subject = Clip(r.Subject, 200);
        var body = Clip(r.Body, 4000);
        if (subject is null || body is null) return Bad("Add a subject and a message");

        // Only teachers of this child (form teacher or a subject teacher) or school admins can be messaged.
        var s = link.Student;
        var allowed = new HashSet<long>();
        if (s.ClassId is { } cid)
        {
            var cls = await unitOfWork.Query<SchoolClass>().FirstOrDefaultAsync(x => x.Id == cid, ct);
            if (cls?.FormTeacherStaffId is { } ft) allowed.Add(ft);
            var subjectTeachers = await unitOfWork.Query<SchoolClassSubject>()
                .Where(x => x.ClassId == cid && !x.IsDeleted && x.TeacherStaffId != null).Select(x => x.TeacherStaffId!.Value).ToListAsync(ct);
            allowed.UnionWith(subjectTeachers);
        }
        if (!allowed.Contains(r.StaffId)) return Bad("Pick one of your child's teachers");

        var now = DateTime.UtcNow;
        var thread = new SchoolMessageThread
        {
            BusinessId = link.Business.Id,
            StudentId = s.Id,
            GuardianId = link.Guardian!.Id,
            StaffId = r.StaffId,
            Subject = subject,
            LastMessageAtUtc = now,
            IsActive = true,
            CreatedBy = userId.ToString(),
            DateCreated = now
        };
        await unitOfWork.CreateAsync(thread, ct);
        await unitOfWork.SaveChangesAsync(ct);
        await school.AddMessageAsync(thread, userId, link.Guardian.FullName, "Parent", body, ct);
        return Ok(new { thread.Id }, "Message sent");
    }

    private async Task<SchoolMessageThread?> MyThreadAsync(long userId, long id, CancellationToken ct)
    {
        var t = await unitOfWork.Query<SchoolMessageThread>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
        if (t?.GuardianId is null) return null;
        var mine = await unitOfWork.Query<SchoolGuardian>().AnyAsync(x => x.Id == t.GuardianId && x.UserId == userId && !x.IsDeleted, ct);
        return mine ? t : null;
    }

    public async Task<ApiResponse<object>> ThreadAsync(long userId, long id, CancellationToken ct)
    {
        var t = await MyThreadAsync(userId, id, ct);
        if (t is null) return NotFound("Conversation");
        return Ok(await school.ThreadViewAsync(t, "Parent", ct));
    }

    public async Task<ApiResponse<object>> ReplyAsync(long userId, long id, SendSchoolMessageRequest r, CancellationToken ct)
    {
        var t = await MyThreadAsync(userId, id, ct);
        if (t is null) return NotFound("Conversation");
        var (link, error) = await LinkAsync(userId, t.StudentId ?? 0, ct);
        if (error is not null) return error;
        if (!FeatureOn(link!.Profile, "messaging")) return Fail(StatusCodes.Status403Forbidden, "Messaging is switched off for this school", "FeatureOff");
        var body = Clip(r.Body, 4000);
        if (body is null) return Bad("Write a message");
        await school.AddMessageAsync(t, userId, link.Guardian?.FullName ?? "Parent", "Parent", body, ct);
        return Ok(new { t.Id }, "Sent");
    }
}
