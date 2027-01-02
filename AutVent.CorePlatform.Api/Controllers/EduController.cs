using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Services.Edu;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>AutVent Edu (edu.autvent.com): students, parents and tutors.</summary>
[Route("api/edu")]
[Authorize]
public sealed class EduController(EduService edu) : ApiControllerBase
{
    private IActionResult R(ApiResponse<object> r) => StatusCode(r.StatusCode, r);

    // public
    [AllowAnonymous, HttpGet("catalogue")] public async Task<IActionResult> Catalogue(CancellationToken ct) => R(await edu.CatalogueAsync(ct));
    [AllowAnonymous, HttpGet("certificates/verify/{code}")] public async Task<IActionResult> Verify(string code, CancellationToken ct) => R(await edu.VerifyCertificateAsync(code, ct));

    /// <summary>Reviews approved for the website.</summary>
    [AllowAnonymous, HttpGet("reviews")] public async Task<IActionResult> Reviews([FromQuery] int page, CancellationToken ct) => R(await edu.PublicReviewsAsync(page, ct));

    // course guide, for people signed in: courses and the UTME subjects they need, and asking for a missing one
    [HttpGet("course-guide")] public async Task<IActionResult> CourseGuide(CancellationToken ct) => R(await edu.CourseGuideAsync(CurrentUserId, ct));
    [HttpPost("course-guide/requests")] public async Task<IActionResult> AskForGuideCourse([FromBody] AskEduCourseGuideRequest r, CancellationToken ct) => R(await edu.AskForGuideCourseAsync(CurrentUserId, r, ct));

    // me
    [HttpGet("me")] public async Task<IActionResult> Me(CancellationToken ct) => R(await edu.MeAsync(CurrentUserId, ct));
    [HttpPut("me")] public async Task<IActionResult> SaveMe([FromBody] SaveEduProfileRequest r, CancellationToken ct) => R(await edu.SaveProfileAsync(CurrentUserId, r, ct));
    [HttpPost("me/parent-code")] public async Task<IActionResult> ParentCode(CancellationToken ct) => R(await edu.NewParentCodeAsync(CurrentUserId, ct));
    [HttpPut("me/emails")] public async Task<IActionResult> Emails([FromBody] SaveEduEmailSettingsRequest r, CancellationToken ct) => R(await edu.SaveEmailSettingsAsync(CurrentUserId, r, ct));
    [AllowAnonymous, HttpPost("emails/by-link")] public async Task<IActionResult> EmailsByLink([FromBody] SetEduEmailByTokenRequest r, CancellationToken ct) => R(await edu.SetEmailByTokenAsync(r, ct));
    [HttpGet("me/parents")] public async Task<IActionResult> MyParents(CancellationToken ct) => R(await edu.MyParentsAsync(CurrentUserId, ct));
    [HttpDelete("me/parents/{parentUserId:long}")] public async Task<IActionResult> RemoveParent(long parentUserId, CancellationToken ct) => R(await edu.RemoveParentAsync(CurrentUserId, parentUserId, ct));
    [HttpGet("progress")] public async Task<IActionResult> Progress(CancellationToken ct) => R(await edu.ProgressAsync(CurrentUserId, ct));

    // practice
    [HttpPost("practice")] public async Task<IActionResult> Practice([FromBody] StartEduPracticeRequest r, CancellationToken ct) => R(await edu.StartPracticeAsync(CurrentUserId, r, ct));
    [HttpGet("mistakes")] public async Task<IActionResult> Mistakes(CancellationToken ct) => R(await edu.MistakesAsync(CurrentUserId, ct));
    [HttpPost("mistakes/practice")] public async Task<IActionResult> PracticeMistakes([FromBody] StartEduMistakesRequest r, CancellationToken ct) => R(await edu.StartMistakesAsync(CurrentUserId, r, ct));
    [HttpPost("mocks")] public async Task<IActionResult> Mock([FromBody] StartEduMockRequest r, CancellationToken ct) => R(await edu.StartMockAsync(CurrentUserId, r, ct));
    [HttpGet("sessions")] public async Task<IActionResult> Sessions([FromQuery] string? mode, [FromQuery] int take, [FromQuery] int page, CancellationToken ct) => R(await edu.HistoryAsync(CurrentUserId, mode, take, page, ct));
    [HttpGet("sessions/{id:long}")] public async Task<IActionResult> Session(long id, CancellationToken ct) => R(await edu.GetSessionAsync(CurrentUserId, id, ct));
    [HttpPut("sessions/{id:long}/answers")] public async Task<IActionResult> Answers(long id, [FromBody] SaveEduAnswersRequest r, CancellationToken ct) => R(await edu.SaveAnswersAsync(CurrentUserId, id, r, ct));
    [HttpPost("sessions/{id:long}/check")] public async Task<IActionResult> Check(long id, [FromBody] CheckEduAnswerRequest r, CancellationToken ct) => R(await edu.CheckAnswerAsync(CurrentUserId, id, r, ct));
    [HttpPost("sessions/{id:long}/report")] public async Task<IActionResult> Report(long id, [FromBody] ReportEduQuestionRequest r, CancellationToken ct) => R(await edu.ReportQuestionAsync(CurrentUserId, id, r, ct));
    [HttpPost("sessions/{id:long}/ask")] public async Task<IActionResult> AskWhy(long id, [FromBody] AskWhyEduRequest r, CancellationToken ct) => R(await edu.AskWhyAsync(CurrentUserId, id, r, ct));
    [HttpPost("sessions/{id:long}/submit")] public async Task<IActionResult> Submit(long id, [FromBody] SaveEduAnswersRequest r, CancellationToken ct) => R(await edu.SubmitAsync(CurrentUserId, id, r, ct));

