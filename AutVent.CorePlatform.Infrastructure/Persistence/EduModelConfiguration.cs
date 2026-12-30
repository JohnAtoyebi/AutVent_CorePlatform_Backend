using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Infrastructure.Persistence;

/// <summary>Table setup for AutVent Edu (exam practice, tutors' courses, certificates).</summary>
internal static class EduModelConfiguration
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<EduExam>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(20).IsRequired();
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Description).HasMaxLength(1000);
        });
        b.Entity<EduSubject>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Code).HasMaxLength(20);
        });
        b.Entity<EduExamSubject>(e => e.HasIndex(x => new { x.ExamId, x.SubjectId }));
        b.Entity<EduTopic>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.HasIndex(x => x.SubjectId);
        });
        b.Entity<EduQuestion>(e =>
        {
            e.Property(x => x.ExamTags).HasMaxLength(200);
            e.Property(x => x.Kind).HasMaxLength(10).HasDefaultValue(EduQuestionKind.Choice);
            e.Property(x => x.AcceptedJson).HasDefaultValue("[]");
            e.Property(x => x.Text).HasMaxLength(4000).IsRequired();
            e.Property(x => x.ImageUrl).HasMaxLength(500);
            e.Property(x => x.Explanation).HasMaxLength(4000);
            e.Property(x => x.Difficulty).HasMaxLength(10);
            e.Property(x => x.AuthorName).HasMaxLength(200);
            e.Property(x => x.AuthorKind).HasMaxLength(10);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.ReviewNote).HasMaxLength(1000);
            e.Property(x => x.ReviewedByName).HasMaxLength(200);
            e.HasIndex(x => new { x.SubjectId, x.Status });
            e.HasIndex(x => x.AuthorUserId);
            e.HasIndex(x => x.CourseId);
        });
        b.Entity<EduProfile>(e =>
        {
            e.HasIndex(x => x.UserId).IsUnique();
            e.Property(x => x.FullName).HasMaxLength(200);
            e.Property(x => x.PlanCode).HasMaxLength(40);
            e.Property(x => x.ParentLinkCode).HasMaxLength(20);
            e.HasIndex(x => x.ParentLinkCode);
            e.Property(x => x.SuspendedReason).HasMaxLength(500);
            e.Property(x => x.Country).HasMaxLength(2);
            e.HasIndex(x => x.Country);
            e.Property(x => x.EmailToken).HasMaxLength(40);
            e.HasIndex(x => x.EmailToken).IsUnique();
        });
        b.Entity<EduTutor>(e =>
        {
            e.HasIndex(x => x.UserId).IsUnique();
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.Bio).HasMaxLength(2000);
            e.Property(x => x.Qualifications).HasMaxLength(2000);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.ReviewNote).HasMaxLength(1000);
            e.Property(x => x.Country).HasMaxLength(2);
            e.HasIndex(x => x.Country);
        });
        b.Entity<EduSession>(e =>
        {
            e.Property(x => x.TypedJson).HasDefaultValue("{}");
            e.Property(x => x.FlaggedJson).HasDefaultValue("[]");
            e.Property(x => x.Mode).HasMaxLength(20);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Status).HasMaxLength(20);
            e.HasIndex(x => new { x.UserId, x.StartedAtUtc });
            e.HasIndex(x => x.PracticeSetId);
        });
        b.Entity<EduSeen>(e => e.HasIndex(x => new { x.UserId, x.QuestionId }).IsUnique());
        b.Entity<EduQuestionReport>(e =>
        {
            e.Property(x => x.UserName).HasMaxLength(200);
            e.Property(x => x.Reason).HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.ResolvedByName).HasMaxLength(200);
            e.HasIndex(x => new { x.QuestionId, x.ResolvedAtUtc });
            e.HasIndex(x => x.UserId);
            // One "Ask why" waiting per student and question, even when Send is tapped twice.
            e.HasIndex(x => new { x.UserId, x.QuestionId }).IsUnique()
                .HasFilter("\"Reason\" = 'AskWhy' AND \"ResolvedAtUtc\" IS NULL AND NOT \"IsDeleted\"");
        });
        b.Entity<EduConversation>(e =>
        {
            e.Property(x => x.LastMessagePreview).HasMaxLength(200);
            e.HasIndex(x => x.UserId).IsUnique();
            e.HasIndex(x => x.LastMessageAtUtc);
        });
        b.Entity<EduMessage>(e =>
        {
            e.Property(x => x.SenderName).HasMaxLength(200);
            e.Property(x => x.Body).HasMaxLength(2000);
            e.Property(x => x.QuestionText).HasMaxLength(1000);
            e.HasIndex(x => new { x.ConversationId, x.Id });
            e.HasIndex(x => x.ReportId);
            e.HasIndex(x => x.CounselRequestId);
        });
        b.Entity<EduCounselRequest>(e =>
        {
            e.Property(x => x.UserName).HasMaxLength(200);
            e.Property(x => x.Topic).HasMaxLength(20);
            e.Property(x => x.Question).HasMaxLength(1000);
            e.Property(x => x.CourseWanted).HasMaxLength(120);
            e.Property(x => x.SchoolWanted).HasMaxLength(120);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.AssignedToName).HasMaxLength(200);
            e.Property(x => x.ClosedByName).HasMaxLength(200);
            e.HasIndex(x => x.Status);
            // One waiting per student, even when Send is tapped twice.
            e.HasIndex(x => x.UserId, "IX_EduCounselRequests_UserId_Open").IsUnique().HasFilter("\"Status\" = 'Open' AND NOT \"IsDeleted\"");
            e.HasIndex(x => x.UserId);
        });
        b.Entity<EduCourseGuide>(e =>
        {
            e.Property(x => x.Course).HasMaxLength(120);
            e.Property(x => x.SubjectsJson).HasMaxLength(1000);
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.Field).HasMaxLength(30);
            e.HasIndex(x => x.SortOrder);
        });
        b.Entity<EduCourseGuideRequest>(e =>
        {
            e.Property(x => x.UserName).HasMaxLength(200);
            e.Property(x => x.Course).HasMaxLength(120);
            e.Property(x => x.CourseKey).HasMaxLength(120);
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.ClosedByName).HasMaxLength(200);
            // One open request per student per course, so Send tapped twice doesn't ask twice.
            e.HasIndex(x => new { x.UserId, x.CourseKey }, "IX_EduCourseGuideRequests_UserId_CourseKey_Open").IsUnique().HasFilter("\"Status\" = 'Open' AND NOT \"IsDeleted\"");
            e.HasIndex(x => new { x.Status, x.CourseKey });
        });
        b.Entity<EduCourse>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(4000);
            e.Property(x => x.JoinCode).HasMaxLength(20).IsRequired();
            e.HasIndex(x => x.JoinCode).IsUnique();
            e.HasIndex(x => x.TutorUserId);
            e.Property(x => x.PriceNaira).HasPrecision(18, 2);
        });
        b.Entity<EduEnrollment>(e => e.HasIndex(x => new { x.CourseId, x.UserId }));
        b.Entity<EduPracticeSet>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Instructions).HasMaxLength(2000);
            e.HasIndex(x => x.CourseId);
        });
        b.Entity<EduCertificate>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(30).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.StudentName).HasMaxLength(200);
            e.Property(x => x.CourseTitle).HasMaxLength(200);
            e.Property(x => x.TutorName).HasMaxLength(200);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasIndex(x => new { x.CourseId, x.UserId });
        });
        b.Entity<EduOrganisation>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.Type).HasMaxLength(40).IsRequired();
            e.Property(x => x.Country).HasMaxLength(2).IsRequired();
            e.Property(x => x.State).HasMaxLength(80).IsRequired();
            e.Property(x => x.ContactName).HasMaxLength(160).IsRequired();
            e.Property(x => x.ContactPhone).HasMaxLength(30).IsRequired();
            e.Property(x => x.Website).HasMaxLength(300);
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.Property(x => x.ReviewNote).HasMaxLength(1000);
            e.Property(x => x.JoinCode).HasMaxLength(12);
            e.Property(x => x.TutorCode).HasMaxLength(12);
            e.HasIndex(x => x.JoinCode).IsUnique();
            e.HasIndex(x => x.TutorCode).IsUnique();
            e.HasIndex(x => x.OwnerUserId).IsUnique().HasFilter("\"IsDeleted\" = false");
            e.HasIndex(x => x.Status);
        });
        b.Entity<EduOrganisationMember>(e =>
        {
            e.HasIndex(x => new { x.OrganisationId, x.UserId }).IsUnique().HasFilter("\"IsDeleted\" = false");
            e.HasIndex(x => x.UserId);
        });
        b.Entity<EduOrganisationNotice>(e =>
        {
            e.Property(x => x.AuthorName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Title).HasMaxLength(120).IsRequired();
            e.Property(x => x.Body).HasMaxLength(3000).IsRequired();
            e.HasIndex(x => x.OrganisationId);
        });
        b.Entity<EduCourse>().HasIndex(x => x.OrganisationId);
        b.Entity<EduOrganisationStaff>(e =>
        {
            e.HasIndex(x => new { x.OrganisationId, x.UserId }).IsUnique().HasFilter("\"IsDeleted\" = false");
            e.HasIndex(x => x.UserId);
        });
        b.Entity<EduOrganisationInvite>(e =>
        {
            e.Property(x => x.Email).HasMaxLength(256).IsRequired();
            e.Property(x => x.Role).HasMaxLength(10).IsRequired();
            e.Property(x => x.Token).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.Token).IsUnique();
            e.HasIndex(x => new { x.OrganisationId, x.Email, x.Role }).IsUnique().HasFilter("\"IsDeleted\" = false");
        });
        b.Entity<EduOrganisationMessage>(e =>
        {
            e.Property(x => x.AuthorName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Body).HasMaxLength(2000).IsRequired();
            e.HasIndex(x => new { x.OrganisationId, x.StudentUserId });
        });
        b.Entity<EduParentLink>(e => e.HasIndex(x => new { x.ParentUserId, x.StudentUserId }));
        b.Entity<EduPayment>(e =>
        {
            e.Property(x => x.Reference).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.Reference).IsUnique();
            e.Property(x => x.PlanCode).HasMaxLength(40);
            e.Property(x => x.PlanName).HasMaxLength(120);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.PayerEmail).HasMaxLength(150);
            e.Property(x => x.Method).HasMaxLength(30);
            e.Property(x => x.ExternalReference).HasMaxLength(100);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.VoidReason).HasMaxLength(500);
            e.HasIndex(x => x.ExternalReference);
            e.HasIndex(x => x.UserId);
            e.HasIndex(x => x.CourseId);
            e.HasIndex(x => x.PayLinkId);
        });
        b.Entity<EduPayLink>(e =>
        {
            e.Property(x => x.Token).HasMaxLength(40).IsRequired();
            e.HasIndex(x => x.Token).IsUnique();
            e.Property(x => x.PlanCode).HasMaxLength(40).IsRequired();
            e.HasIndex(x => x.UserId);
        });
        b.Entity<EduProfile>(e => e.Property(x => x.EmailNews).HasDefaultValue(true));
        b.Entity<EduBroadcast>(e =>
        {
            e.Property(x => x.Subject).HasMaxLength(150);
            e.Property(x => x.Eyebrow).HasMaxLength(60);
            e.Property(x => x.Heading).HasMaxLength(150);
            e.Property(x => x.Message).HasMaxLength(5000);
            e.Property(x => x.Location).HasMaxLength(200);
            e.Property(x => x.ButtonLabel).HasMaxLength(40);
            e.Property(x => x.ButtonLink).HasMaxLength(500);
            e.Property(x => x.ImageUrl).HasMaxLength(500);
            e.Property(x => x.ImageAlt).HasMaxLength(300);
            e.Property(x => x.Audience).HasMaxLength(20);
            e.Property(x => x.Country).HasMaxLength(2);
            e.Property(x => x.Plan).HasMaxLength(10);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.CreatedByName).HasMaxLength(200);
            e.HasIndex(x => new { x.Status, x.SendAtUtc });
        });
        b.Entity<EduReview>(e =>
        {
            e.Property(x => x.UserName).HasMaxLength(200);
            e.Property(x => x.Role).HasMaxLength(20);
            e.Property(x => x.Comment).HasMaxLength(1000);
            e.Property(x => x.PublicComment).HasMaxLength(1000);
            e.Property(x => x.ShareBasis).HasMaxLength(20);
            e.Property(x => x.ExamName).HasMaxLength(120);
            e.Property(x => x.Country).HasMaxLength(2);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.DecidedByName).HasMaxLength(200);
            e.HasIndex(x => x.UserId).IsUnique();
            e.HasIndex(x => new { x.Status, x.RatedAtUtc });
        });
        b.Entity<EduEarning>(e =>
        {
            e.HasIndex(x => new { x.Source, x.PaymentId }).IsUnique();
            e.HasIndex(x => x.UserId);
            e.Property(x => x.Source).HasMaxLength(20);
            e.Property(x => x.GrossAmount).HasPrecision(18, 2);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Basis).HasMaxLength(160);
        });
        b.Entity<EduWithdrawal>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.Status });
            e.HasIndex(x => x.Status);
            e.Property(x => x.Reference).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.Reference).IsUnique();
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Fee).HasPrecision(18, 2);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.TransferCode).HasMaxLength(100);
            e.Property(x => x.BankCode).HasMaxLength(20);
            e.Property(x => x.BankName).HasMaxLength(120);
            e.Property(x => x.AccountNumber).HasMaxLength(20);
            e.Property(x => x.AccountName).HasMaxLength(200);
            e.Property(x => x.FailureReason).HasMaxLength(500);
            e.Property(x => x.DecidedBy).HasMaxLength(200);
        });
        b.Entity<EduPayoutAccount>(e =>
        {
            e.HasIndex(x => x.UserId).IsUnique();
            e.Property(x => x.BankCode).HasMaxLength(20);
            e.Property(x => x.BankName).HasMaxLength(120);
            e.Property(x => x.AccountNumber).HasMaxLength(20);
            e.Property(x => x.AccountName).HasMaxLength(200);
            e.Property(x => x.RecipientCode).HasMaxLength(100);
        });
    }
}
