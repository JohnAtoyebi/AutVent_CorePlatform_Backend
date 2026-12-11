namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class SaveSchoolSettingsRequest
{
    public string? InstitutionType { get; init; }
    public string? TermLabel { get; init; }
    public int? TermsPerSession { get; init; }
    public string? CurrentSession { get; init; }
    public int? CurrentTerm { get; init; }
    public List<string>? ClassLevels { get; init; }
    public List<SchoolGradeBand>? GradingScale { get; init; }
    public decimal? CaWeight { get; init; }
    public decimal? ExamWeight { get; init; }
    public Dictionary<string, bool>? Features { get; init; }
    public Dictionary<string, List<string>>? ApprovalChains { get; init; }
}

public sealed class SchoolGradeBand
{
    public string Grade { get; init; } = string.Empty;
    public decimal Min { get; init; }
    public decimal Max { get; init; }
    public string? Remark { get; init; }
}

public sealed class SaveSchoolCampusRequest
{
    public string Name { get; init; } = string.Empty;
    public string? Address { get; init; }
    public bool IsMain { get; init; }
}

public sealed class SaveSchoolDepartmentRequest
{
    public string Name { get; init; } = string.Empty;
    public long? HeadStaffId { get; init; }
}

public sealed class SaveSchoolSubjectRequest
{
    public string Name { get; init; } = string.Empty;
    public string? Code { get; init; }
    public long? DepartmentId { get; init; }
}

public sealed class SaveSchoolClassRequest
{
    public string Name { get; init; } = string.Empty;
    public string? Level { get; init; }
    public long? CampusId { get; init; }
    public long? FormTeacherStaffId { get; init; }
    public int? Capacity { get; init; }
}

public sealed class AssignSchoolClassSubjectRequest
{
    public long SubjectId { get; init; }
    public long? TeacherStaffId { get; init; }
}

public sealed class SaveSchoolStudentRequest
{
    public string FullName { get; init; } = string.Empty;
    public string? AdmissionNumber { get; init; }
    public long? ClassId { get; init; }
    public long? CampusId { get; init; }
    public string? Gender { get; init; }
    public DateTime? DateOfBirth { get; init; }
    public string? Email { get; init; }
    public string? Status { get; init; }
    /// <summary>When adding a student: an optional parent to create and link in one go.</summary>
    public SaveSchoolGuardianRequest? Guardian { get; init; }
}

public sealed class SaveSchoolGuardianRequest
{
    public string FullName { get; init; } = string.Empty;
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? Relationship { get; init; }
}

public sealed class LinkSchoolGuardianRequest
{
    public long? GuardianId { get; init; }
    public SaveSchoolGuardianRequest? NewGuardian { get; init; }
}

public sealed class CreateSchoolPortalInviteRequest
{
    /// <summary>Parent or Student.</summary>
    public string Kind { get; init; } = "Parent";
    public long? GuardianId { get; init; }
    public long? StudentId { get; init; }
    /// <summary>Overrides the email on the record.</summary>
    public string? Email { get; init; }
}

public sealed class AcceptSchoolPortalInviteRequest
{
    public string Password { get; init; } = string.Empty;
    public string ConfirmPassword { get; init; } = string.Empty;
    public string? PhoneNumber { get; init; }
}

public sealed class SchoolDecisionRequest
{
    /// <summary>approve or reject.</summary>
    public string Decision { get; init; } = string.Empty;
    public string? Comment { get; init; }
}

public sealed class SaveSchoolCurriculumRequest
{
    public long SubjectId { get; init; }
    public string? ClassLevel { get; init; }
    public string? Session { get; init; }
    public int? Term { get; init; }
    public string Title { get; init; } = string.Empty;
    public string? Summary { get; init; }
    public List<SchoolCurriculumTopic>? Topics { get; init; }
}

public sealed class SchoolCurriculumTopic
{
    public int Week { get; init; }
    public string Topic { get; init; } = string.Empty;
    public string? Objectives { get; init; }
}

public sealed class SaveSchoolQuestionRequest
{
    public long? SubjectId { get; init; }
    public string? Topic { get; init; }
    public string Type { get; init; } = "MultipleChoice";
    public string Text { get; init; } = string.Empty;
    public List<string>? Options { get; init; }
    public string? Answer { get; init; }
    public decimal Marks { get; init; } = 1;
    public string? Difficulty { get; init; }
    public string? Audience { get; init; }
}

