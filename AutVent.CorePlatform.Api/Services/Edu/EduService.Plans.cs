using System.Security.Cryptography;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Payments;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.Edu;

public sealed partial class EduService
{
    private static long ToMinor(decimal amount) => (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);

    /// <summary>Starts a Paystack checkout for a paid plan. The money goes to AutVent.</summary>
    public async Task<ApiResponse<object>> CheckoutAsync(long userId, string planCode, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var cfg = ctx!.Config;
        if (!cfg.PaidPlansEnabled) return Fail(StatusCodes.Status403Forbidden, "Paid plans aren't available right now", "FeatureOff");
        var plan = cfg.Plans.FirstOrDefault(p => p.IsActive && p.Code == (planCode ?? "").Trim().ToLowerInvariant());
        if (plan is null) return NotFound("Plan");
        if (plan.PriceNaira < 100) return Bad("This plan has no price set");
        if (!paystack.IsConfigured) return Fail(StatusCodes.Status503ServiceUnavailable, "Online payment isn't available right now", "PaystackOff");
        await EnsureStudentAsync(ctx, ct);

        var now = DateTime.UtcNow;
        var payment = new EduPayment
        {
            UserId = userId, PlanCode = plan.Code, PlanName = plan.Name, Days = plan.Days, Amount = plan.PriceNaira, Status = "Pending",
            Reference = PaymentReferencePrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(10)).ToLowerInvariant(),
            IsActive = true, CreatedBy = userId.ToString(), DateCreated = now
        };
        await unitOfWork.CreateAsync(payment, ct);
        await unitOfWork.SaveChangesAsync(ct);
        try
        {
            var url = await paystack.InitializeTransactionAsync(ctx.User.EmailAddress, ToMinor(plan.PriceNaira), payment.Reference,
                $"{EduBase()}/plans/return?reference={payment.Reference}",
                new Dictionary<string, string> { ["purpose"] = "edu_plan", ["plan"] = plan.Code, ["payment_reference"] = payment.Reference }, ct);
            return Ok(new { paymentUrl = url, reference = payment.Reference, amount = plan.PriceNaira }, "Continue to payment");
        }
        catch (Exception ex) when (ex is PaystackApiException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Paystack checkout for Edu plan {Reference} could not start.", payment.Reference);
            payment.Status = "Failed";
            unitOfWork.Update(payment);
            await unitOfWork.SaveChangesAsync(ct);
            return Fail(StatusCodes.Status502BadGateway, "We couldn't start the payment. Please try again.", "PaymentStartFailed");
        }
    }

    /// <summary>
    /// Checks a plan payment with Paystack and, if it succeeded, gives the plan once. Called by the return
    /// page and the webhook. Retry is true when Paystack couldn't be reached.
    /// </summary>
    public async Task<(ApiResponse<object> Response, bool Retry)> ConfirmPaymentAsync(string reference, CancellationToken ct)
    {
        var clean = (reference ?? string.Empty).Trim();
        if (!clean.StartsWith(PaymentReferencePrefix, StringComparison.Ordinal) || clean.Length > 100) return (NotFound("Payment"), false);

        await PaymentLock.WaitAsync(ct);
        try
        {
            var payment = await unitOfWork.Query<EduPayment>().FirstOrDefaultAsync(x => x.Reference == clean && !x.IsDeleted, ct);
            if (payment is null) return (NotFound("Payment"), false);
            if (payment.Status == "Paid") return (Ok(PaymentView(payment)), false);

            PaystackTransaction? tx;
            try { tx = await paystack.VerifyTransactionAsync(clean, ct); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or PaystackApiException)
            {
                logger.LogWarning(ex, "Couldn't verify Edu payment {Reference} with Paystack.", clean);
                return (Ok(PaymentView(payment)), true);
            }
            if (tx is null) return (Ok(PaymentView(payment)), false);
            if (!string.Equals(tx.Status, "success", StringComparison.OrdinalIgnoreCase))
            {
                if (tx.Status is "failed" or "reversed" or "abandoned")
                {
                    payment.Status = "Failed";
                    payment.DateUpdated = DateTime.UtcNow;
                    unitOfWork.Update(payment);
                    await unitOfWork.SaveChangesAsync(ct);
                }
                return (Ok(PaymentView(payment)), false);
            }
            var paidMinor = tx.RequestedAmountMinor ?? tx.AmountMinor;
            if (paidMinor < ToMinor(payment.Amount) || !string.Equals(tx.Currency, "NGN", StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning("Edu payment {Reference} paid {Paid} {Currency}; expected {Expected}.", clean, paidMinor, tx.Currency, ToMinor(payment.Amount));
                return (Fail(StatusCodes.Status409Conflict, "This payment doesn't match what was bought. Contact support.", "PaymentMismatch"), false);
            }

            payment.Status = "Paid";
            payment.PaidAtUtc = tx.PaidAtUtc ?? DateTime.UtcNow;
            payment.DateUpdated = DateTime.UtcNow;
            unitOfWork.Update(payment);
            EduCourse? course = null;
            if (payment.CourseId is { } courseId)
            {
                course = await unitOfWork.Query<EduCourse>().FirstOrDefaultAsync(x => x.Id == courseId, ct);
                if (course is not null) await EnrollAsync(course, payment.UserId, ct);
            }
            else await ApplyPlanAsync(payment.UserId, payment.PlanCode, payment.Days, ct);
            await RecordEarningsAsync(payment, course, ct);
            await unitOfWork.SaveChangesAsync(ct);
            return (Ok(PaymentView(payment), course is null ? "Payment received. Your plan is active." : $"Payment received. You've joined {course.Title}."), false);
        }
        finally { PaymentLock.Release(); }
    }

    public async Task<ApiResponse<object>> PaymentStatusAsync(long userId, string reference, CancellationToken ct)
    {
        var mine = await unitOfWork.Query<EduPayment>().AnyAsync(x => x.Reference == reference && x.UserId == userId, ct);
        if (!mine) return NotFound("Payment");
        var (response, _) = await ConfirmPaymentAsync(reference, ct);
        return response;
    }

    /// <summary>Gives (or extends) a plan. Same plan stacks on the time left; a new plan starts now.</summary>
    internal async Task ApplyPlanAsync(long userId, string? planCode, int days, CancellationToken ct)
    {
        var profile = await unitOfWork.Query<EduProfile>().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        if (profile is null)
        {
            var user = await unitOfWork.Query<User>().FirstAsync(x => x.Id == userId, ct);
            profile = NewProfile(user);
            profile.IsStudent = true;
            await unitOfWork.CreateAsync(profile, ct);
        }
        else unitOfWork.Update(profile);
        var now = DateTime.UtcNow;
        if (planCode is null)
        {
            profile.PlanCode = null;
            profile.PlanExpiresAtUtc = null;
        }
        else
        {
            var from = profile.PlanCode == planCode && profile.PlanExpiresAtUtc > now ? profile.PlanExpiresAtUtc.Value : now;
            profile.PlanCode = planCode;
            profile.PlanExpiresAtUtc = from.AddDays(days);
        }
        profile.DateUpdated = now;
    }

    private static object PaymentView(EduPayment p) => new { p.Reference, p.PlanCode, p.PlanName, p.Amount, p.Days, p.Status, p.PaidAtUtc, p.CourseId };

    public async Task<ApiResponse<object>> MyPaymentsAsync(long userId, CancellationToken ct)
    {
        var rows = await unitOfWork.Query<EduPayment>().Where(x => x.UserId == userId && !x.IsDeleted && x.Status != "Pending")
            .OrderByDescending(x => x.Id).Take(50)
            .Select(x => new { x.Reference, x.PlanName, x.Amount, x.Days, x.Status, x.PaidAtUtc, x.IsGrant }).ToListAsync(ct);
        return Ok(new { payments = rows });
    }
}
