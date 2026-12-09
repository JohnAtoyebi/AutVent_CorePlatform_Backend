namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>Status values shared by school records that go through approval.</summary>
public static class SchoolApprovalStatus
{
    public const string Draft = "Draft";
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
}

/// <summary>A school record a teacher creates and the approval chain signs off before it goes live.</summary>
public abstract class SchoolApprovable : BaseEntity
{
    public long BusinessId { get; set; }
    public string Status { get; set; } = SchoolApprovalStatus.Draft;
    /// <summary>Index into <see cref="ApprovalChainJson"/> of the level that has to act next.</summary>
    public int ApprovalStep { get; set; }
    /// <summary>The chain (role names, in order) taken from the school's settings when it was submitted.</summary>
    public string ApprovalChainJson { get; set; } = "[]";
    public DateTime? SubmittedAtUtc { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public string? DecisionNote { get; set; }
    public long CreatedByUserId { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
}

/// <summary>One per School workspace: how the school runs and what it has switched on.</summary>
public class SchoolProfile : BaseEntity
{
    public long BusinessId { get; set; }
    public virtual Business Business { get; set; } = null!;
    public string InstitutionType { get; set; } = "Secondary";
    public string TermLabel { get; set; } = "Term";
    public int TermsPerSession { get; set; } = 3;
    public string CurrentSession { get; set; } = string.Empty;
    public int CurrentTerm { get; set; } = 1;
    public string ClassLevelsJson { get; set; } = "[]";
    public string GradingScaleJson { get; set; } = "[]";
    /// <summary>{"ca":40,"exam":60}</summary>
    public string AssessmentWeightsJson { get; set; } = "{}";
    /// <summary>Feature switches the school controls: {"parentPortal":true,…}.</summary>
    public string FeaturesJson { get; set; } = "{}";
    /// <summary>Per item type, the roles that approve it in order: {"assessment":["HOD","Principal"],…}.</summary>
    public string ApprovalChainsJson { get; set; } = "{}";
    /// <summary>Features AutVent's admin has switched off for this school; these win over <see cref="FeaturesJson"/>.</summary>
    public string AdminLockedFeaturesJson { get; set; } = "[]";
    /// <summary>AutVent's cut of online fee payments for this school, in percent; null uses the platform default.</summary>
    public decimal? FeePercentOverride { get; set; }
    public bool IsConfigured { get; set; }
}

public class SchoolCampus : BaseEntity
{
    public long BusinessId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Address { get; set; }
    public bool IsMain { get; set; }
}

public class SchoolDepartment : BaseEntity
{
    public long BusinessId { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>The HOD: approves this department's items at the "HOD" level.</summary>
    public long? HeadStaffId { get; set; }
}

public class SchoolSubject : BaseEntity
{
    public long BusinessId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public long? DepartmentId { get; set; }
}

public class SchoolClass : BaseEntity
{
    public long BusinessId { get; set; }
    public long? CampusId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Level { get; set; }
    public long? FormTeacherStaffId { get; set; }
    public int? Capacity { get; set; }
}

/// <summary>Who teaches a subject in a class.</summary>
public class SchoolClassSubject : BaseEntity
{
    public long BusinessId { get; set; }
    public long ClassId { get; set; }
    public long SubjectId { get; set; }
    public long? TeacherStaffId { get; set; }
}

public class SchoolStudent : BaseEntity
{
    public long BusinessId { get; set; }
    public long? CampusId { get; set; }
    public long? ClassId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? AdmissionNumber { get; set; }
    public string? Gender { get; set; }
    public DateTime? DateOfBirth { get; set; }
    public string? Email { get; set; }
    /// <summary>Active, Graduated, Withdrawn.</summary>
    public string Status { get; set; } = "Active";
    /// <summary>Set once the student accepts a portal invite.</summary>
    public long? UserId { get; set; }
}

public class SchoolGuardian : BaseEntity
{
    public long BusinessId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Relationship { get; set; }
    /// <summary>Set once the parent accepts a portal invite.</summary>
    public long? UserId { get; set; }
}

public class SchoolStudentGuardian : BaseEntity
{
    public long BusinessId { get; set; }
    public long StudentId { get; set; }
    public long GuardianId { get; set; }
}

/// <summary>An invite for a parent or student to set up a portal sign-in.</summary>
public class SchoolPortalInvite : BaseEntity
{
    public long BusinessId { get; set; }
    public string Token { get; set; } = string.Empty;
    public string EmailAddress { get; set; } = string.Empty;
    /// <summary>Parent or Student.</summary>
    public string Kind { get; set; } = "Parent";
    public long? GuardianId { get; set; }
    public long? StudentId { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? AcceptedAtUtc { get; set; }
}

/// <summary>Audit trail of every submit / approve / reject on an approvable school record.</summary>
public class SchoolApprovalAction : BaseEntity
{
    public long BusinessId { get; set; }
    public string ItemType { get; set; } = string.Empty;
    public long ItemId { get; set; }
    public int Step { get; set; }
    public string? RoleName { get; set; }
    public long ActorUserId { get; set; }
    public string ActorName { get; set; } = string.Empty;
    /// <summary>Submitted, Approved, Rejected.</summary>
    public string Decision { get; set; } = string.Empty;
    public string? Comment { get; set; }
}

/// <summary>A scheme of work: the topics for a subject, class level and term.</summary>
public class SchoolCurriculum : SchoolApprovable
{
    public long SubjectId { get; set; }
    public string? ClassLevel { get; set; }
    public string Session { get; set; } = string.Empty;
    public int Term { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Summary { get; set; }
    /// <summary>[{"week":1,"topic":"…","objectives":"…"}]</summary>
    public string TopicsJson { get; set; } = "[]";
}

/// <summary>A question in the bank, used by tests, exams and practice sets.</summary>
public class SchoolQuestion : SchoolApprovable
{
    public long? SubjectId { get; set; }
    public string? Topic { get; set; }
    /// <summary>MultipleChoice, TrueFalse, ShortAnswer, Essay.</summary>
    public string Type { get; set; } = "MultipleChoice";
    public string Text { get; set; } = string.Empty;
    public string OptionsJson { get; set; } = "[]";
    /// <summary>The right option's text (or the expected short answer); empty for essays.</summary>
    public string? Answer { get; set; }
    public decimal Marks { get; set; } = 1;
    public string? Difficulty { get; set; }
    /// <summary>Students or Staff.</summary>
    public string Audience { get; set; } = "Students";
}

/// <summary>A test, exam, assignment or practice set, for students or (staff tests, promotion exams) for staff.</summary>
public class SchoolAssessment : SchoolApprovable
{
    public string Title { get; set; } = string.Empty;
    /// <summary>Test, Exam, Assignment, Practice, StaffTest, PromotionExam.</summary>
    public string Kind { get; set; } = "Test";
    /// <summary>Students or Staff.</summary>
    public string Audience { get; set; } = "Students";
    public long? SubjectId { get; set; }
    public string ClassIdsJson { get; set; } = "[]";
    /// <summary>Only these students when set; otherwise everyone in the classes.</summary>
    public string StudentIdsJson { get; set; } = "[]";
    public string StaffIdsJson { get; set; } = "[]";
    public string Session { get; set; } = string.Empty;
    public int Term { get; set; }
    /// <summary>CA or Exam: which part of the term result it counts towards.</summary>
    public string Component { get; set; } = "CA";
    public decimal MaxScore { get; set; } = 100;
    public int? DurationMinutes { get; set; }
    public DateTime? OpensAtUtc { get; set; }
    public DateTime? ClosesAtUtc { get; set; }
    /// <summary>Taken online in the portal (auto-marked where possible) rather than on paper.</summary>
    public bool IsOnline { get; set; }
    public string? Instructions { get; set; }
    public string QuestionIdsJson { get; set; } = "[]";
    public bool ShowScoreOnSubmit { get; set; }
}

/// <summary>One student's (or staff member's) go at an assessment, or a score entered by the teacher.</summary>
public class SchoolAttempt : BaseEntity
{
    public long BusinessId { get; set; }
    public long AssessmentId { get; set; }
    public long? StudentId { get; set; }
    public long? StaffId { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? SubmittedAtUtc { get; set; }
    public string AnswersJson { get; set; } = "{}";
    public decimal? AutoScore { get; set; }
    public decimal? Score { get; set; }
    public string? Feedback { get; set; }
    /// <summary>InProgress, Submitted, Marked.</summary>
    public string Status { get; set; } = "InProgress";
    public long? MarkedByUserId { get; set; }
    public DateTime? MarkedAtUtc { get; set; }
}

/// <summary>A live class or recorded lesson link for all students, some classes or picked students.</summary>
public class SchoolTutorial : SchoolApprovable
{
    public string Title { get; set; } = string.Empty;
    public long? SubjectId { get; set; }
    public string? Description { get; set; }
    public string? MeetingUrl { get; set; }
    public DateTime? StartsAtUtc { get; set; }
    public int? DurationMinutes { get; set; }
    /// <summary>All, Classes, Students.</summary>
    public string AudienceType { get; set; } = "All";
    public string ClassIdsJson { get; set; } = "[]";
    public string StudentIdsJson { get; set; } = "[]";
    public long? HostStaffId { get; set; }
}

/// <summary>A student's term report card: scores per subject, average, position and comments.</summary>
public class SchoolReportCard : SchoolApprovable
{
    public long StudentId { get; set; }
    public long? ClassId { get; set; }
    public string Session { get; set; } = string.Empty;
    public int Term { get; set; }
    /// <summary>[{"subjectId":1,"subject":"Maths","ca":30,"exam":55,"total":85,"grade":"A","remark":"Excellent"}]</summary>
    public string SubjectsJson { get; set; } = "[]";
    public decimal Average { get; set; }
    public int? Position { get; set; }
    public int? ClassSize { get; set; }
    public string? TeacherComment { get; set; }
    public string? PrincipalComment { get; set; }
}

public class SchoolFeeItem : BaseEntity
{
    public long BusinessId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Session { get; set; } = string.Empty;
    public int Term { get; set; }
    /// <summary>Empty means every class.</summary>
    public string ClassIdsJson { get; set; } = "[]";
    public DateTime? DueDate { get; set; }
    public bool IsMandatory { get; set; } = true;
}

public class SchoolFeeBill : BaseEntity
{
    public long BusinessId { get; set; }
    public long StudentId { get; set; }
    public string Session { get; set; } = string.Empty;
    public int Term { get; set; }
    /// <summary>[{"feeItemId":1,"name":"Tuition","amount":50000}]</summary>
    public string LinesJson { get; set; } = "[]";
    public decimal Total { get; set; }
    public decimal AmountPaid { get; set; }
    /// <summary>Unpaid, PartPaid, Paid.</summary>
    public string Status { get; set; } = "Unpaid";
}

public class SchoolFeePayment : BaseEntity
{
    public long BusinessId { get; set; }
    public long BillId { get; set; }
    public long StudentId { get; set; }
    public decimal Amount { get; set; }
    public decimal AutVentFee { get; set; }
    /// <summary>Online, Cash, Transfer, POS.</summary>
    public string Channel { get; set; } = "Cash";
    /// <summary>For online payments the Paystack reference (avsch_…).</summary>
    public string Reference { get; set; } = string.Empty;
    /// <summary>Pending, Paid, Failed.</summary>
    public string Status { get; set; } = "Pending";
    public DateTime? PaidAtUtc { get; set; }
    public string? PayerName { get; set; }
    public string? PayerEmail { get; set; }
    public long? PaystackTransactionId { get; set; }
    public string? PaystackSubaccountCode { get; set; }
    public long? RecordedByUserId { get; set; }
    public string? Note { get; set; }
}

public class SchoolSalary : BaseEntity
{
    public long BusinessId { get; set; }
    public long StaffId { get; set; }
    public decimal BaseSalary { get; set; }
    /// <summary>[{"name":"Housing","amount":20000}]</summary>
    public string AllowancesJson { get; set; } = "[]";
    public string DeductionsJson { get; set; } = "[]";
    public string? BankName { get; set; }
    public string? AccountNumber { get; set; }
    public string? AccountName { get; set; }
}

/// <summary>A month's payroll. Goes through the payroll approval chain before it can be marked paid.</summary>
public class SchoolPayrollRun : SchoolApprovable
{
    public string Month { get; set; } = string.Empty;
    public decimal TotalGross { get; set; }
    public decimal TotalNet { get; set; }
    public DateTime? PaidAtUtc { get; set; }
    public string? PaymentNote { get; set; }
}

public class SchoolPayslip : BaseEntity
{
    public long BusinessId { get; set; }
    public long RunId { get; set; }
    public long StaffId { get; set; }
    public string StaffName { get; set; } = string.Empty;
    public decimal Gross { get; set; }
    public decimal Deductions { get; set; }
    public decimal Net { get; set; }
    public string LinesJson { get; set; } = "[]";
    /// <summary>Pending, Paid.</summary>
    public string Status { get; set; } = "Pending";
    public DateTime? PaidAtUtc { get; set; }
    public string? Reference { get; set; }
}

/// <summary>A staff member's promotion (new title or level), often after a promotion exam.</summary>
public class SchoolStaffPromotion : SchoolApprovable
{
    public long StaffId { get; set; }
    public string? FromTitle { get; set; }
    public string ToTitle { get; set; } = string.Empty;
    public decimal? NewBaseSalary { get; set; }
    public long? AssessmentId { get; set; }
    public string? Reason { get; set; }
}

/// <summary>A conversation between a parent (or student) and a member of staff about a student.</summary>
public class SchoolMessageThread : BaseEntity
{
    public long BusinessId { get; set; }
    public long? StudentId { get; set; }
    public long? GuardianId { get; set; }
    public long StaffId { get; set; }
    public string Subject { get; set; } = string.Empty;
    public DateTime LastMessageAtUtc { get; set; }
}

public class SchoolMessage : BaseEntity
{
    public long BusinessId { get; set; }
    public long ThreadId { get; set; }
    public long SenderUserId { get; set; }
    public string SenderName { get; set; } = string.Empty;
    /// <summary>Parent, Student, Staff.</summary>
    public string SenderKind { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public DateTime? ReadAtUtc { get; set; }
}
