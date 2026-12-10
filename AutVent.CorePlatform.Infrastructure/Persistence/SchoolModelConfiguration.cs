using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutVent.CorePlatform.Infrastructure.Persistence;

/// <summary>Table setup for the School workspace (classes, assessments, fees, payroll, portal).</summary>
internal static class SchoolModelConfiguration
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<SchoolProfile>(e =>
        {
            e.HasIndex(x => x.BusinessId).IsUnique();
            e.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.InstitutionType).HasMaxLength(40);
            e.Property(x => x.TermLabel).HasMaxLength(30);
            e.Property(x => x.CurrentSession).HasMaxLength(30);
            e.Property(x => x.FeePercentOverride).HasPrecision(5, 2);
        });

        b.Entity<SchoolCampus>(e => { Named(e, x => x.Name); e.Property(x => x.Address).HasMaxLength(500); });
        b.Entity<SchoolDepartment>(e => Named(e, x => x.Name));
        b.Entity<SchoolSubject>(e => { Named(e, x => x.Name); e.Property(x => x.Code).HasMaxLength(20); });
        b.Entity<SchoolClass>(e => { Named(e, x => x.Name); e.Property(x => x.Level).HasMaxLength(60); });
        b.Entity<SchoolClassSubject>(e => e.HasIndex(x => new { x.ClassId, x.SubjectId }));

        b.Entity<SchoolStudent>(e =>
        {
            Named(e, x => x.FullName);
            e.Property(x => x.AdmissionNumber).HasMaxLength(60);
            e.Property(x => x.Gender).HasMaxLength(20);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Status).HasMaxLength(20);
            e.HasIndex(x => new { x.BusinessId, x.ClassId });
            e.HasIndex(x => x.UserId);
        });
        b.Entity<SchoolGuardian>(e =>
        {
            Named(e, x => x.FullName);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(40);
            e.Property(x => x.Relationship).HasMaxLength(40);
            e.HasIndex(x => x.UserId);
        });
        b.Entity<SchoolStudentGuardian>(e => e.HasIndex(x => new { x.StudentId, x.GuardianId }));
        b.Entity<SchoolPortalInvite>(e =>
        {
            e.Property(x => x.Token).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.Token).IsUnique();
            e.Property(x => x.EmailAddress).HasMaxLength(200).IsRequired();
            e.Property(x => x.Kind).HasMaxLength(20);
        });
        b.Entity<SchoolApprovalAction>(e =>
        {
            e.Property(x => x.ItemType).HasMaxLength(40);
            e.Property(x => x.RoleName).HasMaxLength(60);
            e.Property(x => x.ActorName).HasMaxLength(200);
            e.Property(x => x.Decision).HasMaxLength(20);
            e.Property(x => x.Comment).HasMaxLength(1000);
            e.HasIndex(x => new { x.ItemType, x.ItemId });
        });

        Approvable<SchoolCurriculum>(b, e => { e.Property(x => x.Title).HasMaxLength(200); e.Property(x => x.ClassLevel).HasMaxLength(60); e.Property(x => x.Session).HasMaxLength(30); });
        Approvable<SchoolQuestion>(b, e =>
        {
            e.Property(x => x.Type).HasMaxLength(30);
            e.Property(x => x.Topic).HasMaxLength(200);
            e.Property(x => x.Answer).HasMaxLength(2000);
            e.Property(x => x.Difficulty).HasMaxLength(20);
            e.Property(x => x.Audience).HasMaxLength(20);
            e.Property(x => x.Marks).HasPrecision(8, 2);
        });
        Approvable<SchoolAssessment>(b, e =>
        {
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Kind).HasMaxLength(30);
            e.Property(x => x.Audience).HasMaxLength(20);
            e.Property(x => x.Session).HasMaxLength(30);
            e.Property(x => x.Component).HasMaxLength(20);
            e.Property(x => x.MaxScore).HasPrecision(8, 2);
        });
        b.Entity<SchoolAttempt>(e =>
        {
            e.Property(x => x.AutoScore).HasPrecision(8, 2);
            e.Property(x => x.Score).HasPrecision(8, 2);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Feedback).HasMaxLength(2000);
            e.HasIndex(x => new { x.AssessmentId, x.StudentId });
            e.HasIndex(x => new { x.AssessmentId, x.StaffId });
        });
        Approvable<SchoolTutorial>(b, e =>
        {
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.MeetingUrl).HasMaxLength(500);
            e.Property(x => x.AudienceType).HasMaxLength(20);
        });
        Approvable<SchoolReportCard>(b, e =>
        {
            e.Property(x => x.Session).HasMaxLength(30);
            e.Property(x => x.Average).HasPrecision(8, 2);
            e.Property(x => x.TeacherComment).HasMaxLength(1000);
            e.Property(x => x.PrincipalComment).HasMaxLength(1000);
            e.HasIndex(x => new { x.StudentId, x.Session, x.Term });
        });

        b.Entity<SchoolFeeItem>(e => { Named(e, x => x.Name); e.Property(x => x.Amount).HasPrecision(18, 2); e.Property(x => x.Session).HasMaxLength(30); });
        b.Entity<SchoolFeeBill>(e =>
        {
            e.Property(x => x.Session).HasMaxLength(30);
            e.Property(x => x.Total).HasPrecision(18, 2);
            e.Property(x => x.AmountPaid).HasPrecision(18, 2);
            e.Property(x => x.Status).HasMaxLength(20);
            e.HasIndex(x => new { x.BusinessId, x.StudentId, x.Session, x.Term });
        });
        b.Entity<SchoolFeePayment>(e =>
        {
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.AutVentFee).HasPrecision(18, 2);
            e.Property(x => x.Channel).HasMaxLength(20);
            e.Property(x => x.Reference).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.Reference).IsUnique();
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.PayerName).HasMaxLength(200);
            e.Property(x => x.PayerEmail).HasMaxLength(200);
            e.Property(x => x.PaystackSubaccountCode).HasMaxLength(60);
            e.Property(x => x.Note).HasMaxLength(500);
        });
        b.Entity<SchoolSalary>(e =>
        {
            e.Property(x => x.BaseSalary).HasPrecision(18, 2);
            e.Property(x => x.BankName).HasMaxLength(100);
            e.Property(x => x.AccountNumber).HasMaxLength(20);
            e.Property(x => x.AccountName).HasMaxLength(200);
            e.HasIndex(x => new { x.BusinessId, x.StaffId });
        });
        Approvable<SchoolPayrollRun>(b, e =>
        {
            e.Property(x => x.Month).HasMaxLength(7);
            e.Property(x => x.TotalGross).HasPrecision(18, 2);
            e.Property(x => x.TotalNet).HasPrecision(18, 2);
            e.Property(x => x.PaymentNote).HasMaxLength(500);
        });
        b.Entity<SchoolPayslip>(e =>
        {
            e.Property(x => x.StaffName).HasMaxLength(200);
            e.Property(x => x.Gross).HasPrecision(18, 2);
            e.Property(x => x.Deductions).HasPrecision(18, 2);
            e.Property(x => x.Net).HasPrecision(18, 2);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.HasIndex(x => x.RunId);
        });
        Approvable<SchoolStaffPromotion>(b, e =>
        {
            e.Property(x => x.FromTitle).HasMaxLength(120);
            e.Property(x => x.ToTitle).HasMaxLength(120);
            e.Property(x => x.NewBaseSalary).HasPrecision(18, 2);
            e.Property(x => x.Reason).HasMaxLength(1000);
        });
        b.Entity<SchoolMessageThread>(e => { e.Property(x => x.Subject).HasMaxLength(200); e.HasIndex(x => new { x.BusinessId, x.StaffId }); });
        b.Entity<SchoolMessage>(e =>
        {
            e.Property(x => x.SenderName).HasMaxLength(200);
            e.Property(x => x.SenderKind).HasMaxLength(20);
            e.Property(x => x.Body).HasMaxLength(4000);
            e.HasIndex(x => x.ThreadId);
        });
    }

    private static void Named<T>(EntityTypeBuilder<T> e, System.Linq.Expressions.Expression<Func<T, string>> name) where T : BaseEntity
    {
        e.Property(name).HasMaxLength(200).IsRequired();
        e.HasIndex("BusinessId");
    }

    private static void Approvable<T>(ModelBuilder b, Action<EntityTypeBuilder<T>> more) where T : SchoolApprovable
    {
        b.Entity<T>(e =>
        {
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.CreatedByName).HasMaxLength(200);
            e.Property(x => x.DecisionNote).HasMaxLength(1000);
            e.HasIndex(x => new { x.BusinessId, x.Status });
            more(e);
        });
    }
}
