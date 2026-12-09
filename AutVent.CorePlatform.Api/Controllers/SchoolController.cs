using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Services.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>The School workspace (owner, school admins, HODs, teachers, bursars).</summary>
[Route("api/school")]
[Authorize]
public sealed class SchoolController(SchoolService school) : ApiControllerBase
{
    private IActionResult R(ApiResponse<object> r) => StatusCode(r.StatusCode, r);

    // setup
    [HttpGet("overview")] public async Task<IActionResult> Overview(CancellationToken ct) => R(await school.OverviewAsync(CurrentUserId, ct));
    [HttpGet("settings")] public async Task<IActionResult> Settings(CancellationToken ct) => R(await school.GetSettingsAsync(CurrentUserId, ct));
    [HttpPut("settings")] public async Task<IActionResult> SaveSettings([FromBody] SaveSchoolSettingsRequest r, CancellationToken ct) => R(await school.SaveSettingsAsync(CurrentUserId, r, ct));
    [HttpGet("structure")] public async Task<IActionResult> Structure(CancellationToken ct) => R(await school.ListStructureAsync(CurrentUserId, ct));
    [HttpPost("campuses")] public async Task<IActionResult> AddCampus([FromBody] SaveSchoolCampusRequest r, CancellationToken ct) => R(await school.SaveCampusAsync(CurrentUserId, null, r, ct));
    [HttpPut("campuses/{id:long}")] public async Task<IActionResult> EditCampus(long id, [FromBody] SaveSchoolCampusRequest r, CancellationToken ct) => R(await school.SaveCampusAsync(CurrentUserId, id, r, ct));
    [HttpPost("departments")] public async Task<IActionResult> AddDepartment([FromBody] SaveSchoolDepartmentRequest r, CancellationToken ct) => R(await school.SaveDepartmentAsync(CurrentUserId, null, r, ct));
    [HttpPut("departments/{id:long}")] public async Task<IActionResult> EditDepartment(long id, [FromBody] SaveSchoolDepartmentRequest r, CancellationToken ct) => R(await school.SaveDepartmentAsync(CurrentUserId, id, r, ct));
    [HttpPost("subjects")] public async Task<IActionResult> AddSubject([FromBody] SaveSchoolSubjectRequest r, CancellationToken ct) => R(await school.SaveSubjectAsync(CurrentUserId, null, r, ct));
    [HttpPut("subjects/{id:long}")] public async Task<IActionResult> EditSubject(long id, [FromBody] SaveSchoolSubjectRequest r, CancellationToken ct) => R(await school.SaveSubjectAsync(CurrentUserId, id, r, ct));
    [HttpPost("classes")] public async Task<IActionResult> AddClass([FromBody] SaveSchoolClassRequest r, CancellationToken ct) => R(await school.SaveClassAsync(CurrentUserId, null, r, ct));
    [HttpPut("classes/{id:long}")] public async Task<IActionResult> EditClass(long id, [FromBody] SaveSchoolClassRequest r, CancellationToken ct) => R(await school.SaveClassAsync(CurrentUserId, id, r, ct));
    [HttpPost("classes/{id:long}/subjects")] public async Task<IActionResult> AssignSubject(long id, [FromBody] AssignSchoolClassSubjectRequest r, CancellationToken ct) => R(await school.AssignClassSubjectAsync(CurrentUserId, id, r, ct));
    [HttpDelete("structure/{kind}/{id:long}")] public async Task<IActionResult> DeleteStructure(string kind, long id, CancellationToken ct) => R(await school.DeleteStructureAsync(CurrentUserId, kind, id, ct));

