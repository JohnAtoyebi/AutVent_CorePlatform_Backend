using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.School;

public sealed partial class SchoolService
{
    private static readonly Dictionary<string, string> ApprovalFeature = new()
    {
        ["curriculum"] = "curriculum",
        ["tutorial"] = "tutorials",
        ["reportCard"] = "reportCards",
        ["payroll"] = "payroll",
        ["promotion"] = "staffExams",
    };

    // ---------------------------------------------------------------- approval engine

    private async Task<SchoolApprovable?> FindApprovableAsync(string type, long id, long businessId, CancellationToken ct) => type switch
    {
        "assessment" => await unitOfWork.Query<SchoolAssessment>().FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == businessId && !x.IsDeleted, ct),
        "curriculum" => await unitOfWork.Query<SchoolCurriculum>().FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == businessId && !x.IsDeleted, ct),
        "question" => await unitOfWork.Query<SchoolQuestion>().FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == businessId && !x.IsDeleted, ct),
        "tutorial" => await unitOfWork.Query<SchoolTutorial>().FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == businessId && !x.IsDeleted, ct),
        "reportCard" => await unitOfWork.Query<SchoolReportCard>().FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == businessId && !x.IsDeleted, ct),
        "payroll" => await unitOfWork.Query<SchoolPayrollRun>().FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == businessId && !x.IsDeleted, ct),
        "promotion" => await unitOfWork.Query<SchoolStaffPromotion>().FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == businessId && !x.IsDeleted, ct),
        _ => null
    };

    private IQueryable<SchoolApprovable> PendingOf(string type, long businessId) => type switch
    {
        "assessment" => unitOfWork.Query<SchoolAssessment>().Where(x => x.BusinessId == businessId && !x.IsDeleted && x.Status == SchoolApprovalStatus.Pending),
        "curriculum" => unitOfWork.Query<SchoolCurriculum>().Where(x => x.BusinessId == businessId && !x.IsDeleted && x.Status == SchoolApprovalStatus.Pending),
        "question" => unitOfWork.Query<SchoolQuestion>().Where(x => x.BusinessId == businessId && !x.IsDeleted && x.Status == SchoolApprovalStatus.Pending),
        "tutorial" => unitOfWork.Query<SchoolTutorial>().Where(x => x.BusinessId == businessId && !x.IsDeleted && x.Status == SchoolApprovalStatus.Pending),
        "reportCard" => unitOfWork.Query<SchoolReportCard>().Where(x => x.BusinessId == businessId && !x.IsDeleted && x.Status == SchoolApprovalStatus.Pending),
        "payroll" => unitOfWork.Query<SchoolPayrollRun>().Where(x => x.BusinessId == businessId && !x.IsDeleted && x.Status == SchoolApprovalStatus.Pending),
        "promotion" => unitOfWork.Query<SchoolStaffPromotion>().Where(x => x.BusinessId == businessId && !x.IsDeleted && x.Status == SchoolApprovalStatus.Pending),
        _ => Enumerable.Empty<SchoolApprovable>().AsQueryable()
    };

    private async Task<int> CountByStatusAsync(string type, long businessId, string status, CancellationToken ct) => type switch
    {
        "assessment" => await unitOfWork.Query<SchoolAssessment>().CountAsync(x => x.BusinessId == businessId && !x.IsDeleted && x.Status == status, ct),
        "curriculum" => await unitOfWork.Query<SchoolCurriculum>().CountAsync(x => x.BusinessId == businessId && !x.IsDeleted && x.Status == status, ct),
        "question" => await unitOfWork.Query<SchoolQuestion>().CountAsync(x => x.BusinessId == businessId && !x.IsDeleted && x.Status == status, ct),
        "tutorial" => await unitOfWork.Query<SchoolTutorial>().CountAsync(x => x.BusinessId == businessId && !x.IsDeleted && x.Status == status, ct),
        _ => 0
    };

    private static List<string> ChainOf(SchoolApprovable item) => Read<List<string>>(item.ApprovalChainJson) ?? [];

    private static bool RoleMatches(string actorRole, string stepRole)
    {
        static string Norm(string r) => r.Trim().ToLowerInvariant() switch
        {
            "hod" or "head of department" => "hod",
            var x => x
        };
        return Norm(actorRole) == Norm(stepRole);
    }

    /// <summary>Owner and School Admin can act on any level; otherwise the actor's role must be the level's role.
    /// At an HOD level, a department with a named head is decided by that head.</summary>
    private async Task<bool> CanActOnStepAsync(SchoolCtx ctx, SchoolApprovable item, CancellationToken ct)
    {
        if (item.Status != SchoolApprovalStatus.Pending) return false;
        if (item.CreatedByUserId == ctx.UserId && !ctx.IsOwner) return false; // nobody signs off their own work
        var chain = ChainOf(item);
        if (item.ApprovalStep >= chain.Count) return false;
        if (ctx.IsOwner || RoleMatches(ctx.RoleName, "School Admin")) return true;
        if (!ctx.Can(SchoolPermissions.Approve) && !ctx.Can(SchoolPermissions.Payroll)) return false;

        var step = chain[item.ApprovalStep];
        if (!RoleMatches(ctx.RoleName, step)) return false;

        if (RoleMatches(step, "HOD") && ctx.Staff is not null)
        {
            var subjectId = item switch
            {
                SchoolAssessment a => a.SubjectId,
                SchoolCurriculum c => c.SubjectId,
                SchoolQuestion q => q.SubjectId,
                SchoolTutorial t => t.SubjectId,
                _ => null
            };
            if (subjectId is { } sid)
            {
                var headId = await unitOfWork.Query<SchoolSubject>().Where(x => x.Id == sid && x.DepartmentId != null)
                    .Join(unitOfWork.Query<SchoolDepartment>(), s => s.DepartmentId, d => d.Id, (s, d) => d.HeadStaffId)
                    .FirstOrDefaultAsync(ct);
                if (headId is not null && headId != ctx.Staff.Id) return false;
            }
        }
        return true;
    }

    private async Task<ApiResponse<object>?> SubmitInternalAsync(SchoolCtx ctx, SchoolApprovable item, string type, CancellationToken ct)
    {
        if (item.Status is not (SchoolApprovalStatus.Draft or SchoolApprovalStatus.Rejected))
            return Bad("Only drafts and rejected items can be sent for approval");

        var chain = FeatureOn(ctx.Profile, "approvals") ? Chains(ctx.Profile).GetValueOrDefault(type) ?? [] : [];
        var now = DateTime.UtcNow;
        item.ApprovalChainJson = Write(chain);
        item.ApprovalStep = 0;
        item.SubmittedAtUtc = now;
        item.DecisionNote = null;
        item.Status = chain.Count == 0 ? SchoolApprovalStatus.Approved : SchoolApprovalStatus.Pending;
        if (chain.Count == 0) item.ApprovedAtUtc = now;
        Touch(item, ctx);
        UpdateAny(item);
        await LogActionAsync(ctx, type, item.Id, 0, null, chain.Count == 0 ? "Approved" : "Submitted",
            chain.Count == 0 ? "No approval needed" : $"Waiting for {chain[0]}", ct);
        if (chain.Count == 0) await ApplyApprovedAsync(ctx, type, item, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return null;
    }

    public async Task<ApiResponse<object>> SubmitAsync(long userId, string type, long id, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        if (!ApprovalItemTypes.Contains(type)) return NotFound("Item");
        if (ApprovalFeature.TryGetValue(type, out var f) && RequireFeature(ctx.Profile, f, "This feature") is { } off) return off;
        var item = await FindApprovableAsync(type, id, ctx.BusinessId, ct);
        if (item is null) return NotFound("Item");
        if (item.CreatedByUserId != ctx.UserId && !ctx.IsAdmin) return Fail(StatusCodes.Status403Forbidden, "Only the person who made this can send it", "NotYours");

        if (item is SchoolAssessment a && a.IsOnline)
        {
            var qids = Read<List<long>>(a.QuestionIdsJson) ?? [];
            if (qids.Count == 0) return Bad("Add questions before sending an online assessment for approval");
        }

        var problem = await SubmitInternalAsync(ctx, item, type, ct);
        if (problem is not null) return problem;
        return Ok(new { item.Id, item.Status }, item.Status == SchoolApprovalStatus.Approved ? "Approved: no approval needed" : "Sent for approval");
    }

    public async Task<ApiResponse<object>> DecideAsync(long userId, string type, long id, SchoolDecisionRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, null, ct);
        if (error is not null) return error;
        var item = await FindApprovableAsync(type, id, ctx.BusinessId, ct);
        if (item is null) return NotFound("Item");
        if (item.Status != SchoolApprovalStatus.Pending) return Bad("This item isn't waiting for approval");
        if (!await CanActOnStepAsync(ctx, item, ct))
            return Fail(StatusCodes.Status403Forbidden, "It's not your turn to approve this", "NotYourStep");

        var chain = ChainOf(item);
        var stepRole = chain[item.ApprovalStep];
        var approve = string.Equals(r.Decision, "approve", StringComparison.OrdinalIgnoreCase);
        if (!approve && string.IsNullOrWhiteSpace(r.Comment)) return Bad("Say why you're sending it back");

        if (approve)
        {
            item.ApprovalStep++;
            if (item.ApprovalStep >= chain.Count)
            {
                item.Status = SchoolApprovalStatus.Approved;
                item.ApprovedAtUtc = DateTime.UtcNow;
                await ApplyApprovedAsync(ctx, type, item, ct);
            }
        }
        else
        {
            item.Status = SchoolApprovalStatus.Rejected;
            item.DecisionNote = Clip(r.Comment, 1000);
        }
        Touch(item, ctx);
        UpdateAny(item);
        await LogActionAsync(ctx, type, item.Id, item.ApprovalStep, stepRole, approve ? "Approved" : "Rejected", Clip(r.Comment, 1000), ct);
        await unitOfWork.SaveChangesAsync(ct);

        var next = item.Status == SchoolApprovalStatus.Pending ? chain[item.ApprovalStep] : null;
        return Ok(new { item.Id, item.Status, next },
            !approve ? "Sent back with your note" : next is null ? "Approved" : $"Approved. Now waiting for {next}.");
    }

    /// <summary>Approved items can be taken back to draft (to change them); they'll need approving again.</summary>
    public async Task<ApiResponse<object>> ReopenAsync(long userId, string type, long id, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        var item = await FindApprovableAsync(type, id, ctx.BusinessId, ct);
        if (item is null) return NotFound("Item");
        if (item.CreatedByUserId != ctx.UserId && !ctx.IsAdmin) return Fail(StatusCodes.Status403Forbidden, "Only the person who made this can change it", "NotYours");
        if (item is SchoolPayrollRun { PaidAtUtc: not null }) return Bad("A paid payroll can't be reopened");
        item.Status = SchoolApprovalStatus.Draft;
        item.ApprovalStep = 0;
        item.ApprovedAtUtc = null;
        Touch(item, ctx);
        UpdateAny(item);
        await LogActionAsync(ctx, type, item.Id, 0, null, "Reopened", null, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { item.Id, item.Status }, "Back to draft");
    }

    private async Task ApplyApprovedAsync(SchoolCtx ctx, string type, SchoolApprovable item, CancellationToken ct)
    {
        if (item is SchoolStaffPromotion promo)
        {
            var staff = await unitOfWork.Query<Staff>().FirstOrDefaultAsync(x => x.Id == promo.StaffId && x.BusinessId == ctx.BusinessId, ct);
            if (staff is not null)
            {
                staff.JobTitle = promo.ToTitle;
                Touch(staff, ctx);
                unitOfWork.Update(staff);
            }
            if (promo.NewBaseSalary is { } pay)
            {
                var salary = await unitOfWork.Query<SchoolSalary>().FirstOrDefaultAsync(x => x.BusinessId == ctx.BusinessId && x.StaffId == promo.StaffId && !x.IsDeleted, ct);
                if (salary is null)
                {
                    salary = New<SchoolSalary>(ctx);
                    salary.BusinessId = ctx.BusinessId;
                    salary.StaffId = promo.StaffId;
                    salary.BaseSalary = pay;
                    await unitOfWork.CreateAsync(salary, ct);
                }
                else
                {
                    salary.BaseSalary = pay;
                    Touch(salary, ctx);
                    unitOfWork.Update(salary);
                }
            }
        }
    }

    private async Task LogActionAsync(SchoolCtx ctx, string type, long itemId, int step, string? role, string decision, string? comment, CancellationToken ct)
    {
        var log = New<SchoolApprovalAction>(ctx);
        log.BusinessId = ctx.BusinessId;
        log.ItemType = type;
        log.ItemId = itemId;
        log.Step = step;
        log.RoleName = role;
        log.ActorUserId = ctx.UserId;
        log.ActorName = string.IsNullOrWhiteSpace(ctx.UserName) ? ctx.RoleName : $"{ctx.UserName} ({ctx.RoleName})";
        log.Decision = decision;
        log.Comment = comment;
        await unitOfWork.CreateAsync(log, ct);
    }

    internal sealed record InboxItem(string Type, long Id, string Title, string CreatedBy, string WaitingFor, int Step, int Steps, DateTime? SubmittedAtUtc);

    private async Task<List<InboxItem>> InboxItemsAsync(SchoolCtx ctx, CancellationToken ct)
    {
        var result = new List<InboxItem>();
        foreach (var type in ApprovalItemTypes)
        {
            var pending = await PendingOf(type, ctx.BusinessId).OrderBy(x => x.SubmittedAtUtc).Take(200).ToListAsync(ct);
            foreach (var item in pending)
            {
                if (!await CanActOnStepAsync(ctx, item, ct)) continue;
                var chain = ChainOf(item);
                result.Add(new InboxItem(type, item.Id, await TitleOfAsync(item, ct), item.CreatedByName,
                    chain.ElementAtOrDefault(item.ApprovalStep) ?? "", item.ApprovalStep + 1, chain.Count, item.SubmittedAtUtc));
            }
        }
        return result.OrderBy(x => x.SubmittedAtUtc).ToList();
    }

    private async Task<string> TitleOfAsync(SchoolApprovable item, CancellationToken ct) => item switch
    {
        SchoolAssessment a => $"{a.Kind}: {a.Title}",
        SchoolCurriculum c => c.Title,
        SchoolQuestion q => q.Text.Length > 90 ? q.Text[..90] + "…" : q.Text,
        SchoolTutorial t => t.Title,
        SchoolReportCard r => $"Report card: {await unitOfWork.Query<SchoolStudent>().Where(s => s.Id == r.StudentId).Select(s => s.FullName).FirstOrDefaultAsync(ct)} ({r.Session}, term {r.Term})",
        SchoolPayrollRun p => $"Payroll {p.Month}: ₦{p.TotalNet:N0}",
        SchoolStaffPromotion s => $"Promote {await unitOfWork.Query<Staff>().Where(x => x.Id == s.StaffId).Select(x => x.FullName).FirstOrDefaultAsync(ct)} to {s.ToTitle}",
        _ => "Item"
    };

    public async Task<ApiResponse<object>> InboxAsync(long userId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        var inbox = await InboxItemsAsync(ctx, ct);

        // What I've sent and where it is.
        var mine = new List<object>();
        foreach (var type in ApprovalItemTypes)
        {
            var items = await MineOf(type, ctx).ToListAsync(ct);
            foreach (var item in items)
            {
                var chain = ChainOf(item);
                mine.Add(new
                {
                    type, item.Id, title = await TitleOfAsync(item, ct), item.Status, item.DecisionNote,
                    waitingFor = item.Status == SchoolApprovalStatus.Pending ? chain.ElementAtOrDefault(item.ApprovalStep) : null,
                    item.SubmittedAtUtc
                });
            }
        }
        return Ok(new { inbox, mine });
    }

    private IQueryable<SchoolApprovable> MineOf(string type, SchoolCtx ctx)
    {
        var statuses = new[] { SchoolApprovalStatus.Pending, SchoolApprovalStatus.Rejected };
        IQueryable<SchoolApprovable> q = type switch
        {
            "assessment" => unitOfWork.Query<SchoolAssessment>(),
            "curriculum" => unitOfWork.Query<SchoolCurriculum>(),
            "question" => unitOfWork.Query<SchoolQuestion>(),
            "tutorial" => unitOfWork.Query<SchoolTutorial>(),
            "reportCard" => unitOfWork.Query<SchoolReportCard>(),
            "payroll" => unitOfWork.Query<SchoolPayrollRun>(),
            "promotion" => unitOfWork.Query<SchoolStaffPromotion>(),
            _ => Enumerable.Empty<SchoolApprovable>().AsQueryable()
        };
        return q.Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted && x.CreatedByUserId == ctx.UserId && statuses.Contains(x.Status))
            .OrderByDescending(x => x.Id).Take(50);
    }

    public async Task<ApiResponse<object>> HistoryAsync(long userId, string type, long id, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        var history = await unitOfWork.Query<SchoolApprovalAction>()
            .Where(x => x.BusinessId == ctx.BusinessId && x.ItemType == type && x.ItemId == id && !x.IsDeleted)
            .OrderBy(x => x.Id)
            .Select(x => new { x.Decision, x.ActorName, x.RoleName, x.Comment, at = x.DateCreated })
            .ToListAsync(ct);
        return Ok(history);
    }

    // ---------------------------------------------------------------- shared list rules

    /// <summary>Teachers see their own work and anything approved; approvers and admins see everything.</summary>
    private static IQueryable<T> Visible<T>(IQueryable<T> q, SchoolCtx ctx) where T : SchoolApprovable =>
        ctx.IsAdmin || ctx.Can(SchoolPermissions.Approve)
            ? q
            : q.Where(x => x.CreatedByUserId == ctx.UserId || x.Status == SchoolApprovalStatus.Approved);

    private ApiResponse<object>? CanEdit(SchoolCtx ctx, SchoolApprovable item)
    {
        if (item.CreatedByUserId != ctx.UserId && !ctx.IsAdmin)
            return Fail(StatusCodes.Status403Forbidden, "Only the person who made this can change it", "NotYours");
        if (item.Status is SchoolApprovalStatus.Pending or SchoolApprovalStatus.Approved)
            return Bad("It's waiting for approval or already approved. Take it back to draft to change it.");
        return null;
    }

    private void Stamp(SchoolApprovable item, SchoolCtx ctx)
    {
        item.BusinessId = ctx.BusinessId;
        item.CreatedByUserId = ctx.UserId;
        item.CreatedByName = ctx.UserName;
        item.Status = SchoolApprovalStatus.Draft;
    }

    private static object ApprovalView(SchoolApprovable x) => new
    {
        x.Status, x.ApprovalStep, chain = ChainOf(x), x.SubmittedAtUtc, x.ApprovedAtUtc, x.DecisionNote,
        x.CreatedByUserId, x.CreatedByName, createdAt = x.DateCreated,
        waitingFor = x.Status == SchoolApprovalStatus.Pending ? ChainOf(x).ElementAtOrDefault(x.ApprovalStep) : null
    };

    public async Task<ApiResponse<object>> DeleteApprovableAsync(long userId, string type, long id, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        var item = await FindApprovableAsync(type, id, ctx.BusinessId, ct);
        if (item is null) return NotFound("Item");
        if (item.CreatedByUserId != ctx.UserId && !ctx.IsAdmin) return Fail(StatusCodes.Status403Forbidden, "Only the person who made this can remove it", "NotYours");
        if (item is SchoolPayrollRun { PaidAtUtc: not null }) return Bad("A paid payroll can't be removed");
        SoftDelete(item, ctx);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { id }, "Removed");
    }

    // ---------------------------------------------------------------- curriculum

    public async Task<ApiResponse<object>> ListCurriculumAsync(long userId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        var subjects = await unitOfWork.Query<SchoolSubject>().Where(x => x.BusinessId == ctx.BusinessId).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var items = await Visible(unitOfWork.Query<SchoolCurriculum>().Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted), ctx)
            .OrderByDescending(x => x.Id).Take(500).ToListAsync(ct);
        return Ok(items.Select(x => new
        {
            x.Id, x.SubjectId, subject = subjects.GetValueOrDefault(x.SubjectId), x.ClassLevel, x.Session, x.Term, x.Title, x.Summary,
            topics = Read<List<SchoolCurriculumTopic>>(x.TopicsJson) ?? [],
            approval = ApprovalView(x)
        }));
    }

    public async Task<ApiResponse<object>> SaveCurriculumAsync(long userId, long? id, SaveSchoolCurriculumRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Teach, ct);
        if (error is not null) return error;
        if (RequireFeature(ctx.Profile, "curriculum", "Curriculum") is { } off) return off;
        if (string.IsNullOrWhiteSpace(r.Title)) return Bad("Give the scheme of work a title");
        if (await Find<SchoolSubject>(ctx, r.SubjectId, ct) is null) return Bad("Pick a subject");

        SchoolCurriculum? item;
        if (id is null) { item = New<SchoolCurriculum>(ctx); Stamp(item, ctx); }
        else
        {
            item = await unitOfWork.Query<SchoolCurriculum>().FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == ctx.BusinessId && !x.IsDeleted, ct);
            if (item is null) return NotFound("Scheme of work");
            if (CanEdit(ctx, item) is { } denied) return denied;
            Touch(item, ctx);
        }
        item.SubjectId = r.SubjectId;
        item.ClassLevel = Clip(r.ClassLevel, 60);
        item.Session = Clip(r.Session, 30) ?? ctx.Profile.CurrentSession;
        item.Term = r.Term ?? ctx.Profile.CurrentTerm;
        item.Title = r.Title.Trim();
        item.Summary = Clip(r.Summary, 4000);
        item.TopicsJson = Write((r.Topics ?? []).Where(t => !string.IsNullOrWhiteSpace(t.Topic)).OrderBy(t => t.Week).Take(60).ToList());
        await Upsert(item, id is null, ct);
        return Ok(new { item.Id }, "Scheme of work saved");
    }

    // ---------------------------------------------------------------- question bank

    public async Task<ApiResponse<object>> ListQuestionsAsync(long userId, long? subjectId, string? audience, string? status, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        var q = Visible(unitOfWork.Query<SchoolQuestion>().Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted), ctx);
        if (subjectId is not null) q = q.Where(x => x.SubjectId == subjectId);
        if (!string.IsNullOrWhiteSpace(audience)) q = q.Where(x => x.Audience == audience);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var subjects = await unitOfWork.Query<SchoolSubject>().Where(x => x.BusinessId == ctx.BusinessId).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var items = await q.OrderByDescending(x => x.Id).Take(1000).ToListAsync(ct);
        return Ok(items.Select(x => new
        {
            x.Id, x.SubjectId, subject = x.SubjectId is { } s ? subjects.GetValueOrDefault(s) : null, x.Topic, x.Type, x.Text,
            options = Read<List<string>>(x.OptionsJson) ?? [], x.Answer, x.Marks, x.Difficulty, x.Audience,
            approval = ApprovalView(x)
        }));
    }

    public async Task<ApiResponse<object>> SaveQuestionAsync(long userId, long? id, SaveSchoolQuestionRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Teach, ct);
        if (error is not null) return error;
        if (string.IsNullOrWhiteSpace(r.Text)) return Bad("Write the question");
        if (r.Type is not ("MultipleChoice" or "TrueFalse" or "ShortAnswer" or "Essay")) return Bad("Pick a question type");
        var options = (r.Options ?? []).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().Take(8).ToList();
        if (r.Type == "TrueFalse") options = ["True", "False"];
        if (r.Type is "MultipleChoice" or "TrueFalse")
        {
            if (options.Count < 2) return Bad("Give at least two options");
            if (string.IsNullOrWhiteSpace(r.Answer) || !options.Contains(r.Answer.Trim())) return Bad("Pick which option is right");
        }
        if (r.Type == "ShortAnswer" && string.IsNullOrWhiteSpace(r.Answer)) return Bad("Give the expected answer");
        if (r.Marks <= 0 || r.Marks > 100) return Bad("Marks must be between 0 and 100");
        if (r.SubjectId is { } sid && await Find<SchoolSubject>(ctx, sid, ct) is null) return Bad("Pick a valid subject");
        var audience = r.Audience == "Staff" ? "Staff" : "Students";
        if (audience == "Staff" && !ctx.IsAdmin) return Fail(StatusCodes.Status403Forbidden, "Only school admins write staff exam questions", "AdminOnly");

        SchoolQuestion? item;
        if (id is null) { item = New<SchoolQuestion>(ctx); Stamp(item, ctx); }
        else
        {
            item = await unitOfWork.Query<SchoolQuestion>().FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == ctx.BusinessId && !x.IsDeleted, ct);
            if (item is null) return NotFound("Question");
            if (CanEdit(ctx, item) is { } denied) return denied;
            Touch(item, ctx);
        }
        item.SubjectId = r.SubjectId;
        item.Topic = Clip(r.Topic, 200);
        item.Type = r.Type;
        item.Text = r.Text.Trim();
        item.OptionsJson = Write(r.Type is "MultipleChoice" or "TrueFalse" ? options : []);
        item.Answer = r.Type == "Essay" ? null : Clip(r.Answer, 2000);
        item.Marks = r.Marks;
        item.Difficulty = Clip(r.Difficulty, 20);
        item.Audience = audience;
        await Upsert(item, id is null, ct);
        return Ok(new { item.Id }, "Question saved");
    }

    // ---------------------------------------------------------------- assessments

    public async Task<ApiResponse<object>> ListAssessmentsAsync(long userId, string? audience, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        var q = Visible(unitOfWork.Query<SchoolAssessment>().Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted), ctx);
        if (!string.IsNullOrWhiteSpace(audience)) q = q.Where(x => x.Audience == audience);
        var items = await q.OrderByDescending(x => x.Id).Take(500).ToListAsync(ct);
        var subjects = await unitOfWork.Query<SchoolSubject>().Where(x => x.BusinessId == ctx.BusinessId).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var classes = await unitOfWork.Query<SchoolClass>().Where(x => x.BusinessId == ctx.BusinessId).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var ids = items.Select(x => x.Id).ToList();
        var attempts = await unitOfWork.Query<SchoolAttempt>().Where(x => ids.Contains(x.AssessmentId) && !x.IsDeleted)
            .GroupBy(x => x.AssessmentId)
            .Select(g => new { g.Key, total = g.Count(), marked = g.Count(a => a.Status == "Marked"), waiting = g.Count(a => a.Status == "Submitted") })
            .ToDictionaryAsync(x => x.Key, ct);

        return Ok(items.Select(x =>
        {
            var classIds = Read<List<long>>(x.ClassIdsJson) ?? [];
            attempts.TryGetValue(x.Id, out var at);
            return new
            {
                x.Id, x.Title, x.Kind, x.Audience, x.SubjectId, subject = x.SubjectId is { } s ? subjects.GetValueOrDefault(s) : null,
                classIds, classes = classIds.Select(c => classes.GetValueOrDefault(c)).Where(c => c is not null),
                studentIds = Read<List<long>>(x.StudentIdsJson) ?? [], staffIds = Read<List<long>>(x.StaffIdsJson) ?? [],
                x.Session, x.Term, x.Component, x.MaxScore, x.DurationMinutes, x.OpensAtUtc, x.ClosesAtUtc, x.IsOnline, x.Instructions,
                questionIds = Read<List<long>>(x.QuestionIdsJson) ?? [], x.ShowScoreOnSubmit,
                attempts = at?.total ?? 0, marked = at?.marked ?? 0, toMark = at?.waiting ?? 0,
                approval = ApprovalView(x)
            };
        }));
    }

    public async Task<ApiResponse<object>> SaveAssessmentAsync(long userId, long? id, SaveSchoolAssessmentRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Teach, ct);
        if (error is not null) return error;
        if (string.IsNullOrWhiteSpace(r.Title)) return Bad("Give it a title");
        var kinds = new[] { "Test", "Exam", "Assignment", "Practice", "StaffTest", "PromotionExam" };
        if (!kinds.Contains(r.Kind)) return Bad("Pick a valid kind");
        var forStaff = r.Kind is "StaffTest" or "PromotionExam";
        if (forStaff)
        {
            if (!ctx.IsAdmin) return Fail(StatusCodes.Status403Forbidden, "Only school admins set staff tests and promotion exams", "AdminOnly");
            if (RequireFeature(ctx.Profile, "staffExams", "Staff exams") is { } off) return off;
        }
        if (r.Kind == "Practice" && RequireFeature(ctx.Profile, "practice", "Practice exams") is { } offP) return offP;
        if (r.MaxScore <= 0 || r.MaxScore > 1000) return Bad("Max score must be between 1 and 1000");
        if (r.OpensAtUtc is { } o && r.ClosesAtUtc is { } c && c <= o) return Bad("It must close after it opens");
        if (r.SubjectId is { } sid && await Find<SchoolSubject>(ctx, sid, ct) is null) return Bad("Pick a valid subject");

        var classIds = (r.ClassIds ?? []).Distinct().ToList();
        if (!forStaff && classIds.Count == 0 && (r.StudentIds?.Count ?? 0) == 0) return Bad("Pick at least one class or student");
        var validClasses = await unitOfWork.Query<SchoolClass>().Where(x => x.BusinessId == ctx.BusinessId && classIds.Contains(x.Id) && !x.IsDeleted).CountAsync(ct);
        if (validClasses != classIds.Count) return Bad("One of the classes isn't in this school");
        var questionIds = (r.QuestionIds ?? []).Distinct().ToList();
        if (questionIds.Count > 0)
        {
            var audience = forStaff ? "Staff" : "Students";
            var ok = await unitOfWork.Query<SchoolQuestion>().CountAsync(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted && questionIds.Contains(x.Id)
                && x.Status == SchoolApprovalStatus.Approved && x.Audience == audience, ct);
            if (ok != questionIds.Count) return Bad("Use approved questions from the bank (staff questions for staff exams)");
        }

        SchoolAssessment? item;
        if (id is null) { item = New<SchoolAssessment>(ctx); Stamp(item, ctx); }
        else
        {
            item = await unitOfWork.Query<SchoolAssessment>().FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == ctx.BusinessId && !x.IsDeleted, ct);
            if (item is null) return NotFound("Assessment");
            if (CanEdit(ctx, item) is { } denied) return denied;
            Touch(item, ctx);
        }
        item.Title = r.Title.Trim();
        item.Kind = r.Kind;
        item.Audience = forStaff ? "Staff" : "Students";
        item.SubjectId = r.SubjectId;
        item.ClassIdsJson = Write(forStaff ? [] : classIds);
        item.StudentIdsJson = Write(forStaff ? [] : (r.StudentIds ?? []).Distinct().ToList());
        item.StaffIdsJson = Write(forStaff ? (r.StaffIds ?? []).Distinct().ToList() : []);
        item.Session = Clip(r.Session, 30) ?? ctx.Profile.CurrentSession;
        item.Term = r.Term ?? ctx.Profile.CurrentTerm;
        item.Component = r.Kind == "Exam" ? "Exam" : r.Component == "Exam" ? "Exam" : "CA";
        item.MaxScore = r.MaxScore;
        item.DurationMinutes = r.DurationMinutes;
        item.OpensAtUtc = r.OpensAtUtc;
        item.ClosesAtUtc = r.ClosesAtUtc;
        item.IsOnline = r.IsOnline || r.Kind == "Practice" || forStaff;
        item.Instructions = Clip(r.Instructions, 4000);
        item.QuestionIdsJson = Write(questionIds);
        item.ShowScoreOnSubmit = r.ShowScoreOnSubmit || r.Kind == "Practice";
        await Upsert(item, id is null, ct);
        return Ok(new { item.Id }, "Saved as draft");
    }

    // ---------------------------------------------------------------- tutorials

    public async Task<ApiResponse<object>> ListTutorialsAsync(long userId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        var items = await Visible(unitOfWork.Query<SchoolTutorial>().Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted), ctx)
            .OrderByDescending(x => x.StartsAtUtc).Take(500).ToListAsync(ct);
        var subjects = await unitOfWork.Query<SchoolSubject>().Where(x => x.BusinessId == ctx.BusinessId).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var classes = await unitOfWork.Query<SchoolClass>().Where(x => x.BusinessId == ctx.BusinessId).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var staff = await StaffNamesAsync(ctx.BusinessId, ct);
        return Ok(items.Select(x =>
        {
            var classIds = Read<List<long>>(x.ClassIdsJson) ?? [];
            var studentIds = Read<List<long>>(x.StudentIdsJson) ?? [];
            return new
            {
                x.Id, x.Title, x.SubjectId, subject = x.SubjectId is { } s ? subjects.GetValueOrDefault(s) : null, x.Description, x.MeetingUrl,
                x.StartsAtUtc, x.DurationMinutes, x.AudienceType, classIds, studentIds,
                classes = classIds.Select(c => classes.GetValueOrDefault(c)).Where(c => c is not null),
                x.HostStaffId, host = Name(staff, x.HostStaffId),
                approval = ApprovalView(x)
            };
        }));
    }

    public async Task<ApiResponse<object>> SaveTutorialAsync(long userId, long? id, SaveSchoolTutorialRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Teach, ct);
        if (error is not null) return error;
        if (RequireFeature(ctx.Profile, "tutorials", "Online tutorials") is { } off) return off;
        if (string.IsNullOrWhiteSpace(r.Title)) return Bad("Give the tutorial a title");
        if (r.AudienceType is not ("All" or "Classes" or "Students")) return Bad("Pick who it's for");
        var classIds = (r.ClassIds ?? []).Distinct().ToList();
        var studentIds = (r.StudentIds ?? []).Distinct().ToList();
        if (r.AudienceType == "Classes" && classIds.Count == 0) return Bad("Pick at least one class");
        if (r.AudienceType == "Students" && studentIds.Count == 0) return Bad("Pick at least one student");
        if (!string.IsNullOrWhiteSpace(r.MeetingUrl) && !Uri.TryCreate(r.MeetingUrl.Trim(), UriKind.Absolute, out var url) | (url is not null && url.Scheme != "https" && url.Scheme != "http"))
            return Bad("The meeting link must be a web address (https://…)");
        if (r.SubjectId is { } sid && await Find<SchoolSubject>(ctx, sid, ct) is null) return Bad("Pick a valid subject");

        SchoolTutorial? item;
        if (id is null) { item = New<SchoolTutorial>(ctx); Stamp(item, ctx); }
        else
        {
            item = await unitOfWork.Query<SchoolTutorial>().FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == ctx.BusinessId && !x.IsDeleted, ct);
            if (item is null) return NotFound("Tutorial");
            if (CanEdit(ctx, item) is { } denied) return denied;
            Touch(item, ctx);
        }
        item.Title = r.Title.Trim();
        item.SubjectId = r.SubjectId;
        item.Description = Clip(r.Description, 4000);
        item.MeetingUrl = Clip(r.MeetingUrl, 500);
        item.StartsAtUtc = r.StartsAtUtc;
        item.DurationMinutes = r.DurationMinutes;
        item.AudienceType = r.AudienceType;
        item.ClassIdsJson = Write(r.AudienceType == "Classes" ? classIds : []);
        item.StudentIdsJson = Write(r.AudienceType == "Students" ? studentIds : []);
        item.HostStaffId = r.HostStaffId ?? ctx.Staff?.Id;
        await Upsert(item, id is null, ct);
        return Ok(new { item.Id }, "Tutorial saved");
    }

    // ---------------------------------------------------------------- staff promotions

    public async Task<ApiResponse<object>> ListPromotionsAsync(long userId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Manage, ct);
        if (error is not null) return error;
        var staff = await StaffNamesAsync(ctx.BusinessId, ct);
        var items = await unitOfWork.Query<SchoolStaffPromotion>().Where(x => x.BusinessId == ctx.BusinessId && !x.IsDeleted)
            .OrderByDescending(x => x.Id).Take(200).ToListAsync(ct);
        return Ok(items.Select(x => new
        {
            x.Id, x.StaffId, staff = Name(staff, x.StaffId), x.FromTitle, x.ToTitle, x.NewBaseSalary, x.AssessmentId, x.Reason,
            approval = ApprovalView(x)
        }));
    }

    public async Task<ApiResponse<object>> SavePromotionAsync(long userId, SaveSchoolPromotionRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Manage, ct);
        if (error is not null) return error;
        if (RequireFeature(ctx.Profile, "staffExams", "Staff exams and promotions") is { } off) return off;
        var staff = await unitOfWork.Query<Staff>().FirstOrDefaultAsync(x => x.Id == r.StaffId && x.BusinessId == ctx.BusinessId && !x.IsDeleted, ct);
        if (staff is null) return NotFound("Staff member");
        if (string.IsNullOrWhiteSpace(r.ToTitle)) return Bad("Enter the new title or level");

        var item = New<SchoolStaffPromotion>(ctx);
        Stamp(item, ctx);
        item.StaffId = staff.Id;
        item.FromTitle = staff.JobTitle;
        item.ToTitle = r.ToTitle.Trim();
        item.NewBaseSalary = r.NewBaseSalary;
        item.AssessmentId = r.AssessmentId;
        item.Reason = Clip(r.Reason, 1000);
        await Upsert(item, true, ct);
        var problem = await SubmitInternalAsync(ctx, item, "promotion", ct);
        return problem ?? Ok(new { item.Id, item.Status }, item.Status == SchoolApprovalStatus.Approved ? "Promotion applied" : "Promotion sent for approval");
    }
}