    // student counsellor
    [HttpGet("counsel")] public async Task<IActionResult> Counsel(CancellationToken ct) => R(await edu.MyCounselAsync(CurrentUserId, ct));
    [HttpPost("counsel")] public async Task<IActionResult> AskCounsellor([FromBody] AskEduCounsellorRequest r, CancellationToken ct) => R(await edu.AskCounsellorAsync(CurrentUserId, r, ct));
    [HttpDelete("counsel/{id:long}")] public async Task<IActionResult> WithdrawCounsel(long id, CancellationToken ct) => R(await edu.WithdrawCounselAsync(CurrentUserId, id, ct));

    // messages with AutVent
    [HttpGet("messages")] public async Task<IActionResult> Messages(CancellationToken ct) => R(await edu.MyMessagesAsync(CurrentUserId, ct));
    [HttpGet("messages/unread")] public async Task<IActionResult> UnreadMessages(CancellationToken ct) => R(await edu.MyUnreadMessagesAsync(CurrentUserId, ct));
    [HttpPost("messages")] public async Task<IActionResult> SendMessage([FromBody] SendEduMessageRequest r, CancellationToken ct) => R(await edu.SendMyMessageAsync(CurrentUserId, r.Body, ct));
    [HttpPost("messages/read")] public async Task<IActionResult> ReadMessages([FromBody] ReadEduMessagesRequest r, CancellationToken ct) => R(await edu.ReadMyMessagesAsync(CurrentUserId, r.UpTo, ct));

    // rating Edu
    /// <summary>Whether to ask this person to rate Edu now.</summary>
    [HttpGet("review")] public async Task<IActionResult> Review(CancellationToken ct) => R(await edu.ReviewPromptAsync(CurrentUserId, ct));
    [HttpPost("review")] public async Task<IActionResult> Rate([FromBody] RateEduRequest r, CancellationToken ct) => R(await edu.RateAsync(CurrentUserId, r, ct));
    [HttpPost("review/skip")] public async Task<IActionResult> SkipReview(CancellationToken ct) => R(await edu.SkipReviewAsync(CurrentUserId, ct));

    // parents
    [HttpGet("children")] public async Task<IActionResult> Children(CancellationToken ct) => R(await edu.ChildrenAsync(CurrentUserId, ct));
    [HttpPost("children")] public async Task<IActionResult> LinkChild([FromBody] LinkEduChildRequest r, CancellationToken ct) => R(await edu.LinkChildAsync(CurrentUserId, r, ct));
    [HttpDelete("children/{studentUserId:long}")] public async Task<IActionResult> Unlink(long studentUserId, CancellationToken ct) => R(await edu.UnlinkChildAsync(CurrentUserId, studentUserId, ct));

    // courses (student)
    [HttpGet("courses")] public async Task<IActionResult> Courses([FromQuery] int page = 1, [FromQuery] string? search = null, CancellationToken ct = default) => R(await edu.StudentCoursesAsync(CurrentUserId, page, search, ct));
    [HttpPost("courses/checkout")] public async Task<IActionResult> CourseCheckoutByCode([FromBody] JoinEduCourseRequest r, CancellationToken ct) => R(await edu.CourseCheckoutAsync(CurrentUserId, r.Code, null, ct));
    [HttpPost("courses/{id:long}/checkout")] public async Task<IActionResult> CourseCheckout(long id, CancellationToken ct) => R(await edu.CourseCheckoutAsync(CurrentUserId, null, id, ct));
    [HttpPost("courses/join")] public async Task<IActionResult> Join([FromBody] JoinEduCourseRequest r, CancellationToken ct) => R(await edu.JoinCourseAsync(CurrentUserId, r.Code, null, ct));
    [HttpPost("courses/{id:long}/join")] public async Task<IActionResult> JoinListed(long id, CancellationToken ct) => R(await edu.JoinCourseAsync(CurrentUserId, null, id, ct));
    [HttpDelete("courses/{id:long}/enrollment")] public async Task<IActionResult> Leave(long id, CancellationToken ct) => R(await edu.LeaveCourseAsync(CurrentUserId, id, ct));
    [HttpGet("courses/{id:long}")] public async Task<IActionResult> Course(long id, CancellationToken ct) => R(await edu.StudentCourseAsync(CurrentUserId, id, ct));
    [HttpPost("courses/{id:long}/sets/{setId:long}/start")] public async Task<IActionResult> StartSet(long id, long setId, CancellationToken ct) => R(await edu.StartSetAsync(CurrentUserId, id, setId, ct));
    [HttpGet("certificates")] public async Task<IActionResult> Certificates(CancellationToken ct) => R(await edu.MyCertificatesAsync(CurrentUserId, ct));

    // plans
    // earnings (referrals and course fees) and withdrawals
    [HttpGet("earnings")] public async Task<IActionResult> Earnings(CancellationToken ct) => R(await edu.MyEarningsAsync(CurrentUserId, ct));
    [HttpPost("earnings/code")] public async Task<IActionResult> GenerateReferralCode(CancellationToken ct) => R(await edu.GenerateReferralCodeAsync(CurrentUserId, ct));
    [HttpGet("earnings/banks")] public async Task<IActionResult> PayoutBanks(CancellationToken ct) => R(await edu.PayoutBanksAsync(CurrentUserId, ct));
    [HttpPut("earnings/account")] public async Task<IActionResult> PayoutAccount([FromBody] SaveEduPayoutAccountRequest r, CancellationToken ct) => R(await edu.SavePayoutAccountAsync(CurrentUserId, r, ct));
    [HttpPost("earnings/withdraw")] public async Task<IActionResult> Withdraw([FromBody] RequestEduWithdrawalRequest r, CancellationToken ct) => R(await edu.RequestWithdrawalAsync(CurrentUserId, r, ct));

