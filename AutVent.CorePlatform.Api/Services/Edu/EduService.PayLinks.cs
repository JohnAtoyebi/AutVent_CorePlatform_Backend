using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Api.Infrastructure.Payments;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// "Pay for me" links: a student picks a plan and sends the link to a parent or relative, who pays without an
/// account. Whoever opens it sees the student's first name, the plan and the price, and can change none of them.
/// </summary>
public sealed partial class EduService
{
    private static readonly TimeSpan PayLinkLife = TimeSpan.FromDays(7);

    /// <summary>The student's link for a plan. Asking again gives the same link, with a fresh seven days.</summary>
    public async Task<ApiResponse<object>> CreatePayLinkAsync(long userId, string planCode, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var (plan, off) = PlanForSale(ctx!.Config, planCode);
        if (off is not null) return off;
        await EnsureStudentAsync(ctx, ct);

        var now = DateTime.UtcNow;
        var link = await unitOfWork.Query<EduPayLink>()
            .Where(x => x.UserId == userId && x.PlanCode == plan!.Code && x.PaidAtUtc == null && x.ExpiresAtUtc > now && !x.IsDeleted)
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (link is null)
        {
            link = new EduPayLink
            {
                Token = RandomCode(28), UserId = userId, PlanCode = plan!.Code, ExpiresAtUtc = now + PayLinkLife,
                IsActive = true, CreatedBy = userId.ToString(), DateCreated = now
            };
            await unitOfWork.CreateAsync(link, ct);
        }
        else
        {
            link.ExpiresAtUtc = now + PayLinkLife;
            link.DateUpdated = now;
            unitOfWork.Update(link);
        }
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { link.Token, link.ExpiresAtUtc, planName = plan!.Name, plan.Days, amount = plan.PriceNaira }, "Your link is ready to send");
    }

    /// <summary>What the person paying sees.</summary>
    public async Task<ApiResponse<object>> PayLinkAsync(string token, CancellationToken ct)
    {
        var (link, student, plan, _, error) = await FindPayLinkAsync(token, ct);
        if (error is not null) return error;
        return Ok(new
        {
            status = link!.PaidAtUtc is not null ? "Paid" : link.ExpiresAtUtc <= DateTime.UtcNow ? "Expired" : plan is null ? "Closed" : "Open",
            studentName = FirstNameOf(student!.FullName),
            planName = plan?.Name, days = plan?.Days, amount = plan?.PriceNaira, link.ExpiresAtUtc,
        });
    }

    public async Task<ApiResponse<object>> PayLinkCheckoutAsync(string token, PayEduLinkRequest r, CancellationToken ct)
    {
        var (link, student, plan, closed, error) = await FindPayLinkAsync(token, ct);
        if (error is not null) return error;
        if (link!.PaidAtUtc is not null) return Fail(StatusCodes.Status409Conflict, "This has already been paid for. Nothing more is needed.", "AlreadyPaid");
        if (link.ExpiresAtUtc <= DateTime.UtcNow) return Fail(StatusCodes.Status409Conflict, "This link has ended. Ask for a new one.", "LinkExpired");
        if (closed is not null) return closed;
        var email = (r.Email ?? string.Empty).Trim().ToLowerInvariant();
        if (email.Length > 150 || !Regex.IsMatch(email, @"^[a-z0-9._+\-]+@[a-z0-9\-]+(\.[a-z0-9\-]+)+\z"))
            return Bad("Enter your email address, so your receipt can reach you");

        var now = DateTime.UtcNow;
        var payment = new EduPayment
        {
            UserId = link.UserId, PayLinkId = link.Id, PayerEmail = email,
            PlanCode = plan!.Code, PlanName = plan.Name, Days = plan.Days, Amount = plan.PriceNaira, Status = "Pending",
            Reference = PaymentReferencePrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(10)).ToLowerInvariant(),
            IsActive = true, CreatedBy = "edu-pay-link", DateCreated = now
        };
        await unitOfWork.CreateAsync(payment, ct);
        await unitOfWork.SaveChangesAsync(ct);
        try
        {
            var url = await paystack.InitializeTransactionAsync(email, ToMinor(plan.PriceNaira), payment.Reference,
                $"{EduBase()}/pay/{link.Token}?reference={payment.Reference}",
                new Dictionary<string, string> { ["purpose"] = "edu_plan", ["plan"] = plan.Code, ["payment_reference"] = payment.Reference, ["for_user"] = payment.UserId.ToString() }, ct);
            return Ok(new { paymentUrl = url }, $"Continue to pay for {FirstNameOf(student!.FullName)}");
        }
        catch (Exception ex) when (ex is PaystackApiException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Paystack checkout for Edu pay link payment {Reference} could not start.", payment.Reference);
            payment.Status = "Failed";
            unitOfWork.Update(payment);
            await unitOfWork.SaveChangesAsync(ct);
            return Fail(StatusCodes.Status502BadGateway, "We couldn't start the payment. Please try again.", "PaymentStartFailed");
        }
    }

    /// <summary>The return page for the person who paid: only a payment made through this link, and only how it went.</summary>
    public async Task<ApiResponse<object>> PayLinkPaymentAsync(string token, string reference, CancellationToken ct)
    {
        var clean = (token ?? string.Empty).Trim();
        var known = clean.Length > 0 && await unitOfWork.Query<EduPayment>()
            .AnyAsync(p => p.Reference == reference && unitOfWork.Query<EduPayLink>().Any(l => l.Id == p.PayLinkId && l.Token == clean && !l.IsDeleted), ct);
        if (!known) return NotFound("Payment");
        var (response, _) = await ConfirmPaymentAsync(reference, ct);
        if (response.StatusCode != StatusCodes.Status200OK) return response;
        var status = await unitOfWork.Query<EduPayment>().AsNoTracking().Where(x => x.Reference == reference).Select(x => x.Status).FirstAsync(ct);
        return Ok(new { status });
    }

    // ---------------------------------------------------------------- inside

    private (EduPlan? Plan, ApiResponse<object>? Error) PlanForSale(EduConfig cfg, string? code)
    {
        if (!cfg.PaidPlansEnabled) return (null, Fail(StatusCodes.Status403Forbidden, "Paid plans aren't available right now", "FeatureOff"));
        var plan = cfg.Plans.FirstOrDefault(p => p.IsActive && p.Code == (code ?? "").Trim().ToLowerInvariant());
        if (plan is null) return (null, NotFound("Plan"));
        if (plan.PriceNaira < 100) return (null, Bad("This plan has no price set"));
        if (!paystack.IsConfigured) return (null, Fail(StatusCodes.Status503ServiceUnavailable, "Online payment isn't available right now", "PaystackOff"));
        return (plan, null);
    }

    /// <summary>The link with its student and plan. Closed says why it can't be paid now, though the link itself is real.</summary>
    private async Task<(EduPayLink? Link, User? Student, EduPlan? Plan, ApiResponse<object>? Closed, ApiResponse<object>? Error)> FindPayLinkAsync(string? token, CancellationToken ct)
    {
        var clean = (token ?? string.Empty).Trim();
        var link = clean.Length is 0 or > 40 ? null : await unitOfWork.Query<EduPayLink>().FirstOrDefaultAsync(x => x.Token == clean && !x.IsDeleted, ct);
        var student = link is null ? null : await unitOfWork.Query<User>().FirstOrDefaultAsync(x => x.Id == link.UserId && !x.IsDeleted, ct);
        if (link is null || student is null) return (null, null, null, null, Fail(StatusCodes.Status404NotFound, "This payment link isn't right. Ask for it again.", "NotFound"));
        var cfg = await GetConfigAsync(ct);
        var suspended = await unitOfWork.Query<EduProfile>().AnyAsync(x => x.UserId == student.Id && !x.IsDeleted && x.IsSuspended, ct);
        if (!cfg.Enabled || suspended)
            return (link, student, null, Fail(StatusCodes.Status409Conflict, "This link can't be paid right now. Ask the person who sent it.", "LinkClosed"), null);
        var (plan, off) = PlanForSale(cfg, link.PlanCode);
        return (link, student, plan, off, null);
    }

    private async Task ClosePayLinkAsync(long linkId, DateTime paidAt, CancellationToken ct)
    {
        var link = await unitOfWork.Query<EduPayLink>().FirstOrDefaultAsync(x => x.Id == linkId, ct);
        if (link is null || link.PaidAtUtc is not null) return;
        link.PaidAtUtc = paidAt;
        link.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(link);
    }

    /// <summary>Tells the student their plan is on. Whoever paid gets Paystack's receipt.</summary>
    private async Task QueuePlanPaidEmailAsync(EduPayment payment, CancellationToken ct)
    {
        try
        {
            var user = await unitOfWork.Query<User>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == payment.UserId && !x.IsDeleted, ct);
            if (user is null || string.IsNullOrWhiteSpace(user.EmailAddress)) return;
            Queue(EmailTemplates.EduNotice(
                user.EmailAddress, user.FullName,
                subject: "Your AutVent Edu plan is active",
                eyebrow: "Plan paid for",
                heading: $"{payment.PlanName} is active",
                intro: $"Someone used your link to pay for your {payment.PlanName} plan. It adds {payment.Days} days, and you can start practising now.",
                bodyHtml: "",
                ctaLabel: "Start practising", ctaLink: $"{EduBase()}/practice",
                footerHtml: "You're getting this because a plan was paid for on your AutVent Edu account.",
                kind: "edu-plan-paid", options: emailOptions), user.Id);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The plan email for Edu payment {Reference} could not be queued.", payment.Reference);
        }
    }

    private static string FirstNameOf(string? name) => string.IsNullOrWhiteSpace(name) ? "a student" : name.Trim().Split(' ')[0];
}