    // people
    [HttpGet("students")] public async Task<IActionResult> Students([FromQuery] long? classId, [FromQuery] string? search, [FromQuery] string? status, CancellationToken ct) => R(await school.ListStudentsAsync(CurrentUserId, classId, search, status, ct));
    [HttpPost("students")] public async Task<IActionResult> AddStudent([FromBody] SaveSchoolStudentRequest r, CancellationToken ct) => R(await school.SaveStudentAsync(CurrentUserId, null, r, ct));
    [HttpPut("students/{id:long}")] public async Task<IActionResult> EditStudent(long id, [FromBody] SaveSchoolStudentRequest r, CancellationToken ct) => R(await school.SaveStudentAsync(CurrentUserId, id, r, ct));
    [HttpDelete("students/{id:long}")] public async Task<IActionResult> DeleteStudent(long id, CancellationToken ct) => R(await school.DeleteStudentAsync(CurrentUserId, id, ct));
    [HttpPost("students/{id:long}/guardians")] public async Task<IActionResult> LinkGuardian(long id, [FromBody] LinkSchoolGuardianRequest r, CancellationToken ct) => R(await school.LinkGuardianAsync(CurrentUserId, id, r, ct));
    [HttpPost("students/promote")] public async Task<IActionResult> Promote([FromBody] PromoteSchoolStudentsRequest r, CancellationToken ct) => R(await school.PromoteStudentsAsync(CurrentUserId, r, ct));
    [HttpPost("portal-invites")] public async Task<IActionResult> PortalInvite([FromBody] CreateSchoolPortalInviteRequest r, CancellationToken ct) => R(await school.CreatePortalInviteAsync(CurrentUserId, r, ct));
    [HttpGet("staff")] public async Task<IActionResult> Staff(CancellationToken ct) => R(await school.ListStaffAsync(CurrentUserId, ct));

    // approvals
    [HttpGet("approvals")] public async Task<IActionResult> Inbox(CancellationToken ct) => R(await school.InboxAsync(CurrentUserId, ct));
    [HttpPost("items/{type}/{id:long}/submit")] public async Task<IActionResult> Submit(string type, long id, CancellationToken ct) => R(await school.SubmitAsync(CurrentUserId, type, id, ct));
    [HttpPost("items/{type}/{id:long}/decide")] public async Task<IActionResult> Decide(string type, long id, [FromBody] SchoolDecisionRequest r, CancellationToken ct) => R(await school.DecideAsync(CurrentUserId, type, id, r, ct));
    [HttpPost("items/{type}/{id:long}/reopen")] public async Task<IActionResult> Reopen(string type, long id, CancellationToken ct) => R(await school.ReopenAsync(CurrentUserId, type, id, ct));
    [HttpGet("items/{type}/{id:long}/history")] public async Task<IActionResult> History(string type, long id, CancellationToken ct) => R(await school.HistoryAsync(CurrentUserId, type, id, ct));
    [HttpDelete("items/{type}/{id:long}")] public async Task<IActionResult> DeleteItem(string type, long id, CancellationToken ct) => R(await school.DeleteApprovableAsync(CurrentUserId, type, id, ct));