    [HttpPost("plans/{code}/checkout")] public async Task<IActionResult> Checkout(string code, CancellationToken ct) => R(await edu.CheckoutAsync(CurrentUserId, code, null, ct));
    /// <summary>A parent pays for a plan on a child's account (a child they follow).</summary>
    [HttpPost("plans/{code}/checkout/for/{studentId:long}")] public async Task<IActionResult> CheckoutForChild(string code, long studentId, CancellationToken ct) => R(await edu.CheckoutAsync(CurrentUserId, code, studentId, ct));
    [HttpPost("plans/{code}/pay-link")] public async Task<IActionResult> PayLink(string code, CancellationToken ct) => R(await edu.CreatePayLinkAsync(CurrentUserId, code, ct));
    // For whoever opens a "pay for me" link: no account, and only what they need to see.
    [AllowAnonymous, EnableRateLimiting("auth"), HttpGet("pay-links/{token}")] public async Task<IActionResult> OpenPayLink(string token, CancellationToken ct) => R(await edu.PayLinkAsync(token, ct));
    [AllowAnonymous, EnableRateLimiting("auth"), HttpPost("pay-links/{token}/checkout")] public async Task<IActionResult> PayLinkCheckout(string token, [FromBody] PayEduLinkRequest r, CancellationToken ct) => R(await edu.PayLinkCheckoutAsync(token, r, ct));
    [AllowAnonymous, EnableRateLimiting("auth"), HttpGet("pay-links/{token}/payments/{reference}")] public async Task<IActionResult> PayLinkPayment(string token, string reference, CancellationToken ct) => R(await edu.PayLinkPaymentAsync(token, reference, ct));
    [HttpGet("plans/payments/{reference}")] public async Task<IActionResult> PaymentStatus(string reference, CancellationToken ct) => R(await edu.PaymentStatusAsync(CurrentUserId, reference, ct));
    [HttpGet("plans/payments")] public async Task<IActionResult> Payments([FromQuery] int page, CancellationToken ct) => R(await edu.MyPaymentsAsync(CurrentUserId, page, ct));

    // organisations: a school or group following students who chose to join it
    [AllowAnonymous, EnableRateLimiting("auth"), HttpGet("organisations/join/{code}")] public async Task<IActionResult> OrganisationByCode(string code, CancellationToken ct) => R(await edu.OrganisationByCodeAsync(code, ct));
    [AllowAnonymous, EnableRateLimiting("auth"), HttpGet("organisations/referral/{code}")] public async Task<IActionResult> OrganisationByReferral(string code, CancellationToken ct) => R(await edu.OrganisationByReferralAsync(code, ct));
    [HttpPost("organisations/join")] public async Task<IActionResult> JoinOrganisation([FromBody] JoinEduOrganisationRequest r, CancellationToken ct) => R(await edu.JoinOrganisationAsync(CurrentUserId, r, ct));
    [HttpGet("me/organisations")] public async Task<IActionResult> JoinedOrganisations(CancellationToken ct) => R(await edu.JoinedOrganisationsAsync(CurrentUserId, ct));
    [HttpDelete("me/organisations/{id:long}")] public async Task<IActionResult> LeaveOrganisation(long id, CancellationToken ct) => R(await edu.LeaveOrganisationAsync(CurrentUserId, id, ct));
    [HttpPost("organisations")] public async Task<IActionResult> RegisterOrganisation([FromBody] SaveEduOrganisationRequest r, CancellationToken ct) => R(await edu.SaveOrganisationAsync(CurrentUserId, r, ct));
    [HttpGet("organisations/{id:long}")] public async Task<IActionResult> Organisation(long id, [FromQuery] int days, [FromQuery] string? search, [FromQuery] string? sort, [FromQuery] int page, CancellationToken ct) => R(await edu.OrganisationAsync(CurrentUserId, id, days, search, sort, page, ct));
    [HttpGet("organisations/{id:long}/students/{studentUserId:long}")] public async Task<IActionResult> OrganisationStudent(long id, long studentUserId, CancellationToken ct) => R(await edu.OrganisationStudentAsync(CurrentUserId, id, studentUserId, ct));
    [HttpDelete("organisations/{id:long}/students/{studentUserId:long}")] public async Task<IActionResult> RemoveOrganisationStudent(long id, long studentUserId, CancellationToken ct) => R(await edu.RemoveOrganisationStudentAsync(CurrentUserId, id, studentUserId, ct));
    [HttpPost("organisations/{id:long}/code")] public async Task<IActionResult> NewOrganisationCode(long id, [FromBody] NewEduOrganisationCodeRequest r, CancellationToken ct) => R(await edu.NewOrganisationCodeAsync(CurrentUserId, id, r.Role, ct));
    [HttpPut("organisations/{id:long}/joining")] public async Task<IActionResult> OrganisationJoining(long id, [FromBody] SwitchEduOrganisationsRequest r, CancellationToken ct) => R(await edu.OrganisationJoiningAsync(CurrentUserId, id, r.On, ct));
    [HttpPost("organisations/{id:long}/invites")] public async Task<IActionResult> InviteToOrganisation(long id, [FromBody] InviteToEduOrganisationRequest r, CancellationToken ct) => R(await edu.InviteToOrganisationAsync(CurrentUserId, id, r, ct));
    [HttpDelete("organisations/{id:long}/invites/{inviteId:long}")] public async Task<IActionResult> CancelInvite(long id, long inviteId, CancellationToken ct) => R(await edu.CancelInviteAsync(CurrentUserId, id, inviteId, ct));
    [HttpPost("organisations/{id:long}/staff/{staffId:long}/approve")] public async Task<IActionResult> ApproveOrganisationStaff(long id, long staffId, CancellationToken ct) => R(await edu.ApproveOrganisationStaffAsync(CurrentUserId, id, staffId, ct));
    [HttpGet("organisations/{id:long}/conversations")] public async Task<IActionResult> OrganisationConversations(long id, CancellationToken ct) => R(await edu.OrganisationConversationsAsync(CurrentUserId, id, ct));
    [HttpGet("organisations/{id:long}/students/{studentUserId:long}/messages")] public async Task<IActionResult> StudentConversation(long id, long studentUserId, CancellationToken ct) => R(await edu.OrganisationConversationAsync(CurrentUserId, id, studentUserId, ct));
    [HttpPost("organisations/{id:long}/students/{studentUserId:long}/messages")] public async Task<IActionResult> MessageStudent(long id, long studentUserId, [FromBody] SendEduOrganisationMessageRequest r, CancellationToken ct) => R(await edu.MessageStudentAsync(CurrentUserId, id, studentUserId, r, ct));
    [HttpGet("me/organisations/{id:long}/messages")] public async Task<IActionResult> MyConversation(long id, CancellationToken ct) => R(await edu.MyConversationAsync(CurrentUserId, id, ct));
    [HttpPost("me/organisations/{id:long}/messages")] public async Task<IActionResult> MessageOrganisation(long id, [FromBody] SendEduOrganisationMessageRequest r, CancellationToken ct) => R(await edu.MessageOrganisationAsync(CurrentUserId, id, r, ct));
    [HttpDelete("organisations/{id:long}/staff/{staffId:long}")] public async Task<IActionResult> RemoveOrganisationStaff(long id, long staffId, CancellationToken ct) => R(await edu.RemoveOrganisationStaffAsync(CurrentUserId, id, staffId, ct));
    [HttpPost("organisations/{id:long}/courses")] public async Task<IActionResult> AddOrganisationCourse(long id, [FromBody] SaveEduCourseRequest r, CancellationToken ct) => R(await edu.AddOrganisationCourseAsync(CurrentUserId, id, r, ct));
    [HttpPost("organisations/{id:long}/notices")] public async Task<IActionResult> SendNotice(long id, [FromBody] SendEduOrganisationNoticeRequest r, CancellationToken ct) => R(await edu.SendNoticeAsync(CurrentUserId, id, r, ct));
    [HttpDelete("organisations/{id:long}/notices/{noticeId:long}")] public async Task<IActionResult> DeleteNotice(long id, long noticeId, CancellationToken ct) => R(await edu.DeleteNoticeAsync(CurrentUserId, id, noticeId, ct));
    [HttpGet("me/notices")] public async Task<IActionResult> MyNotices([FromQuery] int page, CancellationToken ct) => R(await edu.MyNoticesAsync(CurrentUserId, page, ct));
    [HttpPost("me/notices/read")] public async Task<IActionResult> ReadNotices(CancellationToken ct) => R(await edu.ReadNoticesAsync(CurrentUserId, ct));
    [AllowAnonymous, EnableRateLimiting("auth"), HttpGet("organisations/invites/{token}")] public async Task<IActionResult> Invite(string token, CancellationToken ct) => R(await edu.InviteAsync(token, ct));
    [HttpPost("organisations/invites/{token}/accept")] public async Task<IActionResult> AcceptInvite(string token, [FromBody] JoinEduOrganisationRequest r, CancellationToken ct) => R(await edu.AcceptInviteAsync(CurrentUserId, token, r.Agreed, ct));

