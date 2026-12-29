namespace AutVent.CorePlatform.Api.Common.Requests;

// ---------------------------------------------------------------- AutVent Edu

public sealed class SaveEduProfileRequest
{
    public bool IsStudent { get; init; }
    public bool IsParent { get; init; }
    public List<long>? TargetExamIds { get; init; }
    public List<long>? SubjectIds { get; init; }
    /// <summary>ISO 3166-1 alpha-2 code, e.g. NG. Required for a new profile.</summary>
    public string? Country { get; init; }
}

public sealed class ApplyEduTutorRequest
{
    public string DisplayName { get; init; } = string.Empty;
    public string? Bio { get; init; }
    public string? Qualifications { get; init; }
    public List<long>? SubjectIds { get; init; }
    /// <summary>ISO 3166-1 alpha-2 code, e.g. NG. Required for a new application.</summary>
    public string? Country { get; init; }
}

/// <summary>A practice made of the questions the student last got wrong.</summary>
public sealed class StartEduMistakesRequest
{
    /// <summary>Empty for every subject.</summary>
    public long? SubjectId { get; init; }
    public int Count { get; init; } = 20;
}

public sealed class StartEduPracticeRequest
{
    public long SubjectId { get; init; }
    /// <summary>Several subjects mixed together. When empty, SubjectId is used.</summary>
    public List<long>? SubjectIds { get; init; }
    public long? ExamId { get; init; }
    /// <summary>Only with one subject.</summary>
    public long? TopicId { get; init; }
    public int Count { get; init; } = 20;
    /// <summary>0 = untimed.</summary>
    public int Minutes { get; init; }
}

public sealed class StartEduMockRequest
{
    public long ExamId { get; init; }
    public List<long> SubjectIds { get; init; } = [];
}

public sealed class SaveEduAnswersRequest
{
    /// <summary>Item index → chosen option, as shown.</summary>
    public Dictionary<int, int> Answers { get; init; } = [];
    /// <summary>Item index → what the student typed, for questions without options. Blank clears it.</summary>
    public Dictionary<int, string?>? Typed { get; init; }
    /// <summary>Every item flagged to come back to. Null leaves the saved flags alone.</summary>
    public List<int>? Flagged { get; init; }
}

public sealed class SendEduMessageRequest
{
    public string? Body { get; init; }
}

public sealed class ReadEduMessagesRequest
{
    /// <summary>The last message that was on screen.</summary>
    public long UpTo { get; init; }
}

public sealed class ReportEduQuestionRequest
{
    public int Index { get; init; }
    /// <summary>WrongAnswer, Unclear, Mistake or Other.</summary>
    public string? Reason { get; init; }
    public string? Note { get; init; }
}

public sealed class AskWhyEduRequest
{
    public int Index { get; init; }
    public string? Question { get; init; }
}

/// <summary>A question for a student counsellor (see EduCounselRequest).</summary>
public sealed class AskEduCounsellorRequest
{
    /// <summary>Course, Subjects, Admission, Study or Other.</summary>
    public string? Topic { get; init; }
    public string? Question { get; init; }
    public string? CourseWanted { get; init; }
    public string? SchoolWanted { get; init; }
}

public sealed class AssignEduCounselRequest
{
    /// <summary>An admin with Edu access, or null to leave it for anyone.</summary>
    public long? CounsellorId { get; init; }
}

/// <summary>A course in the course guide (see EduCourseGuide).</summary>
public sealed class SaveEduCourseGuideRequest
{
    public string? Course { get; init; }
    /// <summary>The subjects to sit, in order. Use of English is usually the first.</summary>
    public List<string>? Subjects { get; init; }
    public string? Note { get; init; }
    /// <summary>Sciences, Social sciences, Arts, or blank.</summary>
    public string? Field { get; init; }
    /// <summary>Students can see it (while the course guide is switched on).</summary>
    public bool Published { get; init; } = true;
    /// <summary>Students' requests this course answers. They're marked added once it's saved and shown.</summary>
    public List<long>? RequestIds { get; init; }
}

public sealed class OrderEduCourseGuideRequest
{
    /// <summary>Every course's id, in the order students should see them.</summary>
    public List<long>? Ids { get; init; }
}

public sealed class SwitchEduCourseGuideRequest
{
    public bool On { get; init; }
}