    // teaching
    [HttpGet("curriculum")] public async Task<IActionResult> Curriculum(CancellationToken ct) => R(await school.ListCurriculumAsync(CurrentUserId, ct));
    [HttpPost("curriculum")] public async Task<IActionResult> AddCurriculum([FromBody] SaveSchoolCurriculumRequest r, CancellationToken ct) => R(await school.SaveCurriculumAsync(CurrentUserId, null, r, ct));
    [HttpPut("curriculum/{id:long}")] public async Task<IActionResult> EditCurriculum(long id, [FromBody] SaveSchoolCurriculumRequest r, CancellationToken ct) => R(await school.SaveCurriculumAsync(CurrentUserId, id, r, ct));
    [HttpGet("questions")] public async Task<IActionResult> Questions([FromQuery] long? subjectId, [FromQuery] string? audience, [FromQuery] string? status, CancellationToken ct) => R(await school.ListQuestionsAsync(CurrentUserId, subjectId, audience, status, ct));
    [HttpPost("questions")] public async Task<IActionResult> AddQuestion([FromBody] SaveSchoolQuestionRequest r, CancellationToken ct) => R(await school.SaveQuestionAsync(CurrentUserId, null, r, ct));
    [HttpPut("questions/{id:long}")] public async Task<IActionResult> EditQuestion(long id, [FromBody] SaveSchoolQuestionRequest r, CancellationToken ct) => R(await school.SaveQuestionAsync(CurrentUserId, id, r, ct));
    [HttpGet("assessments")] public async Task<IActionResult> Assessments([FromQuery] string? audience, CancellationToken ct) => R(await school.ListAssessmentsAsync(CurrentUserId, audience, ct));
    [HttpPost("assessments")] public async Task<IActionResult> AddAssessment([FromBody] SaveSchoolAssessmentRequest r, CancellationToken ct) => R(await school.SaveAssessmentAsync(CurrentUserId, null, r, ct));
    [HttpPut("assessments/{id:long}")] public async Task<IActionResult> EditAssessment(long id, [FromBody] SaveSchoolAssessmentRequest r, CancellationToken ct) => R(await school.SaveAssessmentAsync(CurrentUserId, id, r, ct));
    [HttpGet("assessments/{id:long}/gradebook")] public async Task<IActionResult> Gradebook(long id, CancellationToken ct) => R(await school.GradebookAsync(CurrentUserId, id, ct));
    [HttpPut("assessments/{id:long}/scores")] public async Task<IActionResult> Scores(long id, [FromBody] SaveSchoolScoresRequest r, CancellationToken ct) => R(await school.SaveScoresAsync(CurrentUserId, id, r, ct));
    [HttpGet("attempts/{id:long}")] public async Task<IActionResult> Attempt(long id, CancellationToken ct) => R(await school.GetAttemptAsync(CurrentUserId, id, ct));
    [HttpPut("attempts/{id:long}/mark")] public async Task<IActionResult> Mark(long id, [FromBody] MarkSchoolAttemptRequest r, CancellationToken ct) => R(await school.MarkAttemptAsync(CurrentUserId, id, r, ct));
    [HttpGet("tutorials")] public async Task<IActionResult> Tutorials(CancellationToken ct) => R(await school.ListTutorialsAsync(CurrentUserId, ct));
    [HttpPost("tutorials")] public async Task<IActionResult> AddTutorial([FromBody] SaveSchoolTutorialRequest r, CancellationToken ct) => R(await school.SaveTutorialAsync(CurrentUserId, null, r, ct));
    [HttpPut("tutorials/{id:long}")] public async Task<IActionResult> EditTutorial(long id, [FromBody] SaveSchoolTutorialRequest r, CancellationToken ct) => R(await school.SaveTutorialAsync(CurrentUserId, id, r, ct));

    // results
    [HttpGet("report-cards")] public async Task<IActionResult> ReportCards([FromQuery] long? classId, [FromQuery] string? session, [FromQuery] int? term, CancellationToken ct) => R(await school.ListReportCardsAsync(CurrentUserId, classId, session, term, ct));
    [HttpPost("report-cards/generate")] public async Task<IActionResult> GenerateCards([FromBody] GenerateSchoolReportCardsRequest r, CancellationToken ct) => R(await school.GenerateReportCardsAsync(CurrentUserId, r, ct));
    [HttpPost("report-cards/submit")] public async Task<IActionResult> SubmitCards([FromBody] GenerateSchoolReportCardsRequest r, CancellationToken ct) => R(await school.SubmitReportCardsAsync(CurrentUserId, r, ct));
    [HttpPut("report-cards/{id:long}/comments")] public async Task<IActionResult> CardComments(long id, [FromBody] SaveSchoolReportCommentsRequest r, CancellationToken ct) => R(await school.SaveReportCommentsAsync(CurrentUserId, id, r, ct));

    // staff development
    [HttpGet("promotions")] public async Task<IActionResult> Promotions(CancellationToken ct) => R(await school.ListPromotionsAsync(CurrentUserId, ct));
    [HttpPost("promotions")] public async Task<IActionResult> AddPromotion([FromBody] SaveSchoolPromotionRequest r, CancellationToken ct) => R(await school.SavePromotionAsync(CurrentUserId, r, ct));
    [HttpGet("my-tests")] public async Task<IActionResult> MyTests(CancellationToken ct) => R(await school.MyStaffAssessmentsAsync(CurrentUserId, ct));
    [HttpPost("my-tests/{id:long}/start")] public async Task<IActionResult> StartMyTest(long id, CancellationToken ct) => R(await school.StartStaffAttemptAsync(CurrentUserId, id, ct));
    [HttpPost("my-tests/attempts/{id:long}/submit")] public async Task<IActionResult> SubmitMyTest(long id, [FromBody] SubmitSchoolAttemptRequest r, CancellationToken ct) => R(await school.SubmitStaffAttemptAsync(CurrentUserId, id, r, ct));
    [HttpGet("my-payslips")] public async Task<IActionResult> MyPayslips(CancellationToken ct) => R(await school.MyPayslipsAsync(CurrentUserId, ct));