    // tutors
    [HttpPost("tutor/apply")] public async Task<IActionResult> Apply([FromBody] ApplyEduTutorRequest r, CancellationToken ct) => R(await edu.ApplyTutorAsync(CurrentUserId, r, ct));
    [HttpGet("tutor")] public async Task<IActionResult> Tutor(CancellationToken ct) => R(await edu.TutorOverviewAsync(CurrentUserId, ct));
    [HttpGet("tutor/questions")] public async Task<IActionResult> TutorQuestions([FromQuery] string? status, [FromQuery] long? subjectId, [FromQuery] long? courseId, CancellationToken ct) => R(await edu.TutorQuestionsAsync(CurrentUserId, status, subjectId, courseId, ct));
    [HttpPost("tutor/questions")] public async Task<IActionResult> AddQuestion([FromBody] SaveEduQuestionRequest r, CancellationToken ct) => R(await edu.TutorSaveQuestionAsync(CurrentUserId, null, r, ct));
    [HttpPut("tutor/questions/{id:long}")] public async Task<IActionResult> EditQuestion(long id, [FromBody] SaveEduQuestionRequest r, CancellationToken ct) => R(await edu.TutorSaveQuestionAsync(CurrentUserId, id, r, ct));
    [HttpDelete("tutor/questions/{id:long}")] public async Task<IActionResult> DeleteQuestion(long id, CancellationToken ct) => R(await edu.TutorDeleteQuestionAsync(CurrentUserId, id, ct));
    [HttpPost("tutor/questions/image"), RequestSizeLimit(1024 * 1024)] public async Task<IActionResult> UploadImage([FromBody] UploadEduImageRequest r, CancellationToken ct) => R(await edu.TutorUploadImageAsync(CurrentUserId, r, ct));
    [HttpPost("tutor/questions/bulk")] public async Task<IActionResult> Bulk([FromBody] BulkEduQuestionsRequest r, CancellationToken ct) => R(await edu.TutorBulkAsync(CurrentUserId, r, ct));
    [HttpGet("tutor/courses")] public async Task<IActionResult> TutorCourses(CancellationToken ct) => R(await edu.TutorCoursesAsync(CurrentUserId, ct));
    [HttpPost("tutor/courses")] public async Task<IActionResult> AddCourse([FromBody] SaveEduCourseRequest r, CancellationToken ct) => R(await edu.TutorSaveCourseAsync(CurrentUserId, null, r, ct));
    [HttpPut("tutor/courses/{id:long}")] public async Task<IActionResult> EditCourse(long id, [FromBody] SaveEduCourseRequest r, CancellationToken ct) => R(await edu.TutorSaveCourseAsync(CurrentUserId, id, r, ct));
    [HttpGet("tutor/courses/{id:long}")] public async Task<IActionResult> TutorCourse(long id, CancellationToken ct) => R(await edu.TutorCourseAsync(CurrentUserId, id, ct));
    [HttpPost("tutor/courses/{id:long}/sets")] public async Task<IActionResult> AddSet(long id, [FromBody] SaveEduPracticeSetRequest r, CancellationToken ct) => R(await edu.TutorSaveSetAsync(CurrentUserId, id, null, r, ct));
    [HttpPut("tutor/courses/{id:long}/sets/{setId:long}")] public async Task<IActionResult> EditSet(long id, long setId, [FromBody] SaveEduPracticeSetRequest r, CancellationToken ct) => R(await edu.TutorSaveSetAsync(CurrentUserId, id, setId, r, ct));
    [HttpPost("tutor/courses/{id:long}/students")] public async Task<IActionResult> AddStudent(long id, [FromBody] AddEduCourseStudentRequest r, CancellationToken ct) => R(await edu.TutorAddStudentAsync(CurrentUserId, id, r, ct));
    [HttpDelete("tutor/courses/{id:long}/students/{studentId:long}")] public async Task<IActionResult> RemoveStudent(long id, long studentId, CancellationToken ct) => R(await edu.TutorRemoveStudentAsync(CurrentUserId, id, studentId, ct));
    [HttpPost("tutor/courses/{id:long}/certificates")] public async Task<IActionResult> Issue(long id, [FromBody] IssueEduCertificateRequest r, CancellationToken ct) => R(await edu.IssueCertificateAsync(CurrentUserId, id, r, ct));
    [HttpPost("tutor/certificates/{code}/revoke")] public async Task<IActionResult> Revoke(string code, CancellationToken ct) => R(await edu.RevokeCertificateAsync(CurrentUserId, code, false, ct));
}

