using System.Security.Cryptography;
using System.Text.Json;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Api.Infrastructure.Payments;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services.Edu;

// ---------------------------------------------------------------- admin-controlled settings (PlatformSetting "edu-config")

public sealed class EduConfig
{
    public bool Enabled { get; set; } = true;
    public bool StudentSignupOpen { get; set; } = true;
    public bool TutorSignupOpen { get; set; } = true;
    public EduFeatures Features { get; set; } = new();
    /// <summary>What a student on the free plan gets.</summary>
    public EduLimits Free { get; set; } = new();
    public bool PaidPlansEnabled { get; set; }
    /// <summary>
    /// Days a student can use the free plan before they must buy one; 0 = the free plan never ends.
    /// Only applies while paid plans are on, so there is always a way to continue.
    /// </summary>
    public int FreeTrialDays { get; set; }
    /// <summary>When the admin first switched the trial on. Students who joined earlier get the full trial from here.</summary>
    public DateTime? FreeTrialStartedAt { get; set; }
    public List<EduPlan> Plans { get; set; } =
    [
        new() { Code = "monthly", Name = "Monthly", PriceNaira = 1500, Days = 30 },
        new() { Code = "quarterly", Name = "3 months", PriceNaira = 4000, Days = 90 },
    ];
    public EduTutorRules Tutors { get; set; } = new();
    /// <summary>The number people can call, shown on Edu's public pages. Empty = not shown.</summary>
    public string SupportPhone { get; set; } = "+2348021484456";
    /// <summary>The address on Edu's Contact page. Empty = not shown (the form is still there).</summary>
    public string SupportEmail { get; set; } = "edu@autvent.com";
    /// <summary>The "Chat with us on WhatsApp" button. Off until the admin switches it on.</summary>
    public bool WhatsAppEnabled { get; set; }
    /// <summary>The WhatsApp number that button opens, with its country code.</summary>
    public string WhatsAppNumber { get; set; } = "+2348021484456";
    /// <summary>AutVent's WhatsApp group or channel, shown on students' Home once they've signed in. Empty = not shown.</summary>
    public string WhatsAppGroupLink { get; set; } = "https://chat.whatsapp.com/CpAL0WCLz9G6L3kEQKN7VY";
    public int DefaultQuestionCount { get; set; } = 20;
    public int MaxQuestionCount { get; set; } = 100;
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

public sealed class EduFeatures
{
    public bool Practice { get; set; } = true;
    public bool Mocks { get; set; } = true;
    public bool Courses { get; set; } = true;
    public bool Certificates { get; set; } = true;
    public bool ParentAccess { get; set; } = true;
    public bool TutorUploads { get; set; } = true;
    /// <summary>Students can ask a student counsellor. Off until the admin has people to answer.</summary>
    public bool Counselling { get; set; }
    /// <summary>The course guide: the UTME subjects each university course needs. Off until the admin has checked the list.</summary>
    public bool CourseGuide { get; set; }
    /// <summary>Schools, tutorial centres and other groups can register and follow students who join them. Off until AutVent is ready to check them.</summary>
    public bool Organisations { get; set; }
}

public sealed class EduLimits
{
    /// <summary>Practice questions a day; 0 = no limit.</summary>
    public int DailyQuestions { get; set; } = 50;
    /// <summary>Mock exams a day; 0 = no limit.</summary>
    public int MocksPerDay { get; set; } = 1;
    public bool Explanations { get; set; } = true;
}

public sealed class EduPlan
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal PriceNaira { get; set; }
    public int Days { get; set; } = 30;
    public int DailyQuestions { get; set; }
    public int MocksPerDay { get; set; }
    public bool Explanations { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

public sealed class EduTutorRules
{
    /// <summary>AutVent approves a tutor before they can upload or run courses.</summary>
    public bool RequireApproval { get; set; } = true;
    /// <summary>Tutors' questions for open practice wait for AutVent's review.</summary>
    public bool RequireQuestionReview { get; set; } = true;
    public bool CanCreateCourses { get; set; } = true;
    public bool CanIssueCertificates { get; set; } = true;
    public int MaxCoursesPerTutor { get; set; } = 10;
}

/// <summary>Who is calling, with their Edu records.</summary>
public sealed record EduCtx(EduConfig Config, User User, EduProfile? Profile, EduTutor? Tutor)
{
    public long UserId => User.Id;
    public bool TutorApproved => Tutor?.Status == EduTutorStatus.Approved;
}

/// <summary>
/// AutVent Edu (edu.autvent.com): exam practice and mocks for students, question uploads and courses for
/// tutors, certificates, and parents following scores. Every switch is in <see cref="EduConfig"/>, set by AutVent's admin.
/// </summary>
public sealed partial class EduService(
    IUnitOfWork unitOfWork,
    IPaystackClient paystack,
    IOptions<AppOptions> appOptions,
    IConfiguration configuration,
    IOrgEmailQueue emailQueue,
    IOptions<EmailOptions> emailOptions,
    IImageService images,
    ILogger<EduService> logger)
{
    public const string ConfigKey = "edu-config";
    public const string PaymentReferencePrefix = "avedu_";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly SemaphoreSlim SeedLock = new(1, 1);
    private static readonly SemaphoreSlim PaymentLock = new(1, 1);
    private static bool _seeded;

    // ---------------------------------------------------------------- config

    public async Task<EduConfig> GetConfigAsync(CancellationToken ct)
    {
        var row = await unitOfWork.Query<PlatformSetting>().AsNoTracking().FirstOrDefaultAsync(x => x.Key == ConfigKey && !x.IsDeleted, ct);
        return Read<EduConfig>(row?.ValueJson) ?? new EduConfig();
    }

    public async Task<EduConfig> SaveConfigAsync(EduConfig config, string actor, CancellationToken ct)
    {
        config.Free.DailyQuestions = Math.Max(0, config.Free.DailyQuestions);
        config.Free.MocksPerDay = Math.Max(0, config.Free.MocksPerDay);
        config.SupportPhone = (config.SupportPhone ?? string.Empty).Trim();
        config.SupportEmail = (config.SupportEmail ?? string.Empty).Trim().ToLowerInvariant();
        config.WhatsAppNumber = (config.WhatsAppNumber ?? string.Empty).Trim();
        config.WhatsAppGroupLink = (config.WhatsAppGroupLink ?? string.Empty).Trim();
        config.FreeTrialDays = Math.Clamp(config.FreeTrialDays, 0, 365);
        // Kept from the saved config: the start only resets if the trial is switched off and on again.
        var savedTrialStart = (await GetConfigAsync(ct)).FreeTrialStartedAt;
        config.FreeTrialStartedAt = config.FreeTrialDays == 0 ? null : savedTrialStart ?? DateTime.UtcNow;
        config.DefaultQuestionCount = Math.Clamp(config.DefaultQuestionCount, 1, 200);
        config.MaxQuestionCount = Math.Clamp(config.MaxQuestionCount, config.DefaultQuestionCount, 200);
        config.Tutors.MaxCoursesPerTutor = Math.Max(0, config.Tutors.MaxCoursesPerTutor);
        config.Plans = config.Plans
            .Where(p => !string.IsNullOrWhiteSpace(p.Code) && !string.IsNullOrWhiteSpace(p.Name))
            .GroupBy(p => p.Code.Trim().ToLowerInvariant()).Select(g => g.First())
            .Select(p => new EduPlan
            {
                Code = p.Code.Trim().ToLowerInvariant(), Name = p.Name.Trim(), PriceNaira = Math.Max(0, Math.Round(p.PriceNaira, 2)),
                Days = Math.Clamp(p.Days, 1, 3660), DailyQuestions = Math.Max(0, p.DailyQuestions), MocksPerDay = Math.Max(0, p.MocksPerDay),
                Explanations = p.Explanations, IsActive = p.IsActive,
            }).ToList();
        config.UpdatedAt = DateTime.UtcNow;
        config.UpdatedBy = actor;

        var row = await unitOfWork.Query<PlatformSetting>().FirstOrDefaultAsync(x => x.Key == ConfigKey, ct);
        if (row is null)
        {
            await unitOfWork.CreateAsync(new PlatformSetting
            {
                Key = ConfigKey, ValueJson = Write(config), IsActive = true, CreatedBy = actor, DateCreated = DateTime.UtcNow
            }, ct);
        }
        else
        {
            row.ValueJson = Write(config);
            row.IsDeleted = false;
            row.DateUpdated = DateTime.UtcNow;
            row.UpdatedBy = actor;
            unitOfWork.Update(row);
        }
        await unitOfWork.SaveChangesAsync(ct);
        return config;
    }

    // ---------------------------------------------------------------- context

    internal async Task<EduCtx?> CtxAsync(long userId, CancellationToken ct)
    {
        var user = await unitOfWork.Query<User>().FirstOrDefaultAsync(x => x.Id == userId && !x.IsDeleted, ct);
        if (user is null) return null;
        var config = await GetConfigAsync(ct);
        var profile = await unitOfWork.Query<EduProfile>().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        var tutor = await unitOfWork.Query<EduTutor>().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        return new EduCtx(config, user, profile, tutor);
    }

    /// <summary>The caller's context, or the reason they can't use Edu right now.</summary>
    private async Task<(EduCtx? Ctx, ApiResponse<object>? Error)> OpenAsync(long userId, CancellationToken ct)
    {
        var ctx = await CtxAsync(userId, ct);
        if (ctx is null) return (null, Fail(StatusCodes.Status401Unauthorized, "Sign in again", "NoUser"));
        if (!ctx.Config.Enabled) return (null, Fail(StatusCodes.Status503ServiceUnavailable, "AutVent Edu is closed right now. Please check back soon.", "EduClosed"));
        if (ctx.Profile?.IsSuspended == true)
            return (null, Fail(StatusCodes.Status403Forbidden, "Your AutVent Edu account is suspended. Contact support.", "EduSuspended"));
        return (ctx, null);
    }

    private static ApiResponse<object>? Feature(bool on, string label) =>
        on ? null : Fail(StatusCodes.Status403Forbidden, $"{label} is switched off on AutVent Edu right now", "FeatureOff");

    /// <summary>The student's profile, made on first use.</summary>
    private async Task<EduProfile> EnsureStudentAsync(EduCtx ctx, CancellationToken ct)
    {
        if (ctx.Profile is { IsStudent: true } p) return p;
        if (ctx.Profile is { } existing)
        {
            existing.IsStudent = true;
            existing.DateUpdated = DateTime.UtcNow;
            unitOfWork.Update(existing);
            await unitOfWork.SaveChangesAsync(ct);
            return existing;
        }
        var created = NewProfile(ctx.User);
        created.IsStudent = true;
        await unitOfWork.CreateAsync(created, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return created;
    }

    /// <summary>A two-letter country code (ISO 3166-1 alpha-2), upper-cased; null when missing or malformed.</summary>
    internal static string? CountryCode(string? raw)
    {
        var c = (raw ?? "").Trim().ToUpperInvariant();
        return c.Length == 2 && c.All(ch => ch is >= 'A' and <= 'Z') ? c : null;
    }

    private static EduProfile NewProfile(User user) => new()
    {
        UserId = user.Id, FullName = user.FullName, IsActive = true, CreatedBy = user.Id.ToString(), DateCreated = DateTime.UtcNow
    };

    // ---------------------------------------------------------------- plan and limits

    internal static (EduPlan? Plan, EduLimits Limits) PlanFor(EduConfig cfg, EduProfile? p)
    {
        if (p?.PlanCode is { } code && p.PlanExpiresAtUtc > DateTime.UtcNow)
        {
            var plan = cfg.Plans.FirstOrDefault(x => x.Code == code);
            if (plan is not null)
                return (plan, new EduLimits { DailyQuestions = plan.DailyQuestions, MocksPerDay = plan.MocksPerDay, Explanations = plan.Explanations });
            // A plan the admin has since removed keeps its holder on unlimited until it runs out.
            return (new EduPlan { Code = code, Name = code, Explanations = true }, new EduLimits { DailyQuestions = 0, MocksPerDay = 0, Explanations = true });
        }
        return (null, cfg.Free);
    }

    /// <summary>
    /// When a student's free trial ends, or null when it doesn't (no trial set, paid plans off, or on a paid plan).
    /// It runs from when they joined Edu, or from when the admin switched the trial on if that was later.
    /// </summary>
    internal static DateTime? FreeTrialEndsAt(EduConfig cfg, EduProfile? p)
    {
        if (cfg.FreeTrialDays <= 0 || !cfg.PaidPlansEnabled) return null;
        if (p?.PlanCode is not null && p.PlanExpiresAtUtc > DateTime.UtcNow) return null;
        var joined = p?.DateCreated ?? DateTime.UtcNow;
        var from = cfg.FreeTrialStartedAt is { } started && started > joined ? started : joined;
        return from.AddDays(cfg.FreeTrialDays);
    }

    /// <summary>
    /// A refusal when the student's free trial or plan is over; null while they may use Edu. Once over they can only view
    /// (results, certificates, account), buy a plan and use Earnings. Practice, mocks and courses all check this.
    /// </summary>
    internal ApiResponse<object>? TrialOver(EduConfig cfg, EduProfile? p)
    {
        if (FreeTrialEndsAt(cfg, p) is not { } ends || ends > DateTime.UtcNow) return null;
        var hadPlan = p?.PlanCode is not null;
        return Fail(StatusCodes.Status402PaymentRequired,
            (hadPlan ? "Your plan has ended." : $"Your {cfg.FreeTrialDays}-day free trial has ended.")
                + " Choose a plan to keep practising, taking mocks and courses. You can still see your results and earn from referrals.",
            "TrialEnded");
    }

    /// <summary>Start of "today" in Lagos (UTC+1), as UTC.</summary>
    internal static DateTime DayStartUtc()
    {
        var lagos = DateTime.UtcNow.AddHours(1);
        return DateTime.SpecifyKind(lagos.Date.AddHours(-1), DateTimeKind.Utc);
    }

    private async Task<(int Questions, int Mocks)> UsageTodayAsync(long userId, CancellationToken ct)
    {
        var since = DayStartUtc();
        var rows = await unitOfWork.Query<EduSession>()
            .Where(x => x.UserId == userId && !x.IsDeleted && x.StartedAtUtc >= since && x.Mode != "Course")
            .Select(x => new { x.Mode, x.QuestionCount }).ToListAsync(ct);
        return (rows.Where(x => x.Mode == "Practice").Sum(x => x.QuestionCount), rows.Count(x => x.Mode == "Mock"));
    }

    // ---------------------------------------------------------------- public catalogue

    public async Task<ApiResponse<object>> CatalogueAsync(CancellationToken ct)
    {
        await EnsureCatalogueAsync(ct);
        var cfg = await GetConfigAsync(ct);
        var (exams, subjects) = await CatalogueDataAsync(false, ct);
        return Ok(new
        {
            enabled = cfg.Enabled,
            signup = new { student = cfg.StudentSignupOpen, tutor = cfg.TutorSignupOpen },
            features = cfg.Features,
            free = cfg.Free,
            paidPlansEnabled = cfg.PaidPlansEnabled,
            plans = cfg.PaidPlansEnabled ? cfg.Plans.Where(p => p.IsActive).ToList() : [],
            defaultQuestionCount = cfg.DefaultQuestionCount,
            maxQuestionCount = cfg.MaxQuestionCount,
            supportPhone = cfg.SupportPhone,
            supportEmail = cfg.SupportEmail,
            // Nothing goes out while the button is off.
            whatsAppNumber = cfg.WhatsAppEnabled && cfg.WhatsAppNumber.Length > 0 ? cfg.WhatsAppNumber : null,
            exams,
            subjects,
        });
    }

    /// <summary>Exams with their subjects and subjects with their topics, with the approved open questions each has.
    /// The admin (includeInactive) gets the real numbers. Everyone else only learns whether there are any, and for an exam's
    /// subject up to one full paper (what a mock needs for its clock), so the size of the question bank isn't public.</summary>
    internal async Task<(List<object> Exams, List<object> Subjects)> CatalogueDataAsync(bool includeInactive, CancellationToken ct)
    {
        var exams = await unitOfWork.Query<EduExam>().Where(x => !x.IsDeleted && (includeInactive || x.IsActive))
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync(ct);
        var subjects = await unitOfWork.Query<EduSubject>().Where(x => !x.IsDeleted && (includeInactive || x.IsActive))
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync(ct);
        var links = await unitOfWork.Query<EduExamSubject>().Where(x => !x.IsDeleted).ToListAsync(ct);
        var topics = await unitOfWork.Query<EduTopic>().Where(x => !x.IsDeleted)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync(ct);
        var counts = await unitOfWork.Query<EduQuestion>()
            .Where(x => !x.IsDeleted && x.Status == EduQuestionStatus.Approved && x.CourseId == null)
            .GroupBy(x => new { x.SubjectId, x.TopicId, x.ExamTags })
            .Select(g => new { g.Key.SubjectId, g.Key.TopicId, g.Key.ExamTags, n = g.Count() })
            .ToListAsync(ct);

        int Available(long subjectId, long? examId, long? topicId) => counts
            .Where(c => c.SubjectId == subjectId && (topicId == null || c.TopicId == topicId)
                        && (examId == null || string.IsNullOrEmpty(c.ExamTags) || c.ExamTags.Contains($"|{examId}|")))
            .Sum(c => c.n);

        // What goes out: the real number for the admin, at most `most` for everyone else.
        int Shown(int available, int most) => includeInactive ? available : Math.Min(available, Math.Max(1, most));

        // A subject that only belongs to exams students can't see yet (IGCSE while its questions are checked) stays hidden with them.
        if (!includeInactive)
        {
            var open = exams.Select(e => e.Id).ToHashSet();
            var known = await unitOfWork.Query<EduExam>().Where(x => !x.IsDeleted).Select(x => x.Id).ToListAsync(ct);
            subjects = subjects.Where(s => links.Where(l => l.SubjectId == s.Id && known.Contains(l.ExamId)).ToList() is var own
                                           && (own.Count == 0 || own.Any(l => open.Contains(l.ExamId)))).ToList();
        }

        var subjectNames = subjects.ToDictionary(x => x.Id, x => x.Name);
        var examRows = exams.Select(e => (object)new
        {
            e.Id, e.Code, e.Name, e.Description, e.CombinedDurationMinutes, e.MaxSubjectsPerMock, e.SortOrder, e.IsActive,
            subjects = links.Where(l => l.ExamId == e.Id && subjectNames.ContainsKey(l.SubjectId))
                .OrderByDescending(l => l.IsCompulsory).ThenBy(l => subjectNames[l.SubjectId])
                .Select(l => new
                {
                    l.SubjectId, name = subjectNames[l.SubjectId], l.QuestionCount, l.DurationMinutes, l.IsCompulsory,
                    available = Shown(Available(l.SubjectId, e.Id, null), l.QuestionCount),
                }).ToList(),
        }).ToList();
        var subjectRows = subjects.Select(s => (object)new
        {
            s.Id, s.Name, s.Code, s.SortOrder, s.IsActive,
            available = Shown(Available(s.Id, null, null), 1),
            topics = topics.Where(t => t.SubjectId == s.Id).Select(t => new { t.Id, t.Name, available = Shown(Available(s.Id, null, t.Id), 1) }).ToList(),
        }).ToList();
        return (examRows, subjectRows);
    }

    /// <summary>The first time Edu is opened, adds Nigeria's main exams and subjects (the admin can change them all).</summary>
    internal async Task EnsureCatalogueAsync(CancellationToken ct)
    {
        if (_seeded) return;
        await SeedLock.WaitAsync(ct);
        try
        {
            if (_seeded) return;
            if (await unitOfWork.Query<EduExam>().AnyAsync(ct)) { await AddInternationalExamsAsync(ct); _seeded = true; return; }

            var now = DateTime.UtcNow;
            string[][] subjectSeed =
            [
                ["English Language", "ENG"], ["Mathematics", "MTH"], ["Physics", "PHY"], ["Chemistry", "CHM"], ["Biology", "BIO"],
                ["Economics", "ECO"], ["Government", "GOV"], ["Literature in English", "LIT"], ["Geography", "GEO"], ["Commerce", "COM"],
                ["Financial Accounting", "ACC"], ["Agricultural Science", "AGR"], ["Civic Education", "CVE"], ["Christian Religious Studies", "CRS"],
                ["Islamic Religious Studies", "IRS"], ["Further Mathematics", "FMT"], ["Computer Studies", "CMP"],
                ["Basic Science", "BSC"], ["Basic Technology", "BTE"], ["Social Studies", "SST"],
            ];
            var subjects = new Dictionary<string, EduSubject>();
            for (var i = 0; i < subjectSeed.Length; i++)
            {
                var s = new EduSubject { Name = subjectSeed[i][0], Code = subjectSeed[i][1], SortOrder = i, IsActive = true, CreatedBy = "edu-seed", DateCreated = now };
                await unitOfWork.CreateAsync(s, ct);
                subjects[subjectSeed[i][1]] = s;
            }
            await unitOfWork.SaveChangesAsync(ct);

            string[] senior = ["ENG", "MTH", "PHY", "CHM", "BIO", "ECO", "GOV", "LIT", "GEO", "COM", "ACC", "AGR", "CVE", "CRS", "IRS", "FMT", "CMP"];
            string[] utme = ["ENG", "MTH", "PHY", "CHM", "BIO", "ECO", "GOV", "LIT", "GEO", "COM", "ACC", "AGR", "CRS", "IRS", "CMP"];
            string[] junior = ["ENG", "MTH", "BSC", "BTE", "SST", "CVE", "CRS", "IRS", "AGR", "CMP"];
            string[] technical = ["ENG", "MTH", "PHY", "CHM", "BIO", "ECO", "COM", "ACC", "AGR", "CVE", "CMP"];
            var exams = new (string Code, string Name, string Description, int Combined, int Max, string[] Subjects, int Questions, int Minutes)[]
            {
                ("WAEC", "WAEC (WASSCE)", "West African Senior School Certificate Examination: objective papers.", 0, 1, senior, 50, 60),
                ("NECO", "NECO (SSCE)", "National Examinations Council Senior School Certificate Examination: objective papers.", 0, 1, senior, 60, 60),
                ("JAMB", "JAMB UTME", "Unified Tertiary Matriculation Examination: Use of English plus three subjects in 2 hours.", 120, 4, utme, 40, 30),
                ("GCE", "WAEC GCE", "WAEC's General Certificate Examination for private candidates.", 0, 1, senior, 50, 60),
                ("NABTEB", "NABTEB", "National Business and Technical Examinations Board.", 0, 1, technical, 50, 60),
                ("BECE", "BECE (Junior WAEC)", "Basic Education Certificate Examination for JSS 3.", 0, 1, junior, 50, 45),
            };
            var order = 0;
            foreach (var x in exams)
            {
                var exam = new EduExam
                {
                    Code = x.Code, Name = x.Name, Description = x.Description, CombinedDurationMinutes = x.Combined,
                    MaxSubjectsPerMock = x.Max, SortOrder = order++, IsActive = true, CreatedBy = "edu-seed", DateCreated = now
                };
                await unitOfWork.CreateAsync(exam, ct);
                await unitOfWork.SaveChangesAsync(ct);
                foreach (var code in x.Subjects)
                {
                    var isEnglishInUtme = x.Code == "JAMB" && code == "ENG";
                    await unitOfWork.CreateAsync(new EduExamSubject
                    {
                        ExamId = exam.Id, SubjectId = subjects[code].Id,
                        QuestionCount = isEnglishInUtme ? 60 : x.Questions, DurationMinutes = x.Minutes,
                        IsCompulsory = isEnglishInUtme, IsActive = true, CreatedBy = "edu-seed", DateCreated = now
                    }, ct);
                }
            }

            var topicSeed = new Dictionary<string, string[]>
            {
                ["MTH"] = ["Number bases", "Indices and logarithms", "Algebra", "Sets", "Geometry", "Trigonometry", "Statistics", "Probability", "Calculus"],
                ["ENG"] = ["Comprehension", "Lexis and structure", "Oral English", "Summary", "Synonyms and antonyms"],
                ["PHY"] = ["Mechanics", "Heat", "Waves", "Electricity", "Modern physics"],
                ["CHM"] = ["Atomic structure", "Chemical bonding", "Stoichiometry", "Organic chemistry", "Electrolysis"],
                ["BIO"] = ["Cell biology", "Genetics", "Ecology", "Evolution", "Human physiology"],
            };
            foreach (var (code, names) in topicSeed)
                for (var i = 0; i < names.Length; i++)
                    await unitOfWork.CreateAsync(new EduTopic
                    {
                        SubjectId = subjects[code].Id, Name = names[i], SortOrder = i, IsActive = true, CreatedBy = "edu-seed", DateCreated = now
                    }, ct);
            await unitOfWork.SaveChangesAsync(ct);
            await AddInternationalExamsAsync(ct);
            _seeded = true;
        }
        finally { SeedLock.Release(); }
    }

    // ---------------------------------------------------------------- me

    public async Task<ApiResponse<object>> MeAsync(long userId, CancellationToken ct)
    {
        await EnsureCatalogueAsync(ct);
        var ctx = await CtxAsync(userId, ct);
        if (ctx is null) return Fail(StatusCodes.Status401Unauthorized, "Sign in again", "NoUser");
        var cfg = ctx.Config;
        var (plan, limits) = PlanFor(cfg, ctx.Profile);
        var (questionsToday, mocksToday) = await UsageTodayAsync(userId, ct);
        var children = ctx.Profile?.IsParent == true
            ? await unitOfWork.Query<EduParentLink>().CountAsync(x => x.ParentUserId == userId && !x.IsDeleted, ct) : 0;
        var parents = await unitOfWork.Query<EduParentLink>().CountAsync(x => x.StudentUserId == userId && !x.IsDeleted, ct);
        var courses = await unitOfWork.Query<EduEnrollment>().CountAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        var (messaged, unreadMessages) = await MyMessageCountsAsync(userId, ct);
        var organisations = await MyOrganisationsAsync(userId, ct);
        return Ok(new
        {
            enabled = cfg.Enabled,
            user = new { ctx.User.Id, ctx.User.FullName, email = ctx.User.EmailAddress },
            profile = ctx.Profile is { } p ? new
            {
                p.IsStudent, p.IsParent, p.IsSuspended, p.SuspendedReason,
                targetExamIds = Read<List<long>>(p.TargetExamIdsJson) ?? [],
                subjectIds = Read<List<long>>(p.SubjectIdsJson) ?? [],
                parentLinkCode = p.ParentLinkCode,
                p.Country,
                emails = EmailSettings(p),
            } : null,
            tutor = ctx.Tutor is { } t ? new
            {
                t.Status, t.DisplayName, t.Bio, t.Qualifications, t.Country,
                // The note on a suspension is for AutVent's records; only a turned-down application is told why.
                reviewNote = t.Status == EduTutorStatus.Rejected ? t.ReviewNote : null,
                subjectIds = Read<List<long>>(t.SubjectIdsJson) ?? [],
            } : null,
            signup = new { student = cfg.StudentSignupOpen, tutor = cfg.TutorSignupOpen },
            features = cfg.Features,
            tutorRules = cfg.Tutors,
            courseFees = (await GetEarningsSettingsAsync(ct)).CourseFees,
            plan = new
            {
                code = plan?.Code, name = plan?.Name ?? "Free", expiresAtUtc = plan is null ? null : ctx.Profile?.PlanExpiresAtUtc,
                limits,
            },
            usage = new { questionsToday, mocksToday },
            trial = FreeTrialEndsAt(cfg, ctx.Profile) is { } trialEnds
                ? new { days = cfg.FreeTrialDays, endsAtUtc = (DateTime?)trialEnds, ended = trialEnds <= DateTime.UtcNow, daysLeft = Math.Max(0, (int)Math.Ceiling((trialEnds - DateTime.UtcNow).TotalDays)) }
                : null,
            paidPlansEnabled = cfg.PaidPlansEnabled,
            plans = cfg.PaidPlansEnabled ? cfg.Plans.Where(x => x.IsActive).ToList() : [],
            children, parents, courses,
            organisations,
            organisationNotices = await NoticeCountsAsync(userId, ct),
            messages = new { any = messaged, unread = unreadMessages },
            // Only here, never in the public catalogue: anyone with the link can join.
            whatsAppGroupLink = cfg.WhatsAppGroupLink is { Length: > 0 } group ? group : null,
        });
    }

    public async Task<ApiResponse<object>> SaveProfileAsync(long userId, SaveEduProfileRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (ctx!.Profile is null && !ctx.Config.StudentSignupOpen && r.IsStudent)
            return Fail(StatusCodes.Status403Forbidden, "New student sign-ups are paused right now", "SignupClosed");
        if (r.IsParent && !ctx.Config.Features.ParentAccess && ctx.Profile?.IsParent != true)
            return Feature(false, "Parent access")!;

        var examIds = await ValidIdsAsync<EduExam>(r.TargetExamIds, ct);
        var subjectIds = await ValidIdsAsync<EduSubject>(r.SubjectIds, ct);
        var country = CountryCode(r.Country) ?? ctx.Profile?.Country;
        if (country is null) return Bad("Choose your country");
        var p = ctx.Profile;
        var isNew = p is null;
        p ??= NewProfile(ctx.User);
        p.Country = country;
        p.IsStudent = r.IsStudent;
        p.IsParent = r.IsParent;
        p.TargetExamIdsJson = Write(examIds);
        p.SubjectIdsJson = Write(subjectIds);
        p.FullName = ctx.User.FullName;
        p.DateUpdated = DateTime.UtcNow;
        if (isNew) await unitOfWork.CreateAsync(p, ct); else unitOfWork.Update(p);
        await unitOfWork.SaveChangesAsync(ct);
        // A tutor who applied first already had their welcome.
        if (isNew && ctx.Tutor is null && (p.IsStudent || p.IsParent))
            QueueWelcome(ctx.User, p.IsStudent && p.IsParent ? EmailTemplates.EduWelcomeRole.StudentAndParent
                : p.IsParent ? EmailTemplates.EduWelcomeRole.Parent : EmailTemplates.EduWelcomeRole.Student, false);
        return Ok(new { saved = true }, "Saved");
    }

    private async Task<List<long>> ValidIdsAsync<T>(List<long>? ids, CancellationToken ct) where T : BaseEntity
    {
        if (ids is null || ids.Count == 0) return [];
        var distinct = ids.Distinct().Take(40).ToList();
        return await unitOfWork.Query<T>().Where(x => distinct.Contains(x.Id) && !x.IsDeleted).Select(x => x.Id).ToListAsync(ct);
    }

    // ---------------------------------------------------------------- parents

    /// <summary>A student's code for parents. A new code each call; the old one stops working.</summary>
    public async Task<ApiResponse<object>> NewParentCodeAsync(long userId, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.ParentAccess, "Parent access") is { } off) return off;
        var p = await EnsureStudentAsync(ctx, ct);
        string code;
        do code = RandomCode(8);
        while (await unitOfWork.Query<EduProfile>().AnyAsync(x => x.ParentLinkCode == code, ct));
        p.ParentLinkCode = code;
        p.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(p);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { code }, "Give this code to your parent or guardian");
    }