/// <summary>A student asking for a course the guide doesn't have.</summary>
public sealed class AskEduCourseGuideRequest
{
    public string? Course { get; init; }
    public string? Note { get; init; }
}

/// <summary>Marks students' course requests as added, or closes them.</summary>
public sealed class ResolveEduCourseGuideRequestsRequest
{
    public List<long>? Ids { get; init; }
    /// <summary>Added or Closed.</summary>
    public string? Status { get; init; }
    /// <summary>For Added: the published guide course the students meant, which may go by another name.</summary>
    public long? CourseId { get; init; }
}

/// <summary>A rating of Edu itself (see EduReview).</summary>
public sealed class RateEduRequest
{
    public int Stars { get; init; }
    public string? Comment { get; init; }
    public bool CanShare { get; init; }
    /// <summary>Students who let us share it: Adult or ParentAgreed.</summary>
    public string? ShareBasis { get; init; }
}

public sealed class DecideEduReviewRequest
{
    /// <summary>approve (also to change the wording of one already approved) or hide.</summary>
    public string Decision { get; init; } = string.Empty;
    /// <summary>approve only: the ratedAtUtc of the review the admin was looking at, so a version they haven't read can't be approved.</summary>
    public DateTime? RatedAtUtc { get; init; }
    /// <summary>approve only: the website's wording. Blank, or the same as the comment, shows it as written.</summary>
    public string? PublicComment { get; init; }
}

public sealed class CheckEduAnswerRequest
{
    public int Index { get; init; }
    public int Choice { get; init; }
    /// <summary>The typed answer, for a question without options.</summary>
    public string? Typed { get; init; }
}

public sealed class LinkEduChildRequest
{
    public string Code { get; init; } = string.Empty;
}

public sealed class JoinEduCourseRequest
{
    public string Code { get; init; } = string.Empty;
}

public sealed class SaveEduQuestionRequest
{
    public long SubjectId { get; init; }
    public long? TopicId { get; init; }
    /// <summary>Or a topic name: found or created under the subject.</summary>
    public string? TopicName { get; init; }
    public List<long>? ExamIds { get; init; }
    public string Text { get; init; } = string.Empty;
    public List<string> Options { get; init; } = [];
    public int AnswerIndex { get; init; }
    /// <summary>Choice (default) or Typed. Fixed once the question is saved.</summary>
    public string? Kind { get; init; }
    /// <summary>Typed only: every answer that counts as right, the main one first.</summary>
    public List<string>? Accepted { get; init; }
    /// <summary>Typed only: capitals must match.</summary>
    public bool MatchCase { get; init; }
    public string? Explanation { get; init; }
    /// <summary>The address the diagram upload returned. Blank removes it.</summary>
    public string? ImageUrl { get; init; }
    public string? Difficulty { get; init; }
    public int? Year { get; init; }
    /// <summary>Tutors only: keep the question inside one of their courses.</summary>
    public long? CourseId { get; init; }
}

/// <summary>A picture, e.g. a diagram for a question or a flier for a broadcast: a PNG, JPEG or WebP, base64.</summary>
public sealed class UploadEduImageRequest
{
    public string? Data { get; init; }
}

/// <summary>
/// Rows from a CSV upload. Subject and exams by name or code; answer as a letter (A–E), or with no options the
/// answer itself, several split by |.
/// </summary>
public sealed class BulkEduQuestionsRequest
{
    public long? CourseId { get; init; }
    public List<EduQuestionRow> Rows { get; init; } = [];
}

public sealed class EduQuestionRow
{
    public string? Subject { get; init; }
    public string? Topic { get; init; }
    /// <summary>"WAEC|NECO", blank for any exam.</summary>
    public string? Exams { get; init; }
    public string? Question { get; init; }
    public string? OptionA { get; init; }
    public string? OptionB { get; init; }
    public string? OptionC { get; init; }
    public string? OptionD { get; init; }
    public string? OptionE { get; init; }
    public string? Answer { get; init; }
    /// <summary>"typed" when students type the answer. Not needed if the options are blank, unless the answer is a lone A–E.</summary>
    public string? Type { get; init; }
    /// <summary>"yes" when capitals must match in a typed answer.</summary>
    public string? MatchCase { get; init; }
    public string? Explanation { get; init; }
    public string? Difficulty { get; init; }
    public int? Year { get; init; }
}