/// <summary>AutVent admin: everything about Edu.</summary>
[Route("api/admin/edu")]
[Authorize(Policy = "PlatformAdminOnly")]
[RequireAdminPermission("admin.edu")]
public sealed class AdminEduController(AdminEduService admin, EduService edu) : ApiControllerBase
{
    private IActionResult R(ApiResponse<object> r) => StatusCode(r.StatusCode, r);

    [HttpGet] public async Task<IActionResult> Overview(CancellationToken ct) => R(await admin.OverviewAsync(ct));
    [HttpGet("activity")] public async Task<IActionResult> Activity([FromQuery] string? group, [FromQuery] long? userId, [FromQuery] DateTime? before, [FromQuery] DateTime? after, [FromQuery] int take, CancellationToken ct) => R(await admin.ActivityAsync(group, userId, before, after, take, ct));
    [HttpPut("config")] public async Task<IActionResult> Config([FromBody] EduConfig r, CancellationToken ct) => R(await admin.SaveConfigAsync(CurrentUserId, r, ct));

    [HttpGet("catalogue")] public async Task<IActionResult> Catalogue(CancellationToken ct) => R(await admin.CatalogueAsync(ct));
    [HttpPost("exams")] public async Task<IActionResult> AddExam([FromBody] SaveEduExamRequest r, CancellationToken ct) => R(await admin.SaveExamAsync(CurrentUserId, null, r, ct));
    [HttpPut("exams/{id:long}")] public async Task<IActionResult> EditExam(long id, [FromBody] SaveEduExamRequest r, CancellationToken ct) => R(await admin.SaveExamAsync(CurrentUserId, id, r, ct));
    [HttpPost("subjects")] public async Task<IActionResult> AddSubject([FromBody] SaveEduSubjectRequest r, CancellationToken ct) => R(await admin.SaveSubjectAsync(CurrentUserId, null, r, ct));
    [HttpPut("subjects/{id:long}")] public async Task<IActionResult> EditSubject(long id, [FromBody] SaveEduSubjectRequest r, CancellationToken ct) => R(await admin.SaveSubjectAsync(CurrentUserId, id, r, ct));
    [HttpDelete("topics/{id:long}")] public async Task<IActionResult> DeleteTopic(long id, CancellationToken ct) => R(await admin.DeleteTopicAsync(id, ct));

    [HttpGet("organisations")] public async Task<IActionResult> Organisations([FromQuery] string? status, [FromQuery] string? search, [FromQuery] int page, [FromQuery] int pageSize, CancellationToken ct) => R(await admin.OrganisationsAsync(status, search, page, pageSize, ct));
    [HttpPost("organisations/{id:long}/decide")] public async Task<IActionResult> DecideOrganisation(long id, [FromBody] EduDecisionRequest r, CancellationToken ct) => R(await admin.DecideOrganisationAsync(CurrentUserId, id, r, ct));
    [HttpGet("organisations/{id:long}/notices")] public async Task<IActionResult> OrganisationNotices(long id, CancellationToken ct) => R(await admin.OrganisationNoticesAsync(id, ct));
    [HttpGet("organisations/{id:long}/students")] public async Task<IActionResult> OrganisationStudents(long id, [FromQuery] string? search, [FromQuery] int page, [FromQuery] int pageSize, CancellationToken ct) => R(await admin.OrganisationStudentsAsync(id, search, page, pageSize, ct));
    [HttpPut("organisations/{id:long}/referrals")] public async Task<IActionResult> OrganisationReferrals(long id, [FromBody] SwitchEduOrganisationsRequest r, CancellationToken ct) => R(await admin.OrganisationReferralsAsync(CurrentUserId, id, r.On, ct));
    [HttpPut("organisations/switch")] public async Task<IActionResult> SwitchOrganisations([FromBody] SwitchEduOrganisationsRequest r, CancellationToken ct) => R(await admin.SwitchOrganisationsAsync(CurrentUserId, r.On, ct));

