namespace AutVent.CorePlatform.Domain.Entities;

// AutVent Edu (edu.autvent.com): exam practice for students (WAEC, NECO, JAMB…), courses run by tutors,
// certificates, and parents following their children's scores. Not tied to a workspace: every record
// belongs to a user.

/// <summary>An exam students prepare for (WAEC, NECO, JAMB UTME…).</summary>
public class EduExam : BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    /// <summary>Time for a mock that covers several subjects at once (JAMB's 2 hours). 0 adds up the subjects' own times.</summary>
    public int CombinedDurationMinutes { get; set; }
    /// <summary>Most subjects in one mock (JAMB: 4).</summary>
    public int MaxSubjectsPerMock { get; set; } = 1;
    public int SortOrder { get; set; }
}

public class EduSubject : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>A subject as it is sat in one exam: how many questions a mock draws and how long it gets.</summary>
public class EduExamSubject : BaseEntity
{
    public long ExamId { get; set; }
    public long SubjectId { get; set; }
    public int QuestionCount { get; set; } = 50;
    public int DurationMinutes { get; set; } = 60;
    /// <summary>Always part of a mock for this exam (Use of English in JAMB).</summary>
    public bool IsCompulsory { get; set; }
}

public class EduTopic : BaseEntity
{
    public long SubjectId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}

public static class EduQuestionStatus
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
}

public static class EduQuestionKind
{
    /// <summary>The student picks one of the options.</summary>
    public const string Choice = "Choice";
    /// <summary>No options: the student types the answer.</summary>
    public const string Typed = "Typed";
}