    // money
    [HttpGet("fees")] public async Task<IActionResult> Fees([FromQuery] string? session, [FromQuery] int? term, CancellationToken ct) => R(await school.ListFeesAsync(CurrentUserId, session, term, ct));
    [HttpPost("fees/items")] public async Task<IActionResult> AddFee([FromBody] SaveSchoolFeeItemRequest r, CancellationToken ct) => R(await school.SaveFeeItemAsync(CurrentUserId, null, r, ct));
    [HttpPut("fees/items/{id:long}")] public async Task<IActionResult> EditFee(long id, [FromBody] SaveSchoolFeeItemRequest r, CancellationToken ct) => R(await school.SaveFeeItemAsync(CurrentUserId, id, r, ct));
    [HttpDelete("fees/items/{id:long}")] public async Task<IActionResult> DeleteFee(long id, CancellationToken ct) => R(await school.DeleteFeeItemAsync(CurrentUserId, id, ct));
    [HttpPost("fees/bills/generate")] public async Task<IActionResult> GenerateBills([FromBody] GenerateSchoolBillsRequest r, CancellationToken ct) => R(await school.GenerateBillsAsync(CurrentUserId, r, ct));
    [HttpPost("fees/bills/{id:long}/payments")] public async Task<IActionResult> RecordPayment(long id, [FromBody] RecordSchoolFeePaymentRequest r, CancellationToken ct) => R(await school.RecordPaymentAsync(CurrentUserId, id, r, ct));
    [HttpGet("payroll")] public async Task<IActionResult> Payroll(CancellationToken ct) => R(await school.ListPayrollAsync(CurrentUserId, ct));
    [HttpPut("payroll/salaries/{staffId:long}")] public async Task<IActionResult> Salary(long staffId, [FromBody] SaveSchoolSalaryRequest r, CancellationToken ct) => R(await school.SaveSalaryAsync(CurrentUserId, staffId, r, ct));
    [HttpPost("payroll/runs")] public async Task<IActionResult> CreateRun([FromBody] CreateSchoolPayrollRunRequest r, CancellationToken ct) => R(await school.CreatePayrollRunAsync(CurrentUserId, r, ct));
    [HttpGet("payroll/runs/{id:long}")] public async Task<IActionResult> Run(long id, CancellationToken ct) => R(await school.GetPayrollRunAsync(CurrentUserId, id, ct));
    [HttpPost("payroll/runs/{id:long}/paid")] public async Task<IActionResult> RunPaid(long id, [FromBody] MarkSchoolPayrollPaidRequest r, CancellationToken ct) => R(await school.MarkPayrollPaidAsync(CurrentUserId, id, r, ct));

    // messages
    [HttpGet("messages")] public async Task<IActionResult> Threads(CancellationToken ct) => R(await school.ListThreadsAsync(CurrentUserId, ct));
    [HttpGet("messages/{id:long}")] public async Task<IActionResult> Thread(long id, CancellationToken ct) => R(await school.GetThreadAsync(CurrentUserId, id, ct));
    [HttpPost("messages/{id:long}")] public async Task<IActionResult> Reply(long id, [FromBody] SendSchoolMessageRequest r, CancellationToken ct) => R(await school.ReplyAsync(CurrentUserId, id, r, ct));
}

/// <summary>The parent and student portal.</summary>
[Route("api/school-portal")]
[Authorize]
public sealed class SchoolPortalController(SchoolPortalService portal, SchoolService school) : ApiControllerBase
{
    private IActionResult R(ApiResponse<object> r) => StatusCode(r.StatusCode, r);