    [HttpGet("tutors")] public async Task<IActionResult> Tutors([FromQuery] string? status, [FromQuery] string? search, [FromQuery] string? country, [FromQuery] int page, [FromQuery] int pageSize, CancellationToken ct) => R(await admin.TutorsAsync(status, search, country, page, pageSize, ct));
    [HttpPost("tutors/{id:long}/decide")] public async Task<IActionResult> DecideTutor(long id, [FromBody] EduDecisionRequest r, CancellationToken ct) => R(await admin.DecideTutorAsync(id, r, ct));

    [HttpGet("questions")] public async Task<IActionResult> Questions([FromQuery] string? status, [FromQuery] long? subjectId, [FromQuery] long? courseId, [FromQuery] string? search, [FromQuery] bool includeCourse, [FromQuery] int page, [FromQuery] int pageSize, CancellationToken ct) => R(await admin.QuestionsAsync(status, subjectId, courseId, search, includeCourse, page, pageSize, ct));
    [HttpPost("questions")] public async Task<IActionResult> AddQuestion([FromBody] SaveEduQuestionRequest r, CancellationToken ct) => R(await admin.SaveQuestionAsync(CurrentUserId, null, r, ct));
    [HttpPut("questions/{id:long}")] public async Task<IActionResult> EditQuestion(long id, [FromBody] SaveEduQuestionRequest r, CancellationToken ct) => R(await admin.SaveQuestionAsync(CurrentUserId, id, r, ct));
    [HttpPost("questions/image"), RequestSizeLimit(1024 * 1024)] public async Task<IActionResult> UploadImage([FromBody] UploadEduImageRequest r, CancellationToken ct) => R(await admin.UploadImageAsync(r, ct));
    [HttpPost("questions/bulk")] public async Task<IActionResult> Bulk([FromBody] BulkEduQuestionsRequest r, CancellationToken ct) => R(await admin.BulkAsync(CurrentUserId, r, ct));
    [HttpPost("questions/decide")] public async Task<IActionResult> Decide([FromBody] EduBulkDecisionRequest r, CancellationToken ct) => R(await admin.DecideQuestionsAsync(CurrentUserId, r, ct));

    [HttpGet("courses")] public async Task<IActionResult> Courses([FromQuery] string? search, [FromQuery] int page, [FromQuery] int pageSize, CancellationToken ct) => R(await admin.CoursesAsync(search, page, pageSize, ct));
    [HttpGet("courses/{id:long}")] public async Task<IActionResult> Course(long id, CancellationToken ct) => R(await admin.CourseAsync(id, ct));
    [HttpGet("courses/rules")] public async Task<IActionResult> CourseRules(CancellationToken ct) => R(await admin.CourseRulesAsync(ct));
    [HttpPost("courses")] public async Task<IActionResult> CreateCourse([FromBody] CreateEduCourseForTutorRequest r, CancellationToken ct) => R(await admin.CreateCourseAsync(CurrentUserId, r, ct));
    [HttpPut("courses/{id:long}")] public async Task<IActionResult> EditCourse(long id, [FromBody] SaveEduCourseRequest r, CancellationToken ct) => R(await admin.EditCourseAsync(CurrentUserId, id, r, ct));
    [HttpGet("courses/{id:long}/set-questions")] public async Task<IActionResult> SetQuestions(long id, [FromQuery] long? setId, [FromQuery] string? search, [FromQuery] bool courseOnly, [FromQuery] int page, [FromQuery] int pageSize, CancellationToken ct) => R(await admin.SetQuestionsAsync(id, setId, search, courseOnly, page, pageSize, ct));
    [HttpPost("courses/{id:long}/questions/bulk")] public async Task<IActionResult> BulkCourse(long id, [FromBody] BulkEduQuestionsRequest r, CancellationToken ct) => R(await admin.BulkCourseQuestionsAsync(CurrentUserId, id, r, ct));
    [HttpPost("courses/{id:long}/sets")] public async Task<IActionResult> AddSet(long id, [FromBody] SaveEduPracticeSetRequest r, CancellationToken ct) => R(await admin.SaveCourseSetAsync(CurrentUserId, id, null, r, ct));
    [HttpPut("courses/{id:long}/sets/{setId:long}")] public async Task<IActionResult> EditSet(long id, long setId, [FromBody] SaveEduPracticeSetRequest r, CancellationToken ct) => R(await admin.SaveCourseSetAsync(CurrentUserId, id, setId, r, ct));
    [HttpPost("courses/{id:long}/suspend")] public async Task<IActionResult> SuspendCourse(long id, [FromBody] SuspendEduRequest r, CancellationToken ct) => R(await admin.SuspendCourseAsync(id, r, ct));
    [HttpPost("certificates/{code}/revoke")] public async Task<IActionResult> Revoke(string code, CancellationToken ct) => R(await edu.RevokeCertificateAsync(CurrentUserId, code, true, ct));

