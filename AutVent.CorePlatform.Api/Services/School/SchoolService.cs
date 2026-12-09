using System.Security.Cryptography;
using System.Text.Json;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Payments;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services.School;

public static class SchoolPermissions
{
    public const string View = "school.view";
    public const string Manage = "school.manage";
    public const string Teach = "school.teach";
    public const string Approve = "school.approve";
    public const string Fees = "school.fees";
    public const string Payroll = "school.payroll";
}

/// <summary>Who is acting, in which school, with what they're allowed to do.</summary>
public sealed record SchoolCtx(
    Business Business,
    SchoolProfile Profile,
    long UserId,
    string UserName,
    bool IsOwner,
    Staff? Staff,
    string RoleName,
    IReadOnlySet<string> Permissions)
{
    public long BusinessId => Business.Id;
    public bool Can(string permission) => IsOwner || Permissions.Contains(permission);
    public bool IsAdmin => IsOwner || Permissions.Contains(SchoolPermissions.Manage);
}

/// <summary>AutVent's cut of online school-fee payments: min(FeeCapNaira, amount × FeePercent / 100).</summary>
public sealed class SchoolOptions
{
    public const string SectionName = "Schools";
    public decimal FeePercent { get; init; } = 1.0m;
    /// <summary>0 means no cap.</summary>
    public decimal FeeCapNaira { get; init; } = 2000m;
    public string PaystackFeeBearer { get; init; } = "subaccount";
}