public sealed class SaveSchoolAssessmentRequest
{
    public string Title { get; init; } = string.Empty;
    public string Kind { get; init; } = "Test";
    public long? SubjectId { get; init; }
    public List<long>? ClassIds { get; init; }
    public List<long>? StudentIds { get; init; }
    public List<long>? StaffIds { get; init; }
    public string? Session { get; init; }
    public int? Term { get; init; }
    public string Component { get; init; } = "CA";
    public decimal MaxScore { get; init; } = 100;
    public int? DurationMinutes { get; init; }
    public DateTime? OpensAtUtc { get; init; }
    public DateTime? ClosesAtUtc { get; init; }
    public bool IsOnline { get; init; }
    public string? Instructions { get; init; }
    public List<long>? QuestionIds { get; init; }
    public bool ShowScoreOnSubmit { get; init; }
}

public sealed class SaveSchoolScoresRequest
{
    public List<SchoolScoreEntry> Scores { get; init; } = [];
}

public sealed class SchoolScoreEntry
{
    public long? StudentId { get; init; }
    public long? StaffId { get; init; }
    public decimal? Score { get; init; }
    public string? Feedback { get; init; }
}

public sealed class MarkSchoolAttemptRequest
{
    public decimal Score { get; init; }
    public string? Feedback { get; init; }
}

public sealed class SubmitSchoolAttemptRequest
{
    /// <summary>Question id → the answer given (option text or written answer).</summary>
    public Dictionary<string, string> Answers { get; init; } = [];
}

public sealed class SaveSchoolTutorialRequest
{
    public string Title { get; init; } = string.Empty;
    public long? SubjectId { get; init; }
    public string? Description { get; init; }
    public string? MeetingUrl { get; init; }
    public DateTime? StartsAtUtc { get; init; }
    public int? DurationMinutes { get; init; }
    public string AudienceType { get; init; } = "All";
    public List<long>? ClassIds { get; init; }
    public List<long>? StudentIds { get; init; }
    public long? HostStaffId { get; init; }
}

public sealed class GenerateSchoolReportCardsRequest
{
    public long ClassId { get; init; }
    public string? Session { get; init; }
    public int? Term { get; init; }
}

public sealed class SaveSchoolReportCommentsRequest
{
    public string? TeacherComment { get; init; }
    public string? PrincipalComment { get; init; }
}

public sealed class SaveSchoolFeeItemRequest
{
    public string Name { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public string? Session { get; init; }
    public int? Term { get; init; }
    public List<long>? ClassIds { get; init; }
    public DateTime? DueDate { get; init; }
    public bool IsMandatory { get; init; } = true;
}

public sealed class GenerateSchoolBillsRequest
{
    public string? Session { get; init; }
    public int? Term { get; init; }
    public long? ClassId { get; init; }
}

public sealed class RecordSchoolFeePaymentRequest
{
    public decimal Amount { get; init; }
    public string Channel { get; init; } = "Cash";
    public string? Note { get; init; }
    public string? PayerName { get; init; }
}

public sealed class PaySchoolFeeOnlineRequest
{
    public decimal? Amount { get; init; }
}

public sealed class SaveSchoolSalaryRequest
{
    public decimal BaseSalary { get; init; }
    public List<SchoolPayLine>? Allowances { get; init; }
    public List<SchoolPayLine>? Deductions { get; init; }
    public string? BankName { get; init; }
    public string? AccountNumber { get; init; }
    public string? AccountName { get; init; }
}

public sealed class SchoolPayLine
{
    public string Name { get; init; } = string.Empty;
    public decimal Amount { get; init; }
}

public sealed class CreateSchoolPayrollRunRequest
{
    /// <summary>yyyy-MM</summary>
    public string Month { get; init; } = string.Empty;
}

public sealed class MarkSchoolPayrollPaidRequest
{
    public string? Note { get; init; }
}

public sealed class SaveSchoolPromotionRequest
{
    public long StaffId { get; init; }
    public string ToTitle { get; init; } = string.Empty;
    public decimal? NewBaseSalary { get; init; }
    public long? AssessmentId { get; init; }
    public string? Reason { get; init; }
}

public sealed class PromoteSchoolStudentsRequest
{
    public long FromClassId { get; init; }
    /// <summary>Null graduates them.</summary>
    public long? ToClassId { get; init; }
    public List<long>? StudentIds { get; init; }
}

public sealed class StartSchoolThreadRequest
{
    public long StudentId { get; init; }
    public long StaffId { get; init; }
    public string Subject { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
}

public sealed class SendSchoolMessageRequest
{
    public string Body { get; init; } = string.Empty;
}

public sealed class SaveSchoolAdminControlsRequest
{
    public List<string>? LockedFeatures { get; init; }
    /// <summary>Null clears the override (platform default applies).</summary>
    public decimal? FeePercentOverride { get; init; }
    public bool ClearFeeOverride { get; init; }
}