    [HttpGet("users")] public async Task<IActionResult> Users([FromQuery] string? search, [FromQuery] string? country, [FromQuery] string? plan, [FromQuery] int page, [FromQuery] int pageSize, CancellationToken ct) => R(await admin.UsersAsync(search, country, page, pageSize, ct, plan));
    /// <summary>Answers the student who sent this report, and only them.</summary>
    [HttpPost("reports/{id:long}/reply")] public async Task<IActionResult> ReplyToReport(long id, [FromBody] SendEduMessageRequest r, CancellationToken ct) => R(await admin.ReplyToReportAsync(CurrentUserId, id, r.Body, ct));
    /// <summary>Students' "Ask why" questions. Answer one with reports/{id}/reply.</summary>
    [HttpGet("asks")] public async Task<IActionResult> Asks([FromQuery] string? status, [FromQuery] long? subjectId, [FromQuery] int page, [FromQuery] int pageSize, CancellationToken ct) => R(await admin.AsksAsync(status, subjectId, page, pageSize, ct));
    [HttpPost("asks/{id:long}/close")] public async Task<IActionResult> CloseAsk(long id, CancellationToken ct) => R(await admin.CloseAskAsync(CurrentUserId, id, ct));
    // course guide: courses and the UTME subjects they need
    [HttpGet("course-guide")] public async Task<IActionResult> CourseGuide(CancellationToken ct) => R(await admin.CourseGuideAsync(ct));
    [HttpPost("course-guide")] public async Task<IActionResult> AddCourseGuide([FromBody] SaveEduCourseGuideRequest r, CancellationToken ct) => R(await admin.SaveCourseGuideAsync(CurrentUserId, null, r, ct));
    [HttpPut("course-guide/{id:long}")] public async Task<IActionResult> EditCourseGuide(long id, [FromBody] SaveEduCourseGuideRequest r, CancellationToken ct) => R(await admin.SaveCourseGuideAsync(CurrentUserId, id, r, ct));
    [HttpDelete("course-guide/{id:long}")] public async Task<IActionResult> DeleteCourseGuide(long id, CancellationToken ct) => R(await admin.DeleteCourseGuideAsync(CurrentUserId, id, ct));
    [HttpPut("course-guide/order")] public async Task<IActionResult> OrderCourseGuide([FromBody] OrderEduCourseGuideRequest r, CancellationToken ct) => R(await admin.OrderCourseGuideAsync(CurrentUserId, r, ct));
    [HttpPut("course-guide/switch")] public async Task<IActionResult> SwitchCourseGuide([FromBody] SwitchEduCourseGuideRequest r, CancellationToken ct) => R(await admin.SwitchCourseGuideAsync(CurrentUserId, r.On, ct));
    [HttpPut("course-guide/requests")] public async Task<IActionResult> ResolveGuideRequests([FromBody] ResolveEduCourseGuideRequestsRequest r, CancellationToken ct) => R(await admin.ResolveCourseGuideRequestsAsync(CurrentUserId, r, ct));

    // student counsellor
    [HttpGet("counsel")] public async Task<IActionResult> Counsel([FromQuery] string? status, [FromQuery] string? topic, [FromQuery] string? assigned, [FromQuery] int page, [FromQuery] int pageSize, CancellationToken ct) => R(await admin.CounselAsync(CurrentUserId, status, topic, assigned, page, pageSize, ct));
    [HttpPost("counsel/{id:long}/assign")] public async Task<IActionResult> AssignCounsel(long id, [FromBody] AssignEduCounselRequest r, CancellationToken ct) => R(await admin.AssignCounselAsync(CurrentUserId, id, r.CounsellorId, ct));
    [HttpPost("counsel/{id:long}/reply")] public async Task<IActionResult> ReplyCounsel(long id, [FromBody] SendEduMessageRequest r, CancellationToken ct) => R(await admin.ReplyCounselAsync(CurrentUserId, id, r.Body, ct));
    [HttpPost("counsel/{id:long}/close")] public async Task<IActionResult> CloseCounsel(long id, CancellationToken ct) => R(await admin.CloseCounselAsync(CurrentUserId, id, ct));