    [AllowAnonymous, HttpGet("invites/{token}")]
    public async Task<IActionResult> Invite(string token, CancellationToken ct) => R(await portal.GetInviteAsync(token, ct));

    [AllowAnonymous, HttpPost("invites/{token}/accept")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("auth")]
    public async Task<IActionResult> Accept(string token, [FromBody] AcceptSchoolPortalInviteRequest r, CancellationToken ct)
    {
        var response = await portal.AcceptInviteAsync(token, r, ct);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>The fee return page calls this; Paystack's webhook does the same through the webhooks controller.</summary>
    [AllowAnonymous, HttpGet("fees/confirm")]
    public async Task<IActionResult> Confirm([FromQuery] string reference, CancellationToken ct)
    {
        var (response, _) = await school.ConfirmFeePaymentAsync(reference, ct);
        return R(response);
    }

    [HttpGet("me")] public async Task<IActionResult> Me(CancellationToken ct) => R(await portal.MeAsync(CurrentUserId, ct));
    [HttpGet("children/{id:long}")] public async Task<IActionResult> Child(long id, CancellationToken ct) => R(await portal.ChildAsync(CurrentUserId, id, ct));
    [HttpPost("children/{id:long}/tests/{assessmentId:long}/start")] public async Task<IActionResult> Start(long id, long assessmentId, CancellationToken ct) => R(await portal.StartTestAsync(CurrentUserId, id, assessmentId, ct));
    [HttpPost("children/{id:long}/attempts/{attemptId:long}/submit")] public async Task<IActionResult> Submit(long id, long attemptId, [FromBody] SubmitSchoolAttemptRequest r, CancellationToken ct) => R(await portal.SubmitTestAsync(CurrentUserId, id, attemptId, r, ct));
    [HttpPost("children/{id:long}/bills/{billId:long}/pay")] public async Task<IActionResult> Pay(long id, long billId, [FromBody] PaySchoolFeeOnlineRequest r, CancellationToken ct) => R(await portal.PayBillAsync(CurrentUserId, id, billId, r, ct));
    [HttpGet("messages")] public async Task<IActionResult> Threads(CancellationToken ct) => R(await portal.ThreadsAsync(CurrentUserId, ct));
    [HttpPost("messages")] public async Task<IActionResult> StartThread([FromBody] StartSchoolThreadRequest r, CancellationToken ct) => R(await portal.StartThreadAsync(CurrentUserId, r, ct));
    [HttpGet("messages/{id:long}")] public async Task<IActionResult> Thread(long id, CancellationToken ct) => R(await portal.ThreadAsync(CurrentUserId, id, ct));
    [HttpPost("messages/{id:long}")] public async Task<IActionResult> Reply(long id, [FromBody] SendSchoolMessageRequest r, CancellationToken ct) => R(await portal.ReplyAsync(CurrentUserId, id, r, ct));
}

/// <summary>AutVent admin: every school, and the switches only AutVent controls.</summary>
[Route("api/admin/schools")]
[Authorize(Policy = "PlatformAdminOnly")]
[RequireAdminPermission("admin.workspaces")]
public sealed class AdminSchoolsController(AdminSchoolService admin) : ApiControllerBase
{
    private IActionResult R(ApiResponse<object> r) => StatusCode(r.StatusCode, r);

    [HttpGet] public async Task<IActionResult> List([FromQuery] string? search, CancellationToken ct) => R(await admin.ListAsync(search, ct));
    [HttpGet("{businessId:long}")] public async Task<IActionResult> Detail(long businessId, CancellationToken ct) => R(await admin.DetailAsync(businessId, ct));

    [HttpPut("{businessId:long}/controls")]
    [RequireAdminPermission("admin.workspaces.manage")]
    public async Task<IActionResult> Controls(long businessId, [FromBody] SaveSchoolAdminControlsRequest r, CancellationToken ct) =>
        R(await admin.SaveControlsAsync(businessId, CurrentUserId, r, ct));
}