/// <summary>
/// Everything a School workspace does: setup, classes and subjects, students and parents, curriculum,
/// assessments and marking, report cards, tutorials, approvals, fees and payroll.
/// </summary>
public sealed partial class SchoolService(
    IUnitOfWork unitOfWork,
    IPermissionAccessService access,
    IPaystackClient paystack,
    IOptions<SchoolOptions> schoolOptions,
    IOptions<AppOptions> appOptions,
    ILogger<SchoolService> logger)
{
    private const string SystemActor = "school";

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static readonly string[] FeatureKeys =
    [
        "parentPortal", "studentPortal", "onlineFees", "payroll", "tutorials", "practice",
        "staffExams", "curriculum", "reportCards", "messaging", "approvals"
    ];

    public static readonly string[] ApprovalItemTypes =
        ["assessment", "curriculum", "question", "tutorial", "reportCard", "payroll", "promotion"];

    public static readonly string[] InstitutionTypes =
    [
        "Nursery", "Primary", "Secondary", "NurseryPrimary", "PrimarySecondary", "Tertiary",
        "TutorialCentre", "Vocational", "Other"
    ];

    // ---------------------------------------------------------------- context

    internal async Task<(SchoolCtx Ctx, ApiResponse<object>? Error)> CtxAsync(
        long userId, string? permission, CancellationToken ct)
    {
        var business = await access.ResolveBusinessAsync(userId, ct);
        if (business is null)
            return (null!, Fail(StatusCodes.Status404NotFound, "No school workspace found for this account", "NoWorkspace"));
        if (business.OrganizationType != OrganizationType.School)
            return (null!, Fail(StatusCodes.Status400BadRequest, "This workspace isn't a school", "NotASchool"));

        var profile = await EnsureProfileAsync(business, ct);
        var isOwner = business.UserId == userId;
        var staff = isOwner
            ? null
            : await unitOfWork.Query<Staff>().Include(x => x.Role)
                .FirstOrDefaultAsync(x => x.UserId == userId && x.BusinessId == business.Id && !x.IsDeleted && x.IsActive, ct);
        var permissions = (await access.GetPermissionNamesAsync(userId, ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var userName = await unitOfWork.Query<User>().Where(x => x.Id == userId).Select(x => x.FullName).FirstOrDefaultAsync(ct) ?? "";
        var ctx = new SchoolCtx(business, profile, userId, userName, isOwner, staff, isOwner ? "Owner" : staff?.Role?.Name ?? "", permissions);

        if (permission is not null && !ctx.Can(permission))
            return (null!, Fail(StatusCodes.Status403Forbidden, "You don't have access to this part of the school", "PermissionDenied"));
        return (ctx, null);
    }

    /// <summary>Feature on for this school: switched on by the school and not locked off by AutVent.</summary>
    internal static bool FeatureOn(SchoolProfile profile, string feature)
    {
        var locked = Read<List<string>>(profile.AdminLockedFeaturesJson) ?? [];
        if (locked.Contains(feature, StringComparer.OrdinalIgnoreCase)) return false;
        var features = Read<Dictionary<string, bool>>(profile.FeaturesJson) ?? [];
        return !features.TryGetValue(feature, out var on) || on;
    }

    internal static ApiResponse<object>? RequireFeature(SchoolProfile profile, string feature, string label) =>
        FeatureOn(profile, feature)
            ? null
            : Fail(StatusCodes.Status403Forbidden, $"{label} is switched off for this school", "FeatureOff");

    // ---------------------------------------------------------------- setup

    internal async Task<SchoolProfile> EnsureProfileAsync(Business business, CancellationToken ct)
    {
        var profile = await unitOfWork.Query<SchoolProfile>().FirstOrDefaultAsync(x => x.BusinessId == business.Id && !x.IsDeleted, ct);
        if (profile is not null) return profile;

        var now = DateTime.UtcNow;
        profile = new SchoolProfile
        {
            BusinessId = business.Id,
            InstitutionType = "Secondary",
            TermLabel = "Term",
            TermsPerSession = 3,
            CurrentSession = DefaultSession(now),
            CurrentTerm = 1,
            ClassLevelsJson = Write(DefaultLevels("Secondary")),
            GradingScaleJson = Write(DefaultGrades()),
            AssessmentWeightsJson = Write(new Dictionary<string, decimal> { ["ca"] = 40, ["exam"] = 60 }),
            FeaturesJson = Write(FeatureKeys.ToDictionary(x => x, _ => true)),
            ApprovalChainsJson = Write(DefaultChains()),
            AdminLockedFeaturesJson = "[]",
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };
        await unitOfWork.CreateAsync(profile, ct);

        if (!await unitOfWork.Query<SchoolCampus>().AnyAsync(x => x.BusinessId == business.Id && !x.IsDeleted, ct))
        {
            await unitOfWork.CreateAsync(new SchoolCampus
            {
                BusinessId = business.Id,
                Name = "Main campus",
                Address = business.Address,
                IsMain = true,
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = now
            }, ct);
        }

        await unitOfWork.SaveChangesAsync(ct);
        await EnsureRolesAsync(business.Id, ct);
        return profile;
    }

    /// <summary>The school's own roles. Teachers and other staff are invited with one of these.</summary>
    private static readonly (string Name, string Description, string[] Permissions, string[]? Modules)[] SchoolRoles =
    [
        ("School Admin", "Runs the school: setup, people, money and approvals",
            [SchoolPermissions.View, SchoolPermissions.Manage, SchoolPermissions.Teach, SchoolPermissions.Approve, SchoolPermissions.Fees, SchoolPermissions.Payroll,
             "staff.view", "staff.manage", "settings.access", "reports.view", "org.view", "dashboard.view"], null),
        ("Principal", "Oversees teaching and signs off results, payroll and promotions",
            [SchoolPermissions.View, SchoolPermissions.Manage, SchoolPermissions.Teach, SchoolPermissions.Approve, SchoolPermissions.Payroll,
             "staff.view", "reports.view", "org.view", "dashboard.view"], null),
        ("Head of Department", "Leads a department and approves its teachers' work",
            [SchoolPermissions.View, SchoolPermissions.Teach, SchoolPermissions.Approve, "staff.view", "org.view", "dashboard.view"],
            ["overview", "students", "classes", "curriculum", "assessments", "questions", "results", "tutorials", "approvals", "messages", "mywork"]),
        ("Teacher", "Teaches classes: curriculum, tests, marking, tutorials and parents' messages",
            [SchoolPermissions.View, SchoolPermissions.Teach, "org.view", "dashboard.view"],
            ["overview", "students", "classes", "curriculum", "assessments", "questions", "results", "tutorials", "messages", "mywork"]),
        ("Bursar", "Handles school fees and payroll",
            [SchoolPermissions.View, SchoolPermissions.Fees, SchoolPermissions.Payroll, "org.view", "dashboard.view"],
            ["overview", "students", "fees", "payroll", "approvals", "mywork"]),
    ];

    private async Task EnsureRolesAsync(long businessId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var permissionIds = await unitOfWork.Query<Permission>()
            .Where(x => x.IsActive && !x.IsDeleted)
            .Select(x => new { x.Id, x.Name })
            .ToListAsync(ct);
        var byName = permissionIds.ToDictionary(x => x.Name, x => x.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var (name, description, permissions, modules) in SchoolRoles)
        {
            var exists = await unitOfWork.Query<Role>()
                .AnyAsync(x => x.BusinessId == businessId && !x.IsDeleted && x.Name.ToLower() == name.ToLower(), ct);
            if (exists) continue;

            var role = new Role
            {
                BusinessId = businessId,
                Name = name,
                Description = description,
                IsDefault = false,
                AllowedModulesJson = modules is null ? null : JsonSerializer.Serialize(modules),
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = now,
                RolePermissions = permissions
                    .Where(byName.ContainsKey)
                    .Select(p => new RolePermission { PermissionId = byName[p], IsActive = true, CreatedBy = SystemActor, DateCreated = now })
                    .ToList()
            };
            await unitOfWork.CreateAsync(role, ct);
        }
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<ApiResponse<object>> GetSettingsAsync(long userId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        return Ok(MapSettings(ctx));
    }

    internal object MapSettings(SchoolCtx ctx)
    {
        var p = ctx.Profile;
        var features = Read<Dictionary<string, bool>>(p.FeaturesJson) ?? [];
        var locked = Read<List<string>>(p.AdminLockedFeaturesJson) ?? [];
        return new
        {
            schoolName = ctx.Business.BusinessName,
            p.InstitutionType,
            p.TermLabel,
            p.TermsPerSession,
            p.CurrentSession,
            p.CurrentTerm,
            classLevels = Read<List<string>>(p.ClassLevelsJson) ?? [],
            gradingScale = Read<List<SchoolGradeBand>>(p.GradingScaleJson) ?? [],
            weights = Read<Dictionary<string, decimal>>(p.AssessmentWeightsJson) ?? [],
            features = FeatureKeys.ToDictionary(k => k, k => !features.TryGetValue(k, out var on) || on),
            effectiveFeatures = FeatureKeys.ToDictionary(k => k, k => FeatureOn(p, k)),
            lockedFeatures = locked,
            approvalChains = Chains(p),
            p.IsConfigured,
            institutionTypes = InstitutionTypes,
            featureKeys = FeatureKeys,
            approvalItemTypes = ApprovalItemTypes,
            approverRoles = new[] { "HOD", "Principal", "School Admin", "Bursar", "Vice Principal" },
            me = new
            {
                ctx.UserId,
                name = ctx.UserName,
                role = ctx.RoleName,
                staffId = ctx.Staff?.Id,
                ctx.IsOwner,
                isAdmin = ctx.IsAdmin,
                canTeach = ctx.Can(SchoolPermissions.Teach),
                canApprove = ctx.Can(SchoolPermissions.Approve),
                canFees = ctx.Can(SchoolPermissions.Fees),
                canPayroll = ctx.Can(SchoolPermissions.Payroll),
            },
            settlement = new
            {
                hasAccount = !string.IsNullOrEmpty(ctx.Business.PaystackSubaccountCode),
                bankName = ctx.Business.ShopSettlementBankName,
                accountName = ctx.Business.ShopSettlementAccountName,
            },
            feePercent = FeePercent(p),
        };
    }

    public async Task<ApiResponse<object>> SaveSettingsAsync(long userId, SaveSchoolSettingsRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Manage, ct);
        if (error is not null) return error;
        var p = ctx.Profile;
        var typeChanged = false;

        if (r.InstitutionType is { } type)
        {
            if (!InstitutionTypes.Contains(type)) return Bad("Pick a valid institution type");
            typeChanged = !string.Equals(type, p.InstitutionType, StringComparison.Ordinal);
            p.InstitutionType = type;
        }
        if (r.TermLabel is { } label) p.TermLabel = Clip(label, 30) ?? "Term";
        if (r.TermsPerSession is { } terms)
        {
            if (terms is < 1 or > 6) return Bad("Terms per session must be between 1 and 6");
            p.TermsPerSession = terms;
        }
        if (r.CurrentSession is { } session) p.CurrentSession = Clip(session, 30) ?? p.CurrentSession;
        if (r.CurrentTerm is { } term)
        {
            if (term < 1 || term > p.TermsPerSession) return Bad($"Current {p.TermLabel.ToLower()} must be between 1 and {p.TermsPerSession}");
            p.CurrentTerm = term;
        }
        if (r.ClassLevels is not null)
            p.ClassLevelsJson = Write(r.ClassLevels.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().Take(40).ToList());
        else if (typeChanged)
            p.ClassLevelsJson = Write(DefaultLevels(p.InstitutionType));
        if (r.GradingScale is not null)
        {
            if (r.GradingScale.Any(g => string.IsNullOrWhiteSpace(g.Grade) || g.Min > g.Max || g.Min < 0 || g.Max > 100))
                return Bad("Each grade needs a name and a range between 0 and 100");
            p.GradingScaleJson = Write(r.GradingScale.OrderByDescending(g => g.Min).ToList());
        }
        if (r.CaWeight is not null || r.ExamWeight is not null)
        {
            var ca = r.CaWeight ?? 40;
            var exam = r.ExamWeight ?? 60;
            if (ca < 0 || exam < 0 || ca + exam != 100) return Bad("CA and exam weights must add up to 100");
            p.AssessmentWeightsJson = Write(new Dictionary<string, decimal> { ["ca"] = ca, ["exam"] = exam });
        }
        if (r.Features is not null)
        {
            var current = Read<Dictionary<string, bool>>(p.FeaturesJson) ?? [];
            foreach (var (key, on) in r.Features)
                if (FeatureKeys.Contains(key)) current[key] = on;
            p.FeaturesJson = Write(current);
        }
        if (r.ApprovalChains is not null)
        {
            var chains = Chains(p);
            foreach (var (key, roles) in r.ApprovalChains)
            {
                if (!ApprovalItemTypes.Contains(key)) continue;
                chains[key] = roles.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
            }
            p.ApprovalChainsJson = Write(chains);
        }

        p.IsConfigured = true;
        Touch(p, ctx);
        unitOfWork.Update(p);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(MapSettings(ctx), "School settings saved");
    }

    // ---------------------------------------------------------------- campuses, departments, subjects, classes

    public async Task<ApiResponse<object>> ListStructureAsync(long userId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        var b = ctx.BusinessId;

        var campuses = await unitOfWork.Query<SchoolCampus>().Where(x => x.BusinessId == b && !x.IsDeleted)
            .OrderByDescending(x => x.IsMain).ThenBy(x => x.Name).ToListAsync(ct);
        var departments = await unitOfWork.Query<SchoolDepartment>().Where(x => x.BusinessId == b && !x.IsDeleted).OrderBy(x => x.Name).ToListAsync(ct);
        var subjects = await unitOfWork.Query<SchoolSubject>().Where(x => x.BusinessId == b && !x.IsDeleted).OrderBy(x => x.Name).ToListAsync(ct);
        var classes = await unitOfWork.Query<SchoolClass>().Where(x => x.BusinessId == b && !x.IsDeleted).OrderBy(x => x.Level).ThenBy(x => x.Name).ToListAsync(ct);
        var classSubjects = await unitOfWork.Query<SchoolClassSubject>().Where(x => x.BusinessId == b && !x.IsDeleted).ToListAsync(ct);
        var counts = await unitOfWork.Query<SchoolStudent>().Where(x => x.BusinessId == b && !x.IsDeleted && x.Status == "Active" && x.ClassId != null)
            .GroupBy(x => x.ClassId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var staff = await StaffNamesAsync(b, ct);

        return Ok(new
        {
            campuses = campuses.Select(c => new { c.Id, c.Name, c.Address, c.IsMain }),
            departments = departments.Select(d => new { d.Id, d.Name, d.HeadStaffId, head = Name(staff, d.HeadStaffId) }),
            subjects = subjects.Select(s => new
            {
                s.Id, s.Name, s.Code, s.DepartmentId,
                department = departments.FirstOrDefault(d => d.Id == s.DepartmentId)?.Name
            }),
            classes = classes.Select(c => new
            {
                c.Id, c.Name, c.Level, c.CampusId, c.Capacity, c.FormTeacherStaffId,
                campus = campuses.FirstOrDefault(x => x.Id == c.CampusId)?.Name,
                formTeacher = Name(staff, c.FormTeacherStaffId),
                students = counts.GetValueOrDefault(c.Id),
                subjects = classSubjects.Where(cs => cs.ClassId == c.Id).Select(cs => new
                {
                    cs.Id, cs.SubjectId, cs.TeacherStaffId,
                    subject = subjects.FirstOrDefault(s => s.Id == cs.SubjectId)?.Name,
                    teacher = Name(staff, cs.TeacherStaffId)
                })
            }),
            staff = staff.Values.OrderBy(x => x.Name),
            classLevels = Read<List<string>>(ctx.Profile.ClassLevelsJson) ?? [],
        });
    }

    public async Task<ApiResponse<object>> SaveCampusAsync(long userId, long? id, SaveSchoolCampusRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Manage, ct);
        if (error is not null) return error;
        if (string.IsNullOrWhiteSpace(r.Name)) return Bad("Give the campus a name");

        SchoolCampus campus;
        if (id is null)
        {
            var count = await unitOfWork.Query<SchoolCampus>().CountAsync(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted, ct);
            var limit = await CampusLimitAsync(ctx.BusinessId, ct);
            if (limit is not null && count >= limit)
                return Fail(StatusCodes.Status403Forbidden, $"Your plan allows {limit} campus{(limit == 1 ? "" : "es")}. Upgrade to add more.", "CampusLimit");
            campus = New<SchoolCampus>(ctx);
            campus.BusinessId = ctx.BusinessId;
        }
        else
        {
            var found = await unitOfWork.Query<SchoolCampus>().FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == ctx.BusinessId && !x.IsDeleted, ct);
            if (found is null) return NotFound("Campus");
            campus = found;
            Touch(campus, ctx);
        }
        campus.Name = r.Name.Trim();
        campus.Address = Clip(r.Address, 500);
        if (r.IsMain)
        {
            var others = await unitOfWork.Query<SchoolCampus>().Where(x => x.BusinessId == ctx.BusinessId && x.IsMain && x.Id != campus.Id).ToListAsync(ct);
            foreach (var o in others) { o.IsMain = false; unitOfWork.Update(o); }
        }
        campus.IsMain = r.IsMain;
        await Upsert(campus, id is null, ct);
        return Ok(new { campus.Id }, "Campus saved");
    }

    /// <summary>Campuses use the plan's store limit (Starter 1, Growth 5, Enterprise unlimited).</summary>
    private async Task<int?> CampusLimitAsync(long businessId, CancellationToken ct) =>
        await unitOfWork.Query<BusinessSubscription>()
            .Where(x => x.BusinessId == businessId && !x.IsDeleted)
            .OrderByDescending(x => x.Id)
            .Select(x => x.SubscriptionPlan != null ? x.SubscriptionPlan.MaxStores : null)
            .FirstOrDefaultAsync(ct);

    public async Task<ApiResponse<object>> SaveDepartmentAsync(long userId, long? id, SaveSchoolDepartmentRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Manage, ct);
        if (error is not null) return error;
        if (string.IsNullOrWhiteSpace(r.Name)) return Bad("Give the department a name");
        if (r.HeadStaffId is { } head && !await IsStaffAsync(ctx.BusinessId, head, ct)) return Bad("Pick a member of staff as head");

        var dept = id is null ? New<SchoolDepartment>(ctx) : await Find<SchoolDepartment>(ctx, id.Value, ct);
        if (dept is null) return NotFound("Department");
        dept.BusinessId = ctx.BusinessId;
        dept.Name = r.Name.Trim();
        dept.HeadStaffId = r.HeadStaffId;
        await Upsert(dept, id is null, ct);
        return Ok(new { dept.Id }, "Department saved");
    }

    public async Task<ApiResponse<object>> SaveSubjectAsync(long userId, long? id, SaveSchoolSubjectRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Manage, ct);
        if (error is not null) return error;
        if (string.IsNullOrWhiteSpace(r.Name)) return Bad("Give the subject a name");
        if (r.DepartmentId is { } d && await Find<SchoolDepartment>(ctx, d, ct) is null) return Bad("Pick a valid department");

        var subject = id is null ? New<SchoolSubject>(ctx) : await Find<SchoolSubject>(ctx, id.Value, ct);
        if (subject is null) return NotFound("Subject");
        subject.BusinessId = ctx.BusinessId;
        subject.Name = r.Name.Trim();
        subject.Code = Clip(r.Code, 20);
        subject.DepartmentId = r.DepartmentId;
        await Upsert(subject, id is null, ct);
        return Ok(new { subject.Id }, "Subject saved");
    }

    public async Task<ApiResponse<object>> SaveClassAsync(long userId, long? id, SaveSchoolClassRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Manage, ct);
        if (error is not null) return error;
        if (string.IsNullOrWhiteSpace(r.Name)) return Bad("Give the class a name");
        if (r.CampusId is { } c && await Find<SchoolCampus>(ctx, c, ct) is null) return Bad("Pick a valid campus");
        if (r.FormTeacherStaffId is { } t && !await IsStaffAsync(ctx.BusinessId, t, ct)) return Bad("Pick a member of staff as form teacher");

        var cls = id is null ? New<SchoolClass>(ctx) : await Find<SchoolClass>(ctx, id.Value, ct);
        if (cls is null) return NotFound("Class");
        cls.BusinessId = ctx.BusinessId;
        cls.Name = r.Name.Trim();
        cls.Level = Clip(r.Level, 60);
        cls.CampusId = r.CampusId ?? await MainCampusIdAsync(ctx.BusinessId, ct);
        cls.FormTeacherStaffId = r.FormTeacherStaffId;
        cls.Capacity = r.Capacity;
        await Upsert(cls, id is null, ct);
        return Ok(new { cls.Id }, "Class saved");
    }

    public async Task<ApiResponse<object>> AssignClassSubjectAsync(long userId, long classId, AssignSchoolClassSubjectRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Manage, ct);
        if (error is not null) return error;
        if (await Find<SchoolClass>(ctx, classId, ct) is null) return NotFound("Class");
        if (await Find<SchoolSubject>(ctx, r.SubjectId, ct) is null) return NotFound("Subject");
        if (r.TeacherStaffId is { } t && !await IsStaffAsync(ctx.BusinessId, t, ct)) return Bad("Pick a member of staff as teacher");

        var link = await unitOfWork.Query<SchoolClassSubject>()
            .FirstOrDefaultAsync(x => x.BusinessId == ctx.BusinessId && x.ClassId == classId && x.SubjectId == r.SubjectId && !x.IsDeleted, ct);
        var isNew = link is null;
        link ??= New<SchoolClassSubject>(ctx);
        link.BusinessId = ctx.BusinessId;
        link.ClassId = classId;
        link.SubjectId = r.SubjectId;
        link.TeacherStaffId = r.TeacherStaffId;
        await Upsert(link, isNew, ct);
        return Ok(new { link.Id }, "Subject teacher saved");
    }

    public async Task<ApiResponse<object>> DeleteStructureAsync(long userId, string kind, long id, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Manage, ct);
        if (error is not null) return error;
        BaseEntity? entity = kind switch
        {
            "campuses" => await Find<SchoolCampus>(ctx, id, ct),
            "departments" => await Find<SchoolDepartment>(ctx, id, ct),
            "subjects" => await Find<SchoolSubject>(ctx, id, ct),
            "classes" => await Find<SchoolClass>(ctx, id, ct),
            "class-subjects" => await Find<SchoolClassSubject>(ctx, id, ct),
            "fee-items" => await Find<SchoolFeeItem>(ctx, id, ct),
            _ => null
        };
        if (entity is null) return NotFound("Record");
        if (kind == "classes" && await unitOfWork.Query<SchoolStudent>().AnyAsync(x => x.ClassId == id && !x.IsDeleted && x.Status == "Active", ct))
            return Bad("Move the students out of this class first");
        if (kind == "campuses" && entity is SchoolCampus { IsMain: true })
            return Bad("Make another campus the main one before removing this one");
        SoftDelete(entity, ctx);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { id }, "Removed");
    }

    // ---------------------------------------------------------------- students and parents

    public async Task<ApiResponse<object>> ListStudentsAsync(long userId, long? classId, string? search, string? status, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;

        var q = unitOfWork.Query<SchoolStudent>().Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted);
        if (classId is not null) q = q.Where(x => x.ClassId == classId);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(x => x.FullName.ToLower().Contains(s) || (x.AdmissionNumber != null && x.AdmissionNumber.ToLower().Contains(s)));
        }
        var students = await q.OrderBy(x => x.FullName).Take(1000).ToListAsync(ct);
        var ids = students.Select(x => x.Id).ToList();
        var links = await unitOfWork.Query<SchoolStudentGuardian>().Where(x => ids.Contains(x.StudentId) && !x.IsDeleted).ToListAsync(ct);
        var guardianIds = links.Select(x => x.GuardianId).Distinct().ToList();
        var guardians = await unitOfWork.Query<SchoolGuardian>().Where(x => guardianIds.Contains(x.Id) && !x.IsDeleted).ToListAsync(ct);
        var classes = await unitOfWork.Query<SchoolClass>().Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var invites = await unitOfWork.Query<SchoolPortalInvite>()
            .Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted && x.AcceptedAtUtc == null && x.ExpiresAtUtc > DateTime.UtcNow)
            .Select(x => new { x.GuardianId, x.StudentId }).ToListAsync(ct);

        return Ok(students.Select(s => new
        {
            s.Id, s.FullName, s.AdmissionNumber, s.ClassId, s.CampusId, s.Gender, s.DateOfBirth, s.Email, s.Status,
            className = s.ClassId is { } c ? classes.GetValueOrDefault(c) : null,
            hasPortal = s.UserId != null,
            invitePending = invites.Any(i => i.StudentId == s.Id),
            guardians = links.Where(l => l.StudentId == s.Id)
                .Select(l => guardians.FirstOrDefault(g => g.Id == l.GuardianId))
                .Where(g => g is not null)
                .Select(g => new
                {
                    g!.Id, g.FullName, g.Email, g.Phone, g.Relationship,
                    hasPortal = g.UserId != null,
                    invitePending = invites.Any(i => i.GuardianId == g.Id)
                })
        }));
    }

    public async Task<ApiResponse<object>> SaveStudentAsync(long userId, long? id, SaveSchoolStudentRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Manage, ct);
        if (error is not null) return error;
        if (string.IsNullOrWhiteSpace(r.FullName)) return Bad("Enter the student's name");
        if (r.ClassId is { } c && await Find<SchoolClass>(ctx, c, ct) is null) return Bad("Pick a valid class");
        if (r.Status is { } st && st is not ("Active" or "Graduated" or "Withdrawn")) return Bad("Status must be Active, Graduated or Withdrawn");

        var student = id is null ? New<SchoolStudent>(ctx) : await Find<SchoolStudent>(ctx, id.Value, ct);
        if (student is null) return NotFound("Student");
        student.BusinessId = ctx.BusinessId;
        student.FullName = r.FullName.Trim();
        student.AdmissionNumber = Clip(r.AdmissionNumber, 60) ?? student.AdmissionNumber ?? await NextAdmissionNumberAsync(ctx, ct);
        student.ClassId = r.ClassId;
        student.CampusId = r.ClassId is { } cls
            ? await unitOfWork.Query<SchoolClass>().Where(x => x.Id == cls).Select(x => x.CampusId).FirstOrDefaultAsync(ct)
            : r.CampusId ?? student.CampusId ?? await MainCampusIdAsync(ctx.BusinessId, ct);
        student.Gender = Clip(r.Gender, 20);
        student.DateOfBirth = r.DateOfBirth;
        student.Email = Clip(r.Email?.Trim().ToLowerInvariant(), 200);
        student.Status = r.Status ?? student.Status;
        await Upsert(student, id is null, ct);

        if (id is null && r.Guardian is { } g && !string.IsNullOrWhiteSpace(g.FullName))
            await LinkGuardianInternalAsync(ctx, student.Id, null, g, ct);

        return Ok(new { student.Id, student.AdmissionNumber }, id is null ? "Student added" : "Student saved");
    }

    public async Task<ApiResponse<object>> DeleteStudentAsync(long userId, long id, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Manage, ct);
        if (error is not null) return error;
        var s = await Find<SchoolStudent>(ctx, id, ct);
        if (s is null) return NotFound("Student");
        SoftDelete(s, ctx);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { id }, "Student removed");
    }

    public async Task<ApiResponse<object>> LinkGuardianAsync(long userId, long studentId, LinkSchoolGuardianRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Manage, ct);
        if (error is not null) return error;
        if (await Find<SchoolStudent>(ctx, studentId, ct) is null) return NotFound("Student");
        if (r.GuardianId is null && (r.NewGuardian is null || string.IsNullOrWhiteSpace(r.NewGuardian.FullName)))
            return Bad("Pick a parent or enter a new one");
        var guardianId = await LinkGuardianInternalAsync(ctx, studentId, r.GuardianId, r.NewGuardian, ct);
        return guardianId is null ? NotFound("Parent") : Ok(new { guardianId }, "Parent linked");
    }

    private async Task<long?> LinkGuardianInternalAsync(SchoolCtx ctx, long studentId, long? guardianId, SaveSchoolGuardianRequest? g, CancellationToken ct)
    {
        SchoolGuardian? guardian;
        if (guardianId is not null)
        {
            guardian = await Find<SchoolGuardian>(ctx, guardianId.Value, ct);
            if (guardian is null) return null;
        }
        else
        {
            var email = g!.Email?.Trim().ToLowerInvariant();
            // A parent with several children is one record, found by email.
            guardian = string.IsNullOrEmpty(email)
                ? null
                : await unitOfWork.Query<SchoolGuardian>().FirstOrDefaultAsync(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted && x.Email == email, ct);
            if (guardian is null)
            {
                guardian = New<SchoolGuardian>(ctx);
                guardian.BusinessId = ctx.BusinessId;
                guardian.FullName = g.FullName.Trim();
                guardian.Email = Clip(email, 200);
                guardian.Phone = Clip(g.Phone, 40);
                guardian.Relationship = Clip(g.Relationship, 40);
                await unitOfWork.CreateAsync(guardian, ct);
                await unitOfWork.SaveChangesAsync(ct);
            }
        }

        var linked = await unitOfWork.Query<SchoolStudentGuardian>()
            .AnyAsync(x => x.StudentId == studentId && x.GuardianId == guardian.Id && !x.IsDeleted, ct);
        if (!linked)
        {
            var link = New<SchoolStudentGuardian>(ctx);
            link.BusinessId = ctx.BusinessId;
            link.StudentId = studentId;
            link.GuardianId = guardian.Id;
            await unitOfWork.CreateAsync(link, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }
        return guardian.Id;
    }

    public async Task<ApiResponse<object>> PromoteStudentsAsync(long userId, PromoteSchoolStudentsRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Manage, ct);
        if (error is not null) return error;
        if (await Find<SchoolClass>(ctx, r.FromClassId, ct) is null) return NotFound("Class");
        SchoolClass? to = null;
        if (r.ToClassId is { } toId && (to = await Find<SchoolClass>(ctx, toId, ct)) is null) return NotFound("Class");

        var q = unitOfWork.Query<SchoolStudent>().Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted && x.ClassId == r.FromClassId && x.Status == "Active");
        if (r.StudentIds is { Count: > 0 } ids) q = q.Where(x => ids.Contains(x.Id));
        var students = await q.ToListAsync(ct);
        foreach (var s in students)
        {
            if (to is null) { s.Status = "Graduated"; s.ClassId = null; }
            else { s.ClassId = to.Id; s.CampusId = to.CampusId; }
            Touch(s, ctx);
            unitOfWork.Update(s);
        }
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { moved = students.Count }, to is null ? $"{students.Count} students graduated" : $"{students.Count} students moved to {to.Name}");
    }

    public async Task<ApiResponse<object>> CreatePortalInviteAsync(long userId, CreateSchoolPortalInviteRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Manage, ct);
        if (error is not null) return error;

        string? email;
        string name;
        if (r.Kind == "Parent")
        {
            if (RequireFeature(ctx.Profile, "parentPortal", "The parent portal") is { } off) return off;
            var g = r.GuardianId is { } gid ? await Find<SchoolGuardian>(ctx, gid, ct) : null;
            if (g is null) return NotFound("Parent");
            email = (r.Email ?? g.Email)?.Trim().ToLowerInvariant();
            name = g.FullName;
            if (!string.IsNullOrEmpty(r.Email) && g.Email != email) { g.Email = email; unitOfWork.Update(g); }
        }
        else if (r.Kind == "Student")
        {
            if (RequireFeature(ctx.Profile, "studentPortal", "The student portal") is { } off) return off;
            var s = r.StudentId is { } sid ? await Find<SchoolStudent>(ctx, sid, ct) : null;
            if (s is null) return NotFound("Student");
            email = (r.Email ?? s.Email)?.Trim().ToLowerInvariant();
            name = s.FullName;
            if (!string.IsNullOrEmpty(r.Email) && s.Email != email) { s.Email = email; unitOfWork.Update(s); }
        }
        else return Bad("Invite a Parent or a Student");

        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@')) return Bad("Add an email address first");

        var now = DateTime.UtcNow;
        var old = await unitOfWork.Query<SchoolPortalInvite>()
            .Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted && x.AcceptedAtUtc == null &&
                        ((r.Kind == "Parent" && x.GuardianId == r.GuardianId) || (r.Kind == "Student" && x.StudentId == r.StudentId)))
            .ToListAsync(ct);
        foreach (var o in old) SoftDelete(o, ctx);

        var invite = New<SchoolPortalInvite>(ctx);
        invite.BusinessId = ctx.BusinessId;
        invite.Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        invite.EmailAddress = email;
        invite.Kind = r.Kind;
        invite.GuardianId = r.Kind == "Parent" ? r.GuardianId : null;
        invite.StudentId = r.Kind == "Student" ? r.StudentId : null;
        invite.ExpiresAtUtc = now.AddDays(14);
        await unitOfWork.CreateAsync(invite, ct);
        await unitOfWork.SaveChangesAsync(ct);

        var link = $"{FrontendBase()}/portal/invite/{invite.Token}";
        return Ok(new { link, email, name, expiresAtUtc = invite.ExpiresAtUtc },
            $"Invite ready for {name}. Share the link with them.");
    }

    // ---------------------------------------------------------------- staff

    public async Task<ApiResponse<object>> ListStaffAsync(long userId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        var b = ctx.BusinessId;
        var staff = await unitOfWork.Query<Staff>().Include(x => x.Role)
            .Where(x => x.BusinessId == b && !x.IsDeleted)
            .OrderBy(x => x.FullName).ToListAsync(ct);
        var depts = await unitOfWork.Query<SchoolDepartment>().Where(x => x.BusinessId == b && !x.IsDeleted && x.HeadStaffId != null).ToListAsync(ct);
        var teaching = await unitOfWork.Query<SchoolClassSubject>().Where(x => x.BusinessId == b && !x.IsDeleted && x.TeacherStaffId != null).ToListAsync(ct);
        var subjects = await unitOfWork.Query<SchoolSubject>().Where(x => x.BusinessId == b).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var classes = await unitOfWork.Query<SchoolClass>().Where(x => x.BusinessId == b).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var roles = await unitOfWork.Query<Role>().Where(x => x.BusinessId == b && !x.IsDeleted).Select(x => new { x.Id, x.Name }).ToListAsync(ct);

        return Ok(new
        {
            staff = staff.Select(s => new
            {
                s.Id, s.FullName, s.EmailAddress, s.PhoneNumber, s.JobTitle, s.IsActive, s.InviteStatus,
                role = s.Role?.Name, s.RoleId,
                heads = depts.Where(d => d.HeadStaffId == s.Id).Select(d => d.Name),
                teaches = teaching.Where(t => t.TeacherStaffId == s.Id)
                    .Select(t => $"{subjects.GetValueOrDefault(t.SubjectId)} · {classes.GetValueOrDefault(t.ClassId)}")
            }),
            roles
        });
    }

    // ---------------------------------------------------------------- overview

    public async Task<ApiResponse<object>> OverviewAsync(long userId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        var b = ctx.BusinessId;
        var p = ctx.Profile;

        var students = await unitOfWork.Query<SchoolStudent>().CountAsync(x => x.BusinessId == b && !x.IsDeleted && x.Status == "Active", ct);
        var staffCount = await unitOfWork.Query<Staff>().CountAsync(x => x.BusinessId == b && !x.IsDeleted && x.IsActive, ct);
        var classes = await unitOfWork.Query<SchoolClass>().CountAsync(x => x.BusinessId == b && !x.IsDeleted, ct);
        var subjects = await unitOfWork.Query<SchoolSubject>().CountAsync(x => x.BusinessId == b && !x.IsDeleted, ct);
        var campuses = await unitOfWork.Query<SchoolCampus>().CountAsync(x => x.BusinessId == b && !x.IsDeleted, ct);
        var guardians = await unitOfWork.Query<SchoolGuardian>().CountAsync(x => x.BusinessId == b && !x.IsDeleted, ct);
        var portalParents = await unitOfWork.Query<SchoolGuardian>().CountAsync(x => x.BusinessId == b && !x.IsDeleted && x.UserId != null, ct);
        var feeItems = await unitOfWork.Query<SchoolFeeItem>().CountAsync(x => x.BusinessId == b && !x.IsDeleted, ct);

        var bills = unitOfWork.Query<SchoolFeeBill>().Where(x => x.BusinessId == b && !x.IsDeleted && x.Session == p.CurrentSession && x.Term == p.CurrentTerm);
        var billed = await bills.SumAsync(x => (decimal?)x.Total, ct) ?? 0;
        var collected = await bills.SumAsync(x => (decimal?)x.AmountPaid, ct) ?? 0;
        var onlineCollected = await unitOfWork.Query<SchoolFeePayment>()
            .Where(x => x.BusinessId == b && !x.IsDeleted && x.Status == "Paid" && x.Channel == "Online")
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0;

        var inbox = await InboxItemsAsync(ctx, ct);
        var activity = await unitOfWork.Query<SchoolApprovalAction>()
            .Where(x => x.BusinessId == b && !x.IsDeleted)
            .OrderByDescending(x => x.Id).Take(12)
            .Select(x => new { x.ItemType, x.ItemId, x.Decision, x.ActorName, x.RoleName, x.Comment, at = x.DateCreated })
            .ToListAsync(ct);
        var counts = new Dictionary<string, object>();
        foreach (var t in new[] { "assessment", "curriculum", "question", "tutorial" })
        {
            counts[t] = new
            {
                draft = await CountByStatusAsync(t, b, SchoolApprovalStatus.Draft, ct),
                pending = await CountByStatusAsync(t, b, SchoolApprovalStatus.Pending, ct),
                approved = await CountByStatusAsync(t, b, SchoolApprovalStatus.Approved, ct),
            };
        }

        var now = DateTime.UtcNow;
        var upcomingTutorials = await unitOfWork.Query<SchoolTutorial>()
            .Where(x => x.BusinessId == b && !x.IsDeleted && x.Status == SchoolApprovalStatus.Approved && x.StartsAtUtc != null && x.StartsAtUtc > now.AddHours(-2))
            .OrderBy(x => x.StartsAtUtc).Take(5)
            .Select(x => new { x.Id, x.Title, x.StartsAtUtc, x.MeetingUrl })
            .ToListAsync(ct);

        var myPayslips = ctx.Staff is null
            ? []
            : await unitOfWork.Query<SchoolPayslip>()
                .Where(x => x.BusinessId == b && !x.IsDeleted && x.StaffId == ctx.Staff.Id)
                .OrderByDescending(x => x.Id).Take(6)
                .Join(unitOfWork.Query<SchoolPayrollRun>(), s => s.RunId, r => r.Id, (s, r) => new { s.Id, r.Month, s.Gross, s.Deductions, s.Net, s.Status, s.PaidAtUtc, runStatus = r.Status })
                .Where(x => x.runStatus == SchoolApprovalStatus.Approved)
                .Select(x => (object)x)
                .ToListAsync(ct);

        var settlementReady = !string.IsNullOrEmpty(ctx.Business.PaystackSubaccountCode);
        var teachers = await unitOfWork.Query<Staff>().CountAsync(x => x.BusinessId == b && !x.IsDeleted && x.Role.Name == "Teacher", ct);
        var setup = new[]
        {
            new { key = "settings", label = "Set your school type, terms and grading", done = p.IsConfigured },
            new { key = "classes", label = "Add classes", done = classes > 0 },
            new { key = "subjects", label = "Add subjects and departments", done = subjects > 0 },
            new { key = "staff", label = "Invite teachers", done = teachers > 0 },
            new { key = "students", label = "Add students and parents", done = students > 0 },
            new { key = "fees", label = "Set fees and the account they're paid into", done = feeItems > 0 && settlementReady },
        };

        return Ok(new
        {
            school = new { ctx.Business.BusinessName, p.InstitutionType, p.CurrentSession, p.CurrentTerm, p.TermLabel },
            me = new { role = ctx.RoleName, isAdmin = ctx.IsAdmin, canApprove = ctx.Can(SchoolPermissions.Approve), canFees = ctx.Can(SchoolPermissions.Fees) },
            counts = new { students, staff = staffCount, classes, subjects, campuses, guardians, portalParents },
            fees = new { billed, collected, outstanding = billed - collected, onlineCollected },
            work = counts,
            pendingApprovals = inbox.Count,
            inbox = inbox.Take(8),
            activity,
            upcomingTutorials,
            myPayslips,
            setup,
            features = FeatureKeys.ToDictionary(k => k, k => FeatureOn(p, k)),
        });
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

    internal static T New<T>(SchoolCtx ctx) where T : BaseEntity, new() =>
        new() { IsActive = true, CreatedBy = ctx.UserId.ToString(), DateCreated = DateTime.UtcNow };

    internal static void Touch(BaseEntity e, SchoolCtx ctx)
    {
        e.DateUpdated = DateTime.UtcNow;
        e.UpdatedBy = ctx.UserId.ToString();
    }

    internal void SoftDelete(BaseEntity e, SchoolCtx ctx)
    {
        e.IsDeleted = true;
        e.IsActive = false;
        e.DateDeleted = DateTime.UtcNow;
        Touch(e, ctx);
        UpdateAny(e);
    }

    /// <summary>Update by the entity's real type: the generic Update with a base type (BaseEntity, SchoolApprovable) would look for a DbSet of the base.</summary>
    internal void UpdateAny(BaseEntity e) => unitOfWork.Update((dynamic)e);

    internal async Task Upsert<T>(T entity, bool isNew, CancellationToken ct) where T : class
    {
        if (isNew) await unitOfWork.CreateAsync(entity, ct);
        else unitOfWork.Update(entity);
        await unitOfWork.SaveChangesAsync(ct);
    }

    internal Task<T?> Find<T>(SchoolCtx ctx, long id, CancellationToken ct) where T : BaseEntity =>
        unitOfWork.Query<T>().Where(x => x.Id == id && !x.IsDeleted)
            .Where(x => EF.Property<long>(x, "BusinessId") == ctx.BusinessId)
            .FirstOrDefaultAsync(ct);

    internal Task<bool> IsStaffAsync(long businessId, long staffId, CancellationToken ct) =>
        unitOfWork.Query<Staff>().AnyAsync(x => x.Id == staffId && x.BusinessId == businessId && !x.IsDeleted, ct);

    private Task<long?> MainCampusIdAsync(long businessId, CancellationToken ct) =>
        unitOfWork.Query<SchoolCampus>().Where(x => x.BusinessId == businessId && !x.IsDeleted)
            .OrderByDescending(x => x.IsMain).Select(x => (long?)x.Id).FirstOrDefaultAsync(ct);

    private async Task<string> NextAdmissionNumberAsync(SchoolCtx ctx, CancellationToken ct)
    {
        var count = await unitOfWork.Query<SchoolStudent>().CountAsync(x => x.BusinessId == ctx.BusinessId, ct);
        var year = DateTime.UtcNow.Year;
        return $"ADM/{year}/{count + 1:D4}";
    }

    internal sealed record StaffName(long Id, string Name, string? Role, long? UserId);

    internal async Task<Dictionary<long, StaffName>> StaffNamesAsync(long businessId, CancellationToken ct) =>
        await unitOfWork.Query<Staff>().Where(x => x.BusinessId == businessId && !x.IsDeleted)
            .Select(x => new StaffName(x.Id, x.FullName, x.Role.Name, x.UserId))
            .ToDictionaryAsync(x => x.Id, ct);

    internal static string? Name(Dictionary<long, StaffName> staff, long? id) =>
        id is { } v && staff.TryGetValue(v, out var s) ? s.Name : null;

    internal string FrontendBase()
    {
        var f = appOptions.Value.FrontendBaseUrl;
        return string.IsNullOrWhiteSpace(f) ? "http://localhost:3000" : f.TrimEnd('/');
    }

    internal decimal FeePercent(SchoolProfile p) => p.FeePercentOverride ?? schoolOptions.Value.FeePercent;

    internal static Dictionary<string, List<string>> Chains(SchoolProfile p)
    {
        var chains = Read<Dictionary<string, List<string>>>(p.ApprovalChainsJson) ?? [];
        foreach (var t in ApprovalItemTypes) chains.TryAdd(t, []);
        return chains;
    }

    private static Dictionary<string, List<string>> DefaultChains() => new()
    {
        ["assessment"] = ["HOD", "Principal"],
        ["curriculum"] = ["HOD"],
        ["question"] = ["HOD"],
        ["tutorial"] = ["HOD"],
        ["reportCard"] = ["Principal"],
        ["payroll"] = ["Principal"],
        ["promotion"] = ["Principal"],
    };

    internal static string DefaultSession(DateTime now) =>
        now.Month >= 9 ? $"{now.Year}/{now.Year + 1}" : $"{now.Year - 1}/{now.Year}";

    internal static List<string> DefaultLevels(string type) => type switch
    {
        "Nursery" => ["Creche", "Pre-Nursery", "Nursery 1", "Nursery 2", "Kindergarten"],
        "Primary" => ["Primary 1", "Primary 2", "Primary 3", "Primary 4", "Primary 5", "Primary 6"],
        "NurseryPrimary" => ["Nursery 1", "Nursery 2", "Kindergarten", "Primary 1", "Primary 2", "Primary 3", "Primary 4", "Primary 5", "Primary 6"],
        "PrimarySecondary" => ["Primary 1", "Primary 2", "Primary 3", "Primary 4", "Primary 5", "Primary 6", "JSS 1", "JSS 2", "JSS 3", "SS 1", "SS 2", "SS 3"],
        "Tertiary" => ["100 Level", "200 Level", "300 Level", "400 Level", "500 Level"],
        "TutorialCentre" => ["WAEC prep", "NECO prep", "JAMB / UTME prep", "Post-UTME prep", "Junior coaching", "Adult classes"],
        "Vocational" => ["Foundation", "Intermediate", "Advanced"],
        _ => ["JSS 1", "JSS 2", "JSS 3", "SS 1", "SS 2", "SS 3"],
    };

    internal static List<SchoolGradeBand> DefaultGrades() =>
    [
        new() { Grade = "A", Min = 70, Max = 100, Remark = "Excellent" },
        new() { Grade = "B", Min = 60, Max = 69.99m, Remark = "Very good" },
        new() { Grade = "C", Min = 50, Max = 59.99m, Remark = "Credit" },
        new() { Grade = "D", Min = 45, Max = 49.99m, Remark = "Pass" },
        new() { Grade = "E", Min = 40, Max = 44.99m, Remark = "Fair" },
        new() { Grade = "F", Min = 0, Max = 39.99m, Remark = "Fail" },
    ];
}