    [HttpGet("messages")] public async Task<IActionResult> Messages([FromQuery] string? search, [FromQuery] bool unreadOnly, [FromQuery] int page, [FromQuery] int pageSize, CancellationToken ct) => R(await admin.MessagesAsync(search, unreadOnly, page, pageSize, ct));
    [HttpGet("messages/unread")] public async Task<IActionResult> UnreadMessages(CancellationToken ct) => R(await admin.UnreadMessagesAsync(ct));
    [HttpGet("messages/{userId:long}")] public async Task<IActionResult> MessageThread(long userId, CancellationToken ct) => R(await admin.MessageThreadAsync(userId, ct));
    [HttpPost("messages/{userId:long}")] public async Task<IActionResult> SendMessage(long userId, [FromBody] SendEduMessageRequest r, CancellationToken ct) => R(await admin.SendMessageAsync(CurrentUserId, userId, r.Body, ct));
    [HttpPost("messages/{userId:long}/read")] public async Task<IActionResult> ReadMessages(long userId, [FromBody] ReadEduMessagesRequest r, CancellationToken ct) => R(await admin.ReadMessagesAsync(userId, r.UpTo, ct));
    [HttpGet("broadcasts")] public async Task<IActionResult> Broadcasts([FromQuery] int page, [FromQuery] int pageSize, CancellationToken ct) => R(await admin.BroadcastsAsync(page, pageSize, ct));
    [HttpGet("broadcasts/audience")] public async Task<IActionResult> BroadcastAudience([FromQuery] string? audience, [FromQuery] string? country, [FromQuery] string? plan, CancellationToken ct) => R(await admin.BroadcastAudienceAsync(audience, country, plan, ct));
    [HttpPost("broadcasts")] public async Task<IActionResult> CreateBroadcast([FromBody] EduBroadcastRequest r, CancellationToken ct) => R(await admin.CreateBroadcastAsync(CurrentUserId, r, ct));
    [HttpPost("broadcasts/image"), RequestSizeLimit(1024 * 1024)] public async Task<IActionResult> UploadBroadcastImage([FromBody] UploadEduImageRequest r, CancellationToken ct) => R(await edu.UploadBroadcastImageAsync(r, ct));
    [HttpPost("broadcasts/test")] public async Task<IActionResult> TestBroadcast([FromBody] EduBroadcastRequest r, CancellationToken ct) => R(await admin.TestBroadcastAsync(CurrentUserId, r, ct));
    [HttpPost("broadcasts/{id:long}/cancel")] public async Task<IActionResult> CancelBroadcast(long id, CancellationToken ct) => R(await admin.CancelBroadcastAsync(CurrentUserId, id, ct));
    /// <summary>Sends a broadcast again to the people whose email failed, and nobody else.</summary>
    [HttpPost("broadcasts/{id:long}/resend-missed")] public async Task<IActionResult> ResendMissed(long id, CancellationToken ct) => R(await admin.ResendMissedBroadcastAsync(id, ct));
    [HttpGet("reviews")] public async Task<IActionResult> Reviews([FromQuery] string? status, [FromQuery] int? stars, [FromQuery] int page, [FromQuery] int pageSize, CancellationToken ct) => R(await admin.ReviewsAsync(status, stars, page, pageSize, ct));
    [HttpPut("reviews/settings")] public async Task<IActionResult> ReviewSettings([FromBody] EduReviewSettings r, CancellationToken ct) => R(await admin.SaveReviewSettingsAsync(CurrentUserId, r, ct));
    [HttpPost("reviews/{id:long}/decide")] public async Task<IActionResult> DecideReview(long id, [FromBody] DecideEduReviewRequest r, CancellationToken ct) => R(await admin.DecideReviewAsync(CurrentUserId, id, r, ct));
    [HttpPut("users/{userId:long}/plan")] public async Task<IActionResult> Plan(long userId, [FromBody] GrantEduPlanRequest r, CancellationToken ct) => R(await admin.GrantPlanAsync(CurrentUserId, userId, r, ct));
    /// <summary>Records a payment made outside the app (bank transfer, cash, POS) and gives the plan it paid for.</summary>
    [HttpPost("users/{userId:long}/payments")] public async Task<IActionResult> RecordPayment(long userId, [FromBody] RecordEduPaymentRequest r, CancellationToken ct) => R(await admin.RecordPaymentAsync(CurrentUserId, userId, r, ct));
    [HttpPost("users/{userId:long}/checkout-reminders")] public async Task<IActionResult> CheckoutReminders(long userId, [FromBody] EduCheckoutRemindersRequest r, CancellationToken ct) => R(await admin.SetCheckoutRemindersAsync(CurrentUserId, userId, r, ct));
    [HttpPost("users/{userId:long}/suspend")] public async Task<IActionResult> Suspend(long userId, [FromBody] SuspendEduRequest r, CancellationToken ct) => R(await admin.SuspendUserAsync(userId, r, ct));
    /// <summary>Undoes a grant or a recorded payment made by mistake: takes the days back off and reverses any referral earning.</summary>
    [HttpPost("payments/{id:long}/void")] public async Task<IActionResult> VoidPayment(long id, [FromBody] VoidEduPaymentRequest r, CancellationToken ct) => R(await admin.VoidPaymentAsync(CurrentUserId, id, r, ct));
    /// <summary>Emails the people whose checkout is still pending a reminder to finish paying, once each.</summary>
    [HttpPost("payments/remind-pending")] public async Task<IActionResult> RemindPending([FromBody] RemindPendingEduRequest r, CancellationToken ct) => R(await admin.RemindPendingAsync(CurrentUserId, r, ct));
    [HttpGet("payments")] public async Task<IActionResult> Payments([FromQuery] EduPaymentQuery query, CancellationToken ct) => R(await admin.PaymentsAsync(query, ct));

    [HttpGet("earnings")] public async Task<IActionResult> Earnings([FromQuery] string? search, [FromQuery] int page, [FromQuery] int pageSize, CancellationToken ct) => R(await admin.EarningsAsync(search, page, pageSize, ct));
    [HttpPut("earnings/settings")] public async Task<IActionResult> EarningsSettings([FromBody] EduEarningsSettings r, CancellationToken ct) => R(await admin.SaveEarningsSettingsAsync(CurrentUserId, r, ct));
    [HttpGet("withdrawals")] public async Task<IActionResult> Withdrawals([FromQuery] string? status, [FromQuery] int page, [FromQuery] int pageSize, CancellationToken ct) => R(await admin.WithdrawalsAsync(status, page, pageSize, ct));
    [HttpPost("withdrawals/{id:long}/approve")] public async Task<IActionResult> ApproveWithdrawal(long id, CancellationToken ct) => R(await admin.ApproveWithdrawalAsync(CurrentUserId, id, ct));
    [HttpPost("withdrawals/{id:long}/reject")] public async Task<IActionResult> RejectWithdrawal(long id, [FromBody] EduWithdrawalDecisionRequest r, CancellationToken ct) => R(await admin.RejectWithdrawalAsync(CurrentUserId, id, r.Reason, ct));
    [HttpPost("withdrawals/{id:long}/otp")] public async Task<IActionResult> WithdrawalOtp(long id, [FromBody] EduWithdrawalOtpRequest r, CancellationToken ct) => R(await admin.FinalizeWithdrawalAsync(id, r.Otp, ct));
    [HttpPost("withdrawals/{id:long}/refresh")] public async Task<IActionResult> RefreshWithdrawal(long id, CancellationToken ct) => R(await admin.RefreshWithdrawalAsync(id, ct));
}
