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
    public async Task<ApiResponse<object>> CheckoutAsync(long userId, string planCode, CancellationToken ct) =>
        await CheckoutAsync(userId, planCode, null, ct);

    /// <summary>
    /// Starts a Paystack checkout for a paid plan. With <paramref name="forStudentId"/>, a parent pays for a
    /// child they follow: the parent pays, the child gets the plan.
    /// </summary>
    public async Task<ApiResponse<object>> CheckoutAsync(long userId, string planCode, long? forStudentId, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var cfg = ctx!.Config;
        string? childName = null;
        if (forStudentId is { } childId && childId != userId)
        {
            if (!await unitOfWork.Query<EduParentLink>().AnyAsync(x => x.ParentUserId == userId && x.StudentUserId == childId && !x.IsDeleted, ct))
                return NotFound("Child");
            childName = await unitOfWork.Query<User>().Where(x => x.Id == childId).Select(x => x.FullName).FirstOrDefaultAsync(ct) ?? "your child";
        }
        if (!cfg.PaidPlansEnabled) return Fail(StatusCodes.Status403Forbidden, "Paid plans aren't available right now", "FeatureOff");
        var plan = cfg.Plans.FirstOrDefault(p => p.IsActive && p.Code == (planCode ?? "").Trim().ToLowerInvariant());
        if (plan is null) return NotFound("Plan");
        if (plan.PriceNaira < 100) return Bad("This plan has no price set");
        if (!paystack.IsConfigured) return Fail(StatusCodes.Status503ServiceUnavailable, "Online payment isn't available right now", "PaystackOff");
        if (childName is null) await EnsureStudentAsync(ctx, ct);

        var now = DateTime.UtcNow;
        var payment = new EduPayment
        {
            UserId = forStudentId is { } kid && childName is not null ? kid : userId,
            PaidByUserId = childName is null ? null : userId,
            PlanCode = plan.Code, PlanName = plan.Name, Days = plan.Days, Amount = plan.PriceNaira, Status = "Pending",
            Reference = PaymentReferencePrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(10)).ToLowerInvariant(),
            IsActive = true, CreatedBy = userId.ToString(), DateCreated = now
        };
        await unitOfWork.CreateAsync(payment, ct);
        await unitOfWork.SaveChangesAsync(ct);
        try
        {
            var url = await paystack.InitializeTransactionAsync(ctx.User.EmailAddress, ToMinor(plan.PriceNaira), payment.Reference,
                $"{EduBase()}/plans/return?reference={payment.Reference}",
                new Dictionary<string, string> { ["purpose"] = "edu_plan", ["plan"] = plan.Code, ["payment_reference"] = payment.Reference, ["for_user"] = payment.UserId.ToString() }, ct);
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
            if (payment.PayLinkId is { } linkId) await ClosePayLinkAsync(linkId, payment.PaidAtUtc.Value, ct);
            await RecordEarningsAsync(payment, course, ct);
            await unitOfWork.SaveChangesAsync(ct);
            if (payment.PayLinkId is not null) await QueuePlanPaidEmailAsync(payment, ct);
            var done = course is not null ? $"Payment received. You've joined {course.Title}."
                : payment.PaidByUserId is not null || payment.PayLinkId is not null ? "Payment received. Their plan is active." : "Payment received. Your plan is active.";
            return (Ok(PaymentView(payment), done), false);
        }
        finally { PaymentLock.Release(); }
    }

    public async Task<ApiResponse<object>> PaymentStatusAsync(long userId, string reference, CancellationToken ct)
    {
        var mine = await unitOfWork.Query<EduPayment>().AnyAsync(x => x.Reference == reference && (x.UserId == userId || x.PaidByUserId == userId), ct);
        if (!mine) return NotFound("Payment");
        var (response, _) = await ConfirmPaymentAsync(reference, ct);
        if (!response.Success) return response;
        // A plan's days go on top of any days left, so the payer is told when it now ends, not only how many days it added.
        var payment = await unitOfWork.Query<EduPayment>().FirstAsync(x => x.Reference == reference, ct);
        if (payment.Status != "Paid" || payment.CourseId is not null) return response;
        var endsAt = await unitOfWork.Query<EduProfile>()
            .Where(x => x.UserId == payment.UserId && !x.IsDeleted && x.PlanCode == payment.PlanCode && x.PlanExpiresAtUtc > DateTime.UtcNow)
            .Select(x => x.PlanExpiresAtUtc).FirstOrDefaultAsync(ct);
        return endsAt is null ? response : Ok(PaymentView(payment, endsAt), response.Message);
    }

    /// <summary>
    /// Records a payment that was made outside the app (an admin saw the transfer or took the cash) and gives the plan,
    /// exactly as a Paystack payment would: the plan stacks the same way, and it counts for revenue and referral earnings.
    /// Returns null when the same bank or receipt reference was already recorded.
    /// </summary>
    internal async Task<EduPayment?> RecordOfflinePaymentAsync(EduPayment payment, CancellationToken ct)
    {
        await PaymentLock.WaitAsync(ct);
        try
        {
            if (payment.ExternalReference is { } external)
            {
                var key = external.ToLower();
                if (await unitOfWork.Query<EduPayment>().AnyAsync(x => !x.IsDeleted && x.Status == "Paid" && x.ExternalReference != null && x.ExternalReference.ToLower() == key, ct))
                    return null;
            }

            await using var tx = await unitOfWork.BeginTransactionAsync(ct);
            // Saved first so it has an id: earnings are keyed on the payment's id.
            var paidAt = payment.PaidAtUtc ?? DateTime.UtcNow;
            payment.Status = "Pending";
            payment.PaidAtUtc = null;
            await unitOfWork.CreateAsync(payment, ct);
            await unitOfWork.SaveChangesAsync(ct);

            payment.Status = "Paid";
            payment.PaidAtUtc = paidAt;
            payment.DateUpdated = DateTime.UtcNow;
            unitOfWork.Update(payment);
            await ApplyPlanAsync(payment.UserId, payment.PlanCode, payment.Days, ct);
            await RecordEarningsAsync(payment, null, ct);
            await unitOfWork.SaveChangesAsync(ct);
            await unitOfWork.CommitTransactionAsync(tx, ct);
            return payment;
        }
        finally { PaymentLock.Release(); }
    }

    /// <summary>
    /// Voids a grant or a recorded payment: its days come off the student's plan (if they're still on that plan; it ends
    /// now at the earliest), any referral earning it paid is reversed, and it stops counting as revenue. If they've
    /// switched plans since, nothing comes off: their days moved to the new plan with the ones they paid for, and can't
    /// be told apart. PlanNow is the plan they're on now, if one is running.
    /// </summary>
    internal async Task<(bool PlanChanged, DateTime? PlanEndsAtUtc, decimal EarningsReversed, string? PlanNow)> VoidPaymentAsync(EduPayment payment, long adminId, string reason, CancellationToken ct)
    {
        await PaymentLock.WaitAsync(ct);
        try
        {
            var now = DateTime.UtcNow;
            await using var tx = await unitOfWork.BeginTransactionAsync(ct);
            payment.Status = "Voided";
            payment.VoidedAtUtc = now;
            payment.VoidReason = reason;
            payment.UpdatedBy = adminId.ToString();
            payment.DateUpdated = now;
            unitOfWork.Update(payment);

            var changed = false;
            DateTime? endsAt = null;
            var profile = await unitOfWork.Query<EduProfile>().FirstOrDefaultAsync(x => x.UserId == payment.UserId && !x.IsDeleted, ct);
            if (profile is not null && profile.PlanCode == payment.PlanCode && profile.PlanExpiresAtUtc is { } expires)
            {
                var back = expires.AddDays(-payment.Days);
                profile.PlanExpiresAtUtc = back < now ? now : back;
                profile.DateUpdated = now;
                unitOfWork.Update(profile);
                changed = true;
                endsAt = profile.PlanExpiresAtUtc;
            }

            var earnings = await unitOfWork.Query<EduEarning>().Where(x => x.PaymentId == payment.Id && !x.IsDeleted).ToListAsync(ct);
            foreach (var e in earnings)
            {
                e.IsDeleted = true;
                e.DateDeleted = now;
                e.UpdatedBy = adminId.ToString();
                unitOfWork.Update(e);
            }
            await unitOfWork.SaveChangesAsync(ct);
            await unitOfWork.CommitTransactionAsync(tx, ct);
            return (changed, endsAt, earnings.Sum(x => x.Amount), profile?.PlanCode is { } code && profile.PlanExpiresAtUtc > now ? code : null);
        }
        finally { PaymentLock.Release(); }
    }

    /// <summary>
    /// Gives (or extends) a plan. Its days go on top of the days left on a running plan, day for day, even when it's a
    /// different plan: switching never loses days already paid for or given. With no plan running, they start now.
    /// </summary>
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
            var from = profile.PlanCode is not null && profile.PlanExpiresAtUtc > now ? profile.PlanExpiresAtUtc.Value : now;
            profile.PlanCode = planCode;
            profile.PlanExpiresAtUtc = from.AddDays(days);
        }
        profile.DateUpdated = now;
    }

    private static object PaymentView(EduPayment p, DateTime? planEndsAtUtc = null) => new { p.Reference, p.PlanCode, p.PlanName, p.Amount, p.Days, p.Status, p.PaidAtUtc, p.CourseId, forChild = p.PaidByUserId is not null, planEndsAtUtc };

    public async Task<ApiResponse<object>> MyPaymentsAsync(long userId, CancellationToken ct) => await MyPaymentsAsync(userId, 1, ct);

    /// <summary>Payments the person made or received (a parent paying for them), 20 a page.</summary>
    public async Task<ApiResponse<object>> MyPaymentsAsync(long userId, int page, CancellationToken ct)
    {
        const int pageSize = 20;
        var q = unitOfWork.Query<EduPayment>().Where(x => (x.UserId == userId || x.PaidByUserId == userId) && !x.IsDeleted && x.Status != "Pending"
            // Someone else's failed try at a student's link isn't the student's to worry about.
            && (x.PayLinkId == null || x.Status == "Paid"));
        var total = await q.CountAsync(ct);
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        page = Math.Clamp(page, 1, pages);
        var rows = await q.OrderByDescending(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                x.Reference, x.PlanName, x.Amount, x.Days, x.Status, x.PaidAtUtc, x.IsGrant, x.CourseId, byLink = x.PayLinkId != null,
                // Who it was for, when a parent paid for their child; who paid, when the child is looking.
                forName = x.PaidByUserId == userId ? unitOfWork.Query<User>().Where(u => u.Id == x.UserId).Select(u => u.FullName).FirstOrDefault() : null,
                paidByName = x.PaidByUserId != null && x.PaidByUserId != userId ? unitOfWork.Query<User>().Where(u => u.Id == x.PaidByUserId).Select(u => u.FullName).FirstOrDefault() : null,
            }).ToListAsync(ct);
        return Ok(new { payments = rows, paging = new { page, pageSize, total, pages } });
    }
}