public class SaveEduCourseRequest
{
    public string Title { get; init; } = string.Empty;
    public string? Description { get; init; }
    public long SubjectId { get; init; }
    public long? ExamId { get; init; }
    public bool IsListed { get; init; }
    public bool CertificatesEnabled { get; init; }
    public int PassMark { get; init; } = 50;
    /// <summary>What a student pays to join; 0 or null is free.</summary>
    public decimal? PriceNaira { get; init; }
}

/// <summary>AutVent's admin setting up a course for a tutor.</summary>
public sealed class CreateEduCourseForTutorRequest : SaveEduCourseRequest
{
    public long TutorUserId { get; init; }
}

public sealed class SaveEduPracticeSetRequest
{
    public string Title { get; init; } = string.Empty;
    public string? Instructions { get; init; }
    public List<long>? QuestionIds { get; init; }
    public int RandomCount { get; init; }
    public int DurationMinutes { get; init; }
    public int MaxAttempts { get; init; }
    public DateTime? OpensAtUtc { get; init; }
    public DateTime? ClosesAtUtc { get; init; }
    public bool IsPublished { get; init; }
}

public sealed class AddEduCourseStudentRequest
{
    public string Email { get; init; } = string.Empty;
}

public sealed class IssueEduCertificateRequest
{
    public long UserId { get; init; }
    public string? Note { get; init; }
}

// ---------------------------------------------------------------- admin

public sealed class SaveEduExamRequest
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public int CombinedDurationMinutes { get; init; }
    public int MaxSubjectsPerMock { get; init; } = 1;
    public int SortOrder { get; init; }
    public bool IsActive { get; init; } = true;
    /// <summary>Replaces the exam's subject list when given.</summary>
    public List<EduExamSubjectInput>? Subjects { get; init; }
}

public sealed class EduExamSubjectInput
{
    public long SubjectId { get; init; }
    public int QuestionCount { get; init; } = 50;
    public int DurationMinutes { get; init; } = 60;
    public bool IsCompulsory { get; init; }
}

public sealed class SaveEduSubjectRequest
{
    public string Name { get; init; } = string.Empty;
    public string? Code { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; } = true;
    /// <summary>Topic names to add (existing ones are kept).</summary>
    public List<string>? AddTopics { get; init; }
}

/// <summary>A school, tutorial centre or other group registering, or changing its details before AutVent approves it.</summary>
public sealed class SaveEduOrganisationRequest
{
    public string? Name { get; init; }
    public string? Type { get; init; }
    public string? Country { get; init; }
    public string? State { get; init; }
    public string? ContactName { get; init; }
    public string? ContactPhone { get; init; }
    public int ExpectedStudents { get; init; }
    public string? Website { get; init; }
}

public sealed class JoinEduOrganisationRequest
{
    public string? Code { get; init; }
    /// <summary>The student has read what the organisation will see, and agrees.</summary>
    public bool Agreed { get; init; }
}

/// <summary>An announcement to all an organisation's students.</summary>
public sealed class SendEduOrganisationNoticeRequest
{
    public string? Title { get; init; }
    public string? Body { get; init; }
    /// <summary>Also email it to the students who take news by email.</summary>
    public bool Email { get; init; }
}

/// <summary>Invites several people at once.</summary>
public sealed class InviteToEduOrganisationRequest
{
    public List<string>? Emails { get; init; }
    /// <summary>Student or Tutor.</summary>
    public string? Role { get; init; }
}

public sealed class SendEduOrganisationMessageRequest
{
    public string? Body { get; init; }
    /// <summary>The announcement a student is replying to.</summary>
    public long? NoticeId { get; init; }
}

/// <summary>Which code to replace.</summary>
public sealed class NewEduOrganisationCodeRequest
{
    /// <summary>Student or Tutor.</summary>
    public string? Role { get; init; }
}

/// <summary>Turns something on or off.</summary>
public sealed class SwitchEduOrganisationsRequest
{
    public bool On { get; init; }
}

public sealed class EduDecisionRequest
{
    /// <summary>approve, reject, suspend or reinstate.</summary>
    public string Decision { get; init; } = string.Empty;
    public string? Note { get; init; }
}