/// <summary>One question in the bank, with a diagram if it needs one: pick an option, or type the answer. The kind never changes once saved.</summary>
public class EduQuestion : BaseEntity
{
    public long SubjectId { get; set; }
    public long? TopicId { get; set; }
    /// <summary>Exams the question suits, as "|1|3|". Empty means any exam.</summary>
    public string ExamTags { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    /// <summary>A diagram or graph shown under the question, uploaded through AutVent.</summary>
    public string? ImageUrl { get; set; }
    /// <summary>Choice or Typed.</summary>
    public string Kind { get; set; } = EduQuestionKind.Choice;
    /// <summary>Typed only: every answer that counts as right, the main one first.</summary>
    public string AcceptedJson { get; set; } = "[]";
    /// <summary>Typed only: capitals must match (German nouns, sie and Sie).</summary>
    public bool MatchCase { get; set; }
    /// <summary>["option A","option B",…], 2 to 5 options; empty for a typed question.</summary>
    public string OptionsJson { get; set; } = "[]";
    /// <summary>Index into the options of the right one.</summary>
    public int AnswerIndex { get; set; }
    public string? Explanation { get; set; }
    /// <summary>Easy, Medium or Hard.</summary>
    public string Difficulty { get; set; } = "Medium";
    /// <summary>Past-question year, if it is one.</summary>
    public int? Year { get; set; }
    public long AuthorUserId { get; set; }
    public string AuthorName { get; set; } = string.Empty;
    /// <summary>Admin or Tutor.</summary>
    public string AuthorKind { get; set; } = "Tutor";
    /// <summary>Set when the question belongs to one tutor's course only; never served in open practice.</summary>
    public long? CourseId { get; set; }
    public string Status { get; set; } = EduQuestionStatus.Pending;
    public string? ReviewNote { get; set; }
    public string? ReviewedByName { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public int TimesServed { get; set; }
    public int TimesCorrect { get; set; }
}

/// <summary>A user's Edu profile: student and/or parent, what they prepare for, and their plan.</summary>
public class EduProfile : BaseEntity
{
    public long UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public bool IsStudent { get; set; }
    public bool IsParent { get; set; }
    public string TargetExamIdsJson { get; set; } = "[]";
    public string SubjectIdsJson { get; set; } = "[]";
    /// <summary>Paid plan code; null is the free plan.</summary>
    public string? PlanCode { get; set; }
    public DateTime? PlanExpiresAtUtc { get; set; }
    /// <summary>Short code the student gives a parent so the parent can follow their scores.</summary>
    public string? ParentLinkCode { get; set; }
    /// <summary>Set by AutVent's admin: the user can't use Edu.</summary>
    public bool IsSuspended { get; set; }
    public string? SuspendedReason { get; set; }
    /// <summary>ISO 3166-1 alpha-2 code, e.g. NG. Chosen at sign-up.</summary>
    public string Country { get; set; } = "NG";

    // Emails. Each person turns their own on or off (Account page, or the link in each email).
    /// <summary>Email me my own mock exam and course test results.</summary>
    public bool EmailResults { get; set; } = true;
    /// <summary>Parents: email me when a child I follow finishes a mock exam or course test.</summary>
    public bool EmailChildResults { get; set; } = true;
    /// <summary>Parents: a summary of each child's week, on Mondays.</summary>
    public bool EmailWeeklySummary { get; set; } = true;
    /// <summary>News and invitations AutVent sends to everyone on Edu (seminars, classes): see EduBroadcast.</summary>
    public bool EmailNews { get; set; } = true;
    /// <summary>Set by an admin: never send this person a reminder to finish a checkout.</summary>
    public bool NoCheckoutReminders { get; set; }
    /// <summary>Secret in each email's "stop these emails" link, so it works without signing in.</summary>
    public string? EmailToken { get; set; }
    public DateTime? WeeklySummarySentAtUtc { get; set; }
}

public static class EduBroadcastStatus
{
    /// <summary>Waiting for its send time.</summary>
    public const string Scheduled = "Scheduled";
    /// <summary>Being handed to the email queue right now.</summary>
    public const string Sending = "Sending";
    public const string Sent = "Sent";
    public const string Cancelled = "Cancelled";
}

/// <summary>
/// An email AutVent's admin sends to people on Edu, e.g. an invitation to a seminar or a class.
/// Goes to the audience chosen, minus anyone suspended or who turned off news and invitations.
/// </summary>
public class EduBroadcast : BaseEntity
{
    public string Subject { get; set; } = string.Empty;
    /// <summary>Small line above the heading, e.g. "Free seminar".</summary>
    public string Eyebrow { get; set; } = string.Empty;
    public string Heading { get; set; } = string.Empty;
    /// <summary>Plain text; blank lines start new paragraphs.</summary>
    public string Message { get; set; } = string.Empty;
    /// <summary>When the seminar or class happens, if it's for one.</summary>
    public DateTime? EventAtUtc { get; set; }
    /// <summary>Where: a venue, or "Online".</summary>
    public string? Location { get; set; }
    public string? ButtonLabel { get; set; }
    public string? ButtonLink { get; set; }
    /// <summary>A picture above the message, e.g. a flier. Always one uploaded here.</summary>
    public string? ImageUrl { get; set; }
    /// <summary>What the picture says, for people whose email app doesn't show it. The heading when blank.</summary>
    public string? ImageAlt { get; set; }

    /// <summary>everyone, students, parents or tutors.</summary>
    public string Audience { get; set; } = "everyone";
    /// <summary>ISO country code, or null for every country.</summary>
    public string? Country { get; set; }
    /// <summary>Students only: paid (on a paid plan), free (not on one), or null for both.</summary>
    public string? Plan { get; set; }

    public string Status { get; set; } = EduBroadcastStatus.Scheduled;
    public DateTime SendAtUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }
    public int Recipients { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
}

public static class EduTutorStatus
{
    public const string Applied = "Applied";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Suspended = "Suspended";
}

/// <summary>A tutor: applies, AutVent approves, then they upload questions and run courses.</summary>
public class EduTutor : BaseEntity
{
    public long UserId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string? Bio { get; set; }
    public string? Qualifications { get; set; }
    public string SubjectIdsJson { get; set; } = "[]";
    public string Status { get; set; } = EduTutorStatus.Applied;
    public string? ReviewNote { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    /// <summary>ISO 3166-1 alpha-2 code, e.g. NG. Chosen at sign-up.</summary>
    public string Country { get; set; } = "NG";
}

/// <summary>One sitting: open practice, a timed mock, or a tutor's practice set.</summary>
public class EduSession : BaseEntity
{
    public long UserId { get; set; }
    /// <summary>Practice, Mock or Course.</summary>
    public string Mode { get; set; } = "Practice";
    public string Title { get; set; } = string.Empty;
    public long? ExamId { get; set; }
    public string SubjectIdsJson { get; set; } = "[]";
    public long? CourseId { get; set; }
    public long? PracticeSetId { get; set; }
    /// <summary>[{"q":12,"o":[2,0,1,3]}]: question ids, each with the order its options are shown in.</summary>
    public string ItemsJson { get; set; } = "[]";
    /// <summary>{"0":2,"5":1}: item index → chosen option as shown.</summary>
    public string AnswersJson { get; set; } = "{}";
    /// <summary>Item index → what the student typed, for questions without options.</summary>
    public string TypedJson { get; set; } = "{}";
    /// <summary>Item indexes the student has already checked in practice (their answer is locked).</summary>
    public string CheckedJson { get; set; } = "[]";
    /// <summary>Item indexes the student flagged to come back to.</summary>
    public string FlaggedJson { get; set; } = "[]";
    public int QuestionCount { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime? DeadlineUtc { get; set; }
    public DateTime? SubmittedAtUtc { get; set; }
    /// <summary>InProgress or Submitted.</summary>
    public string Status { get; set; } = "InProgress";
    public int Score { get; set; }
    /// <summary>[{"subjectId":1,"name":"Maths","score":8,"total":10}]</summary>
    public string BreakdownJson { get; set; } = "[]";
    public bool TimeRanOut { get; set; }
}

/// <summary>When a user last saw a question, so draws prefer ones they haven't seen (or saw longest ago).</summary>
public class EduSeen : BaseEntity
{
    public long UserId { get; set; }
    public long QuestionId { get; set; }
    public DateTime SeenAtUtc { get; set; }
}

public static class EduReportReason
{
    /// <summary>Nothing is wrong: the student wants the answer explained.</summary>
    public const string AskWhy = "AskWhy";
}

/// <summary>A student saying something is wrong with a question, or asking why its answer is right. AutVent's admins see it until they close it.</summary>
public class EduQuestionReport : BaseEntity
{
    public long QuestionId { get; set; }
    public long UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    /// <summary>WrongAnswer, Unclear, Mistake or Other; or <see cref="EduReportReason.AskWhy"/>.</summary>
    public string Reason { get; set; } = "Other";
    public string? Note { get; set; }
    /// <summary>The test an "Ask why" came from and the question's place in it, to show the options as the student saw them.</summary>
    public long? SessionId { get; set; }
    public int? SessionIndex { get; set; }
    public DateTime? ResolvedAtUtc { get; set; }
    public string? ResolvedByName { get; set; }
}

/// <summary>The one private conversation between AutVent and a person on Edu. Made when AutVent first writes to them.</summary>
public class EduConversation : BaseEntity
{
    public long UserId { get; set; }
    public DateTime? LastMessageAtUtc { get; set; }
    /// <summary>Start of the latest message, for the admin list.</summary>
    public string? LastMessagePreview { get; set; }
    public bool LastFromAutVent { get; set; }
    /// <summary>The last message the student has opened; AutVent's messages after it are unread.</summary>
    public long StudentReadId { get; set; }
    /// <summary>The last message anyone at AutVent has opened; the student's messages after it are unread.</summary>
    public long AdminReadId { get; set; }
}

public class EduMessage : BaseEntity
{
    public long ConversationId { get; set; }
    public long SenderUserId { get; set; }
    public string SenderName { get; set; } = string.Empty;
    public bool FromAutVent { get; set; }
    public string Body { get; set; } = string.Empty;
    /// <summary>Set when AutVent is answering a question the student reported.</summary>
    public long? ReportId { get; set; }
    /// <summary>Set when a counsellor is answering what the student asked them.</summary>
    public long? CounselRequestId { get; set; }
    public long? QuestionId { get; set; }
    /// <summary>The question as it read when AutVent replied.</summary>
    public string? QuestionText { get; set; }
}

public static class EduCounselTopic
{
    public const string Course = "Course";
    public const string Subjects = "Subjects";
    public const string Admission = "Admission";
    public const string Study = "Study";
    public const string Other = "Other";
    public static readonly string[] All = [Course, Subjects, Admission, Study, Other];
}

public static class EduCounselStatus
{
    /// <summary>Waiting for a counsellor, whether or not it's been given to one.</summary>
    public const string Open = "Open";
    public const string Answered = "Answered";
    /// <summary>AutVent closed it without a reply.</summary>
    public const string Closed = "Closed";
    /// <summary>The student took it back before anyone answered.</summary>
    public const string Withdrawn = "Withdrawn";
}

/// <summary>
/// What a student asks a student counsellor: choosing a course, subject combinations, admission, how to study. Not emotional
/// counselling. The answer is an <see cref="EduMessage"/>, so they can write back.
/// </summary>
public class EduCounselRequest : BaseEntity
{
    public long UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string Topic { get; set; } = EduCounselTopic.Other;
    public string Question { get; set; } = string.Empty;
    /// <summary>What they'd like to study and where, when they say.</summary>
    public string? CourseWanted { get; set; }
    public string? SchoolWanted { get; set; }
    public string Status { get; set; } = EduCounselStatus.Open;
    /// <summary>The admin who should answer. Anyone with Edu access still can.</summary>
    public long? AssignedToUserId { get; set; }
    public string? AssignedToName { get; set; }
    public DateTime? ClosedAtUtc { get; set; }
    public string? ClosedByName { get; set; }
}

public static class EduCourseGuideField
{
    public const string Sciences = "Sciences";
    public const string SocialSciences = "Social sciences";
    public const string Arts = "Arts";
    public static readonly string[] All = [Sciences, SocialSciences, Arts];
}

/// <summary>
/// One course in the course guide: a university course and the UTME (JAMB) subjects it needs. AutVent's admin writes, orders
/// and publishes the list (IsActive = published); students only ever see published courses, and only while the
/// course guide is switched on (EduFeatures.CourseGuide).
/// </summary>
public class EduCourseGuide : BaseEntity
{
    public string Course { get; set; } = string.Empty;
    /// <summary>
    /// The subjects to sit, in order, as a JSON array of text, e.g. ["Use of English","Mathematics","Physics","Chemistry"].
    /// Free text, so one can read "Any other social science subject".
    /// </summary>
    public string SubjectsJson { get; set; } = "[]";
    /// <summary>Anything else a student should know, shown under the subjects.</summary>
    public string? Note { get; set; }
    /// <summary>One of <see cref="EduCourseGuideField.All"/>, for the filter. Blank = only under All.</summary>
    public string? Field { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>A student saying their course isn't in the course guide (<see cref="EduCourseGuide"/>), so AutVent can add it.</summary>
public class EduCourseGuideRequest : BaseEntity
{
    public long UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    /// <summary>The course as the student wrote it.</summary>
    public string Course { get; set; } = string.Empty;
    /// <summary>The course in lower case with single spaces: the same course asked by different students shares it.</summary>
    public string CourseKey { get; set; } = string.Empty;
    /// <summary>Anything else they said, like the subjects they think it needs or their university.</summary>
    public string? Note { get; set; }
    public string Status { get; set; } = EduCourseGuideRequestStatus.Open;
    public DateTime? ClosedAtUtc { get; set; }
    public string? ClosedByName { get; set; }
    /// <summary>Once Added: the guide course (<see cref="EduCourseGuide"/>) that answers it, which may go by another name.</summary>
    public long? GuideCourseId { get; set; }
}

public static class EduCourseGuideRequestStatus
{
    public const string Open = "Open";
    /// <summary>The course is in the guide now.</summary>
    public const string Added = "Added";
    /// <summary>Closed without adding a course, e.g. it was already there under another name.</summary>
    public const string Closed = "Closed";
}

public static class EduReviewStatus
{
    /// <summary>They were asked and chose "Not now". No rating yet.</summary>
    public const string Skipped = "Skipped";
    /// <summary>Rated; AutVent hasn't decided whether to show it.</summary>
    public const string New = "New";
    /// <summary>May be shown on the website. Only possible when they agreed to share it.</summary>
    public const string Approved = "Approved";
    public const string Hidden = "Hidden";
}

/// <summary>
/// What someone thinks of Edu: 1 to 5 stars and a few words. One per person, which they can change. Private to AutVent's admins unless
/// they agreed to share it and an admin approved it.
/// </summary>
public class EduReview : BaseEntity
{
    public long UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    /// <summary>Student, Parent or Tutor: why they were asked.</summary>
    public string Role { get; set; } = "Student";
    /// <summary>1 to 5; 0 while skipped.</summary>
    public int Stars { get; set; }
    /// <summary>Exactly what they wrote. Only they can change it.</summary>
    public string? Comment { get; set; }
    /// <summary>The website's version, when an admin shortened or tidied the comment. Null shows it as written.</summary>
    public string? PublicComment { get; set; }
    /// <summary>They ticked "you can share my words".</summary>
    public bool CanShare { get; set; }
    /// <summary>When they can share: Adult, or ParentAgreed for an under-18 who says a parent or guardian is happy with it.</summary>
    public string? ShareBasis { get; set; }
    /// <summary>The first exam they prepare for when they rated, e.g. "JAMB UTME". Students only.</summary>
    public string? ExamName { get; set; }
    public string Country { get; set; } = "NG";
    public string Status { get; set; } = EduReviewStatus.New;
    public DateTime? SkippedAtUtc { get; set; }
    /// <summary>When they rated, or last changed it.</summary>
    public DateTime? RatedAtUtc { get; set; }
    /// <summary>Older than RatedAtUtc when they changed their review after an admin decided on it.</summary>
    public DateTime? DecidedAtUtc { get; set; }
    public string? DecidedByName { get; set; }
}

/// <summary>A tutor's course: students join with a code and take the practice sets in it.</summary>
public class EduCourse : BaseEntity
{
    public long TutorUserId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public long SubjectId { get; set; }
    public long? ExamId { get; set; }
    public string JoinCode { get; set; } = string.Empty;
    /// <summary>Listed for students to find, or join-by-code only.</summary>
    public bool IsListed { get; set; }
    public bool CertificatesEnabled { get; set; }
    /// <summary>Average percent a student needs before the tutor can issue a certificate.</summary>
    public int PassMark { get; set; } = 50;
    /// <summary>Set by AutVent's admin: hidden and closed to students.</summary>
    public bool IsSuspended { get; set; }
    /// <summary>
    /// Set = this organisation's own course: any of its staff run it, only its students can join, and it's free and never listed.
    /// Such a course has no tutor (<see cref="TutorUserId"/> is 0), so nothing about tutors or their earnings applies to it.
    /// </summary>
    public long? OrganisationId { get; set; }
    /// <summary>What a student pays to join, in naira; 0 is free. Set by the tutor when AutVent allows paid courses.</summary>
    public decimal PriceNaira { get; set; }
}

public class EduEnrollment : BaseEntity
{
    public long CourseId { get; set; }
    public long UserId { get; set; }
    public DateTime JoinedAtUtc { get; set; }
}

/// <summary>A practice set in a course: chosen questions or a random draw, with a time limit and a window.</summary>
public class EduPracticeSet : BaseEntity
{
    public long CourseId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Instructions { get; set; }
    /// <summary>Picked questions; empty means draw <see cref="RandomCount"/> from the course's subject.</summary>
    public string QuestionIdsJson { get; set; } = "[]";
    public int RandomCount { get; set; }
    /// <summary>0 = untimed.</summary>
    public int DurationMinutes { get; set; }
    /// <summary>0 = unlimited.</summary>
    public int MaxAttempts { get; set; }
    public DateTime? OpensAtUtc { get; set; }
    public DateTime? ClosesAtUtc { get; set; }
    public bool IsPublished { get; set; }
}

/// <summary>A certificate a tutor issues to a student who finished their course. Public by code.</summary>
public class EduCertificate : BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public long CourseId { get; set; }
    public long UserId { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public string CourseTitle { get; set; } = string.Empty;
    public string TutorName { get; set; } = string.Empty;
    public int ScorePercent { get; set; }
    public string? Note { get; set; }
    public DateTime IssuedAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
}

/// <summary>A parent following a student.</summary>
public class EduParentLink : BaseEntity
{
    public long ParentUserId { get; set; }
    public long StudentUserId { get; set; }
}

/// <summary>A paid-plan or course purchase (Paystack, reference avedu_…).</summary>
public class EduPayment : BaseEntity
{
    public long UserId { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string PlanCode { get; set; } = string.Empty;
    public string PlanName { get; set; } = string.Empty;
    public int Days { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Pending, Paid or Failed.</summary>
    public string Status { get; set; } = "Pending";
    public DateTime? PaidAtUtc { get; set; }
    /// <summary>Granted by AutVent's admin rather than paid.</summary>
    public bool IsGrant { get; set; }
    /// <summary>Set when this pays for a course rather than a plan.</summary>
    public long? CourseId { get; set; }
    /// <summary>Set when a parent paid for their child's plan; <see cref="UserId"/> is the child who gets it.</summary>
    public long? PaidByUserId { get; set; }
    /// <summary>Set when someone paid through a student's "pay for me" link (<see cref="EduPayLink"/>).</summary>
    public long? PayLinkId { get; set; }
    /// <summary>The email the person paying through a link gave for their receipt. They may have no AutVent account.</summary>
    public string? PayerEmail { get; set; }
    /// <summary>
    /// How the money came in when an admin recorded a payment made outside the app (bank transfer, cash, POS, other).
    /// Null for a Paystack payment or a grant.
    /// </summary>
    public string? Method { get; set; }
    /// <summary>The bank or receipt reference of a payment an admin recorded, so the same transfer isn't recorded twice.</summary>
    public string? ExternalReference { get; set; }
    /// <summary>The admin's note on a payment they recorded.</summary>
    public string? Note { get; set; }
    /// <summary>When an admin voided a grant or a recorded payment made by mistake (Status is then "Voided").</summary>
    public DateTime? VoidedAtUtc { get; set; }
    /// <summary>Why it was voided, for AutVent's records.</summary>
    public string? VoidReason { get; set; }
    /// <summary>When an admin last emailed the payer a reminder to finish this checkout.</summary>
    public DateTime? RemindedAtUtc { get; set; }
}

/// <summary>
/// A link a student sends to someone who will pay for their plan. Whoever opens it needs no account and sees only
/// the student's first name, the plan and its price. It stops working when it's paid or its time runs out.
/// </summary>
public class EduPayLink : BaseEntity
{
    public string Token { get; set; } = string.Empty;
    /// <summary>The student who gets the plan.</summary>
    public long UserId { get; set; }
    public string PlanCode { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? PaidAtUtc { get; set; }
}
