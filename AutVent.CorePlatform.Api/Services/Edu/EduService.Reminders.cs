using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.Edu;

public sealed partial class EduService
{
    /// <summary>
    /// Emails the person who started a checkout a reminder to finish paying, linking back to the plan or course.
    /// A parent who was paying for a child is told it's for the child. Returns false when they can't be emailed.
    /// </summary>
    internal async Task<bool> QueueCheckoutReminderAsync(long payerUserId, EduPayment payment, CancellationToken ct)
    {
        try
        {
            var payer = await unitOfWork.Query<User>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == payerUserId && !x.IsDeleted && x.IsActive, ct);
            if (payer is null || string.IsNullOrWhiteSpace(payer.EmailAddress)) return false;
            var forChild = payment.UserId != payerUserId
                ? await unitOfWork.Query<User>().Where(x => x.Id == payment.UserId).Select(x => x.FullName).FirstOrDefaultAsync(ct)
                : null;
            var course = payment.CourseId is { } courseId
                ? await unitOfWork.Query<EduCourse>().Where(x => x.Id == courseId).Select(x => x.Title).FirstOrDefaultAsync(ct)
                : null;
            // "the Monthly plan" reads better than a bare plan name; a course keeps its title.
            var what = course ?? $"the {payment.PlanName} plan";
            var whose = forChild is null ? "" : $" for {FirstNameOf(forChild)}";
            var link = payment.CourseId is { } id ? $"{EduBase()}/courses/{id}" : $"{EduBase()}/plans";
            Queue(EmailTemplates.EduNotice(
                payer.EmailAddress, payer.FullName,
                subject: $"Finish getting {what}{whose}",
                eyebrow: "Almost there",
                heading: course is null ? $"Your {payment.PlanName} plan{whose} is waiting" : $"{course}{whose} is waiting",
                intro: $"You started paying for {what}{whose} on AutVent Edu but didn't finish. It's ₦{payment.Amount:N0}"
                    + (course is null ? $" for {payment.Days} days" : "") + ". Pick up where you left off whenever you're ready.",
                bodyHtml: "",
                ctaLabel: "Finish paying", ctaLink: link,
                footerHtml: $"You're getting this because you started a payment on AutVent Edu. <a href=\"{EduBase()}/account\" style=\"color:#17142B;font-weight:700\">Email settings</a>",
                kind: "edu-checkout-reminder", options: emailOptions), payer.Id);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The checkout reminder for Edu payment {Reference} could not be queued.", payment.Reference);
            return false;
        }
    }
}