public sealed class EduBulkDecisionRequest
{
    public List<long> Ids { get; init; } = [];
    public string Decision { get; init; } = string.Empty;
    public string? Note { get; init; }
}

public sealed class GrantEduPlanRequest
{
    /// <summary>Plan code, or null to move the user back to the free plan.</summary>
    public string? PlanCode { get; init; }
    public int Days { get; init; } = 30;
}

/// <summary>A payment a student (or someone for them) made outside the app, recorded by an admin.</summary>
public sealed class RecordEduPaymentRequest
{
    public string PlanCode { get; init; } = string.Empty;
    /// <summary>Days of the plan; 0 or missing means the plan's own length.</summary>
    public int Days { get; init; }
    /// <summary>What was paid, in naira.</summary>
    public decimal Amount { get; init; }
    /// <summary>BankTransfer, Cash, Pos or Other.</summary>
    public string Method { get; init; } = string.Empty;
    public string? ExternalReference { get; init; }
    public string? Note { get; init; }
    /// <summary>When the money came in; missing means now.</summary>
    public DateTime? PaidAtUtc { get; init; }
}

/// <summary>Filters for the admin's Edu payments list.</summary>
public sealed class EduPaymentQuery
{
    /// <summary>Paid, Pending, Failed or Voided; empty for all.</summary>
    public string? Status { get; init; }
    /// <summary>paystack, recorded, grant or offline (recorded and grants); empty for all.</summary>
    public string? Source { get; init; }
    /// <summary>A student's name or email, a reference or a bank reference.</summary>
    public string? Search { get; init; }
    /// <summary>Paid (or started) on or after this.</summary>
    public DateTime? From { get; init; }
    /// <summary>Before this.</summary>
    public DateTime? To { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; }
}

/// <summary>Email the people whose checkout is still pending, on the Payments page's filter.</summary>
public sealed class RemindPendingEduRequest
{
    public string? Source { get; init; }
    public string? Search { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    /// <summary>True to only list who would get it, without sending.</summary>
    public bool Preview { get; init; }
    /// <summary>People unticked for this send only (the payer's user id).</summary>
    public List<long>? ExcludeUserIds { get; init; }
}

/// <summary>Turn checkout reminders off (or back on) for one person, for good.</summary>
public sealed class EduCheckoutRemindersRequest
{
    public bool Off { get; init; }
}

public sealed class VoidEduPaymentRequest
{
    /// <summary>Why it's being voided. Required.</summary>
    public string Reason { get; init; } = string.Empty;
}

public sealed class SuspendEduRequest
{
    public bool Suspended { get; init; }
    public string? Reason { get; init; }
}

public sealed class SaveEduEmailSettingsRequest
{
    public bool? Results { get; init; }
    public bool? ChildResults { get; init; }
    public bool? WeeklySummary { get; init; }
    /// <summary>News and invitations from AutVent (broadcasts).</summary>
    public bool? News { get; init; }
}

/// <summary>From the link in an email: no sign-in, the token says whose emails.</summary>
public sealed class SetEduEmailByTokenRequest
{
    public string? Token { get; init; }
    /// <summary>results, child or weekly.</summary>
    public string? Kind { get; init; }
    public bool? On { get; init; }
}

/// <summary>An Edu broadcast from AutVent's admin (see EduBroadcast). SendAtUtc null or past means now.</summary>
public sealed class EduBroadcastRequest
{
    public string? Subject { get; init; }
    public string? Eyebrow { get; init; }
    public string? Heading { get; init; }
    public string? Message { get; init; }
    public DateTime? EventAtUtc { get; init; }
    public string? Location { get; init; }
    public string? ButtonLabel { get; init; }
    public string? ButtonLink { get; init; }
    /// <summary>The address the broadcast image upload returned.</summary>
    public string? ImageUrl { get; init; }
    public string? ImageAlt { get; init; }
    public string? Audience { get; init; }
    public string? Country { get; init; }
    public string? Plan { get; init; }
    public DateTime? SendAtUtc { get; init; }
}

/// <summary>Someone paying through a student's "pay for me" link.</summary>
public sealed class PayEduLinkRequest
{
    /// <summary>Where Paystack sends the receipt.</summary>
    public string? Email { get; init; }
}