    public async Task<ApiResponse<object>> LinkChildAsync(long userId, LinkEduChildRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.ParentAccess, "Parent access") is { } off) return off;
        var code = (r.Code ?? "").Trim().ToUpperInvariant();
        if (code.Length < 4) return Bad("Enter the code from your child's AutVent Edu account");
        var child = await unitOfWork.Query<EduProfile>().FirstOrDefaultAsync(x => x.ParentLinkCode == code && !x.IsDeleted, ct);
        if (child is null) return Fail(StatusCodes.Status404NotFound, "That code didn't match a student. Ask them for a fresh one.", "NotFound");
        if (child.UserId == userId) return Bad("That's your own code");

        var parent = ctx.Profile;
        if (parent is null)
        {
            parent = NewProfile(ctx.User);
            parent.IsParent = true;
            await unitOfWork.CreateAsync(parent, ct);
        }
        else if (!parent.IsParent)
        {
            parent.IsParent = true;
            parent.DateUpdated = DateTime.UtcNow;
            unitOfWork.Update(parent);
        }
        var exists = await unitOfWork.Query<EduParentLink>().AnyAsync(x => x.ParentUserId == userId && x.StudentUserId == child.UserId && !x.IsDeleted, ct);
        if (!exists)
            await unitOfWork.CreateAsync(new EduParentLink
            {
                ParentUserId = userId, StudentUserId = child.UserId, IsActive = true, CreatedBy = userId.ToString(), DateCreated = DateTime.UtcNow
            }, ct);
        // One use per code, so a code shared too widely can't be reused.
        child.ParentLinkCode = null;
        unitOfWork.Update(child);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { studentName = child.FullName }, $"You're now following {child.FullName}");
    }

    public async Task<ApiResponse<object>> ChildrenAsync(long userId, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.ParentAccess, "Parent access") is { } off) return off;
        var ids = await unitOfWork.Query<EduParentLink>().Where(x => x.ParentUserId == userId && !x.IsDeleted)
            .Select(x => x.StudentUserId).ToListAsync(ct);
        var names = await unitOfWork.Query<EduProfile>().Where(x => ids.Contains(x.UserId))
            .Select(x => new { x.UserId, x.FullName }).ToDictionaryAsync(x => x.UserId, x => x.FullName, ct);
        var certificates = (await unitOfWork.Query<EduCertificate>().Where(x => ids.Contains(x.UserId) && !x.IsDeleted)
            .OrderByDescending(x => x.IssuedAtUtc)
            .Select(x => new { x.UserId, x.Code, x.CourseTitle, x.TutorName, x.ScorePercent, x.IssuedAtUtc, x.RevokedAtUtc }).ToListAsync(ct))
            .ToLookup(x => x.UserId, x => new { x.Code, x.CourseTitle, x.TutorName, x.ScorePercent, x.IssuedAtUtc, x.RevokedAtUtc });
        var profiles = await unitOfWork.Query<EduProfile>().AsNoTracking().Where(x => ids.Contains(x.UserId) && !x.IsDeleted).ToDictionaryAsync(x => x.UserId, ct);
        var cfg = ctx.Config;
        var children = new List<object>();
        foreach (var id in ids)
        {
            var p = profiles.GetValueOrDefault(id);
            var (plan, _) = PlanFor(cfg, p);
            var trialEnds = FreeTrialEndsAt(cfg, p);
            children.Add(new
            {
                userId = id, name = names.GetValueOrDefault(id) ?? "Student", progress = await ProgressDataAsync(id, ct), certificates = certificates[id],
                plan = new { name = plan?.Name ?? "Free", expiresAtUtc = plan is null ? null : p?.PlanExpiresAtUtc },
                trial = trialEnds is { } t ? new { endsAtUtc = t, ended = t <= DateTime.UtcNow } : null,
            });
        }
        var plans = cfg.PaidPlansEnabled ? cfg.Plans.Where(x => x.IsActive).ToList() : [];
        return Ok(new { children, plans });
    }

    public async Task<ApiResponse<object>> UnlinkChildAsync(long userId, long studentUserId, CancellationToken ct)
    {
        var link = await unitOfWork.Query<EduParentLink>()
            .FirstOrDefaultAsync(x => x.ParentUserId == userId && x.StudentUserId == studentUserId && !x.IsDeleted, ct);
        if (link is null) return NotFound("Child");
        link.IsDeleted = true;
        link.DateDeleted = DateTime.UtcNow;
        unitOfWork.Update(link);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { removed = true }, "Removed");
    }

    /// <summary>Who follows this student (shown to the student, who can remove a parent).</summary>
    public async Task<ApiResponse<object>> MyParentsAsync(long userId, CancellationToken ct)
    {
        var rows = await unitOfWork.Query<EduParentLink>().Where(x => x.StudentUserId == userId && !x.IsDeleted)
            .Join(unitOfWork.Query<User>(), l => l.ParentUserId, u => u.Id, (l, u) => new { userId = u.Id, name = u.FullName, since = l.DateCreated })
            .ToListAsync(ct);
        return Ok(new { parents = rows });
    }

    public async Task<ApiResponse<object>> RemoveParentAsync(long userId, long parentUserId, CancellationToken ct)
    {
        var link = await unitOfWork.Query<EduParentLink>()
            .FirstOrDefaultAsync(x => x.StudentUserId == userId && x.ParentUserId == parentUserId && !x.IsDeleted, ct);
        if (link is null) return NotFound("Parent");
        link.IsDeleted = true;
        link.DateDeleted = DateTime.UtcNow;
        unitOfWork.Update(link);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { removed = true }, "Removed");
    }

    // ---------------------------------------------------------------- helpers

    internal static ApiResponse<object> Ok(object data, string message = "OK") => ApiResponse<object>.Ok(data, message);
    internal static ApiResponse<object> Fail(int status, string message, string code) =>
        ApiResponse<object>.Failed(status, message, [new ApiError(code, message, null)]);
    internal static ApiResponse<object> Bad(string message) => Fail(StatusCodes.Status400BadRequest, message, "Invalid");
    internal static ApiResponse<object> NotFound(string label) => Fail(StatusCodes.Status404NotFound, $"{label} not found", "NotFound");

    internal static T? Read<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return default;
        try { return JsonSerializer.Deserialize<T>(json, Json); }
        catch (JsonException) { return default; }
    }

    internal static string Write<T>(T value) => JsonSerializer.Serialize(value, Json);

    internal static string? Clip(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        return v.Length > max ? v[..max] : v;
    }

    /// <summary>Upper-case letters and digits without look-alikes (no 0/O, 1/I).</summary>
    internal static string RandomCode(int length)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var bytes = RandomNumberGenerator.GetBytes(length);
        return new string(bytes.Select(b => alphabet[b % alphabet.Length]).ToArray());
    }

    /// <summary>
    /// The welcome email, sent once when someone first sets up Edu. Queued, so a slow or failing
    /// email provider never holds up or undoes the sign-up.
    /// </summary>
    internal void QueueWelcome(User user, EmailTemplates.EduWelcomeRole role, bool tutorNeedsReview)
    {
        if (string.IsNullOrWhiteSpace(user.EmailAddress)) return;
        try
        {
            emailQueue.Enqueue(EmailTemplates.EduWelcome(user.EmailAddress, user.FullName, role, tutorNeedsReview, EduBase(), emailOptions));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Edu welcome email for user {UserId} could not be queued.", user.Id);
        }
    }

    internal string EduBase() => EduLinks.Base(configuration, appOptions.Value.FrontendBaseUrl);

    internal static string Tags(IEnumerable<long>? examIds)
    {
        var ids = examIds?.Distinct().OrderBy(x => x).ToList() ?? [];
        return ids.Count == 0 ? string.Empty : "|" + string.Join("|", ids) + "|";
    }

    internal static List<long> ParseTags(string? tags) =>
        string.IsNullOrEmpty(tags) ? [] : tags.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToList();
}
