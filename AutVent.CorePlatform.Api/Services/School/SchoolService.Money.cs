using System.Security.Cryptography;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Payments;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.School;

public sealed partial class SchoolService
{
    public const string FeeReferencePrefix = "avsch_";
    private static readonly SemaphoreSlim FeeLock = new(1, 1);

    internal sealed record BillLine(long FeeItemId, string Name, decimal Amount);

    // ---------------------------------------------------------------- fee items

    public async Task<ApiResponse<object>> ListFeesAsync(long userId, string? session, int? term, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Fees, ct);
        if (error is not null) return error;
        var s = session ?? ctx.Profile.CurrentSession;
        var t = term ?? ctx.Profile.CurrentTerm;
        var b = ctx.BusinessId;

        var items = await unitOfWork.Query<SchoolFeeItem>()
            .Where(x => x.BusinessId == b && !x.IsDeleted && x.Session == s && x.Term == t)
            .OrderBy(x => x.Name).ToListAsync(ct);
        var bills = await unitOfWork.Query<SchoolFeeBill>()
            .Where(x => x.BusinessId == b && !x.IsDeleted && x.Session == s && x.Term == t)
            .ToListAsync(ct);
        var studentIds = bills.Select(x => x.StudentId).ToList();
        var students = await unitOfWork.Query<SchoolStudent>().Where(x => studentIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var classes = await unitOfWork.Query<SchoolClass>().Where(x => x.BusinessId == b).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var payments = await unitOfWork.Query<SchoolFeePayment>()
            .Where(x => x.BusinessId == b && !x.IsDeleted && x.Status == "Paid")
            .OrderByDescending(x => x.Id).Take(30).ToListAsync(ct);

        return Ok(new
        {
            session = s, term = t,
            onlineReady = !string.IsNullOrEmpty(ctx.Business.PaystackSubaccountCode) && FeatureOn(ctx.Profile, "onlineFees"),
            settlement = new { bankName = ctx.Business.ShopSettlementBankName, accountNumber = Mask(ctx.Business.ShopSettlementAccountNumber), accountName = ctx.Business.ShopSettlementAccountName, hasSubaccount = !string.IsNullOrEmpty(ctx.Business.PaystackSubaccountCode) },
            feePercent = FeePercent(ctx.Profile),
            items = items.Select(i => new
            {
                i.Id, i.Name, i.Amount, i.Session, i.Term, i.DueDate, i.IsMandatory,
                classIds = Read<List<long>>(i.ClassIdsJson) ?? [],
                classes = (Read<List<long>>(i.ClassIdsJson) ?? []).Select(c => classes.GetValueOrDefault(c)).Where(n => n != null)
            }),
            totals = new
            {
                billed = bills.Sum(x => x.Total), collected = bills.Sum(x => x.AmountPaid),
                outstanding = bills.Sum(x => x.Total - x.AmountPaid),
                paid = bills.Count(x => x.Status == "Paid"), partPaid = bills.Count(x => x.Status == "PartPaid"), unpaid = bills.Count(x => x.Status == "Unpaid")
            },
            bills = bills.OrderBy(x => students.GetValueOrDefault(x.StudentId)?.FullName).Select(x =>
            {
                var st = students.GetValueOrDefault(x.StudentId);
                return new
                {
                    x.Id, x.StudentId, student = st?.FullName, st?.AdmissionNumber,
                    @class = st?.ClassId is { } c ? classes.GetValueOrDefault(c) : null,
                    x.Total, x.AmountPaid, balance = x.Total - x.AmountPaid, x.Status,
                    lines = Read<List<BillLine>>(x.LinesJson) ?? []
                };
            }),
            recentPayments = payments.Select(p => new
            {
                p.Id, p.BillId, student = students.GetValueOrDefault(p.StudentId)?.FullName, p.Amount, p.Channel, p.Reference, p.PaidAtUtc, p.PayerName
            })
        });
    }

    public async Task<ApiResponse<object>> SaveFeeItemAsync(long userId, long? id, SaveSchoolFeeItemRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Fees, ct);
        if (error is not null) return error;
        if (string.IsNullOrWhiteSpace(r.Name)) return Bad("Name the fee");
        if (r.Amount <= 0 || r.Amount > 100_000_000) return Bad("Enter a fee amount");
        var term = r.Term ?? ctx.Profile.CurrentTerm;
        if (term < 1 || term > ctx.Profile.TermsPerSession) return Bad("Pick a valid term");

        SchoolFeeItem item;
        if (id is null) { item = New<SchoolFeeItem>(ctx); item.BusinessId = ctx.BusinessId; }
        else
        {
            var found = await Find<SchoolFeeItem>(ctx, id.Value, ct);
            if (found is null) return NotFound("Fee");
            item = found;
            Touch(item, ctx);
        }
        var classIds = r.ClassIds ?? [];
        if (classIds.Count > 0)
        {
            var valid = await unitOfWork.Query<SchoolClass>().CountAsync(x => x.BusinessId == ctx.BusinessId && classIds.Contains(x.Id) && !x.IsDeleted, ct);
            if (valid != classIds.Distinct().Count()) return Bad("One of those classes isn't in this school");
        }
        item.Name = r.Name.Trim();
        item.Amount = Math.Round(r.Amount, 2);
        item.Session = Clip(r.Session, 30) ?? ctx.Profile.CurrentSession;
        item.Term = term;
        item.ClassIdsJson = Write(classIds.Distinct().ToList());
        item.DueDate = r.DueDate;
        item.IsMandatory = r.IsMandatory;
        await Upsert(item, id is null, ct);
        return Ok(new { item.Id }, "Fee saved");
    }

    public async Task<ApiResponse<object>> DeleteFeeItemAsync(long userId, long id, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Fees, ct);
        if (error is not null) return error;
        var item = await Find<SchoolFeeItem>(ctx, id, ct);
        if (item is null) return NotFound("Fee");
        SoftDelete(item, ctx);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { id }, "Fee removed. Bills already sent keep it until you regenerate them.");
    }

    /// <summary>
    /// Builds (or refreshes) each student's bill for the term from the fee items that apply to their class.
    /// Payments already made are kept; a bill never drops below what has been paid.
    /// </summary>
    public async Task<ApiResponse<object>> GenerateBillsAsync(long userId, GenerateSchoolBillsRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Fees, ct);
        if (error is not null) return error;
        var s = Clip(r.Session, 30) ?? ctx.Profile.CurrentSession;
        var t = r.Term ?? ctx.Profile.CurrentTerm;
        var b = ctx.BusinessId;

        var items = await unitOfWork.Query<SchoolFeeItem>().Where(x => x.BusinessId == b && !x.IsDeleted && x.Session == s && x.Term == t).ToListAsync(ct);
        if (items.Count == 0) return Bad("Add the fees for this term first");
        var q = unitOfWork.Query<SchoolStudent>().Where(x => x.BusinessId == b && !x.IsDeleted && x.Status == "Active");
        if (r.ClassId is { } cid) q = q.Where(x => x.ClassId == cid);
        var students = await q.ToListAsync(ct);
        var existing = await unitOfWork.Query<SchoolFeeBill>().Where(x => x.BusinessId == b && !x.IsDeleted && x.Session == s && x.Term == t).ToListAsync(ct);

        int made = 0, updated = 0;
        foreach (var st in students)
        {
            var lines = items.Where(i =>
                {
                    var cls = Read<List<long>>(i.ClassIdsJson) ?? [];
                    return cls.Count == 0 || (st.ClassId is { } c && cls.Contains(c));
                })
                .Select(i => new BillLine(i.Id, i.Name, i.Amount)).ToList();
            if (lines.Count == 0) continue;
            var total = lines.Sum(x => x.Amount);
            var bill = existing.FirstOrDefault(x => x.StudentId == st.Id);
            if (bill is null)
            {
                bill = New<SchoolFeeBill>(ctx);
                bill.BusinessId = b;
                bill.StudentId = st.Id;
                bill.Session = s;
                bill.Term = t;
                bill.LinesJson = Write(lines);
                bill.Total = total;
                bill.Status = "Unpaid";
                await unitOfWork.CreateAsync(bill, ct);
                made++;
            }
            else
            {
                bill.LinesJson = Write(lines);
                bill.Total = Math.Max(total, bill.AmountPaid);
                bill.Status = BillStatus(bill);
                Touch(bill, ctx);
                unitOfWork.Update(bill);
                updated++;
            }
        }
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { made, updated }, $"{made} new bill{(made == 1 ? "" : "s")}, {updated} updated");
    }

    internal static string BillStatus(SchoolFeeBill bill) =>
        bill.AmountPaid <= 0 ? "Unpaid" : bill.AmountPaid >= bill.Total ? "Paid" : "PartPaid";

    public async Task<ApiResponse<object>> RecordPaymentAsync(long userId, long billId, RecordSchoolFeePaymentRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Fees, ct);
        if (error is not null) return error;
        if (r.Channel is not ("Cash" or "Transfer" or "POS" or "Cheque")) return Bad("Pick how it was paid");
        var bill = await Find<SchoolFeeBill>(ctx, billId, ct);
        if (bill is null) return NotFound("Bill");
        var balance = bill.Total - bill.AmountPaid;
        if (r.Amount <= 0) return Bad("Enter the amount paid");
        if (r.Amount > balance) return Bad($"That's more than the balance of ₦{balance:N2}");

        var now = DateTime.UtcNow;
        var payment = New<SchoolFeePayment>(ctx);
        payment.BusinessId = ctx.BusinessId;
        payment.BillId = bill.Id;
        payment.StudentId = bill.StudentId;
        payment.Amount = Math.Round(r.Amount, 2);
        payment.Channel = r.Channel;
        payment.Reference = "man_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        payment.Status = "Paid";
        payment.PaidAtUtc = now;
        payment.PayerName = Clip(r.PayerName, 200);
        payment.RecordedByUserId = ctx.UserId;
        payment.Note = Clip(r.Note, 500);
        await unitOfWork.CreateAsync(payment, ct);

        bill.AmountPaid += payment.Amount;
        bill.Status = BillStatus(bill);
        Touch(bill, ctx);
        unitOfWork.Update(bill);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { payment.Id, payment.Reference, bill.AmountPaid, bill.Status }, "Payment recorded");
    }

    // ---------------------------------------------------------------- online fees (Paystack split to the school's subaccount)

    internal decimal OnlineFee(SchoolProfile p, decimal amount)
    {
        var fee = Math.Round(amount * FeePercent(p) / 100m, 2);
        var cap = schoolOptions.Value.FeeCapNaira;
        return cap > 0 ? Math.Min(fee, cap) : fee;
    }

    private static long ToMinor(decimal amount) => (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);

    /// <summary>Starts a Paystack checkout for (part of) a bill. Used by the parent portal.</summary>
    internal async Task<ApiResponse<object>> StartOnlinePaymentAsync(
        Business business, SchoolProfile profile, SchoolFeeBill bill, decimal? amount, string payerEmail, string payerName, long payerUserId, CancellationToken ct)
    {
        if (RequireFeature(profile, "onlineFees", "Online fee payment") is { } off) return off;
        if (string.IsNullOrEmpty(business.PaystackSubaccountCode))
            return Fail(StatusCodes.Status409Conflict, "The school hasn't set up the account fees are paid into yet", "NoSettlement");
        if (!paystack.IsConfigured)
            return Fail(StatusCodes.Status503ServiceUnavailable, "Online payment isn't available right now", "PaystackOff");
        var balance = bill.Total - bill.AmountPaid;
        if (balance <= 0) return Bad("This bill is fully paid");
        var pay = Math.Round(amount ?? balance, 2);
        if (pay < 100) return Bad("The smallest online payment is ₦100");
        if (pay > balance) return Bad($"That's more than the balance of ₦{balance:N2}");

        var fee = OnlineFee(profile, pay);
        var payment = new SchoolFeePayment
        {
            BusinessId = business.Id,
            BillId = bill.Id,
            StudentId = bill.StudentId,
            Amount = pay,
            AutVentFee = fee,
            Channel = "Online",
            Reference = FeeReferencePrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(10)).ToLowerInvariant(),
            Status = "Pending",
            PayerName = payerName,
            PayerEmail = payerEmail,
            PaystackSubaccountCode = business.PaystackSubaccountCode,
            RecordedByUserId = payerUserId,
            IsActive = true,
            CreatedBy = payerUserId.ToString(),
            DateCreated = DateTime.UtcNow
        };
        await unitOfWork.CreateAsync(payment, ct);
        await unitOfWork.SaveChangesAsync(ct);

        try
        {
            var url = await paystack.InitializeSplitTransactionAsync(
                payerEmail, ToMinor(pay), payment.Reference,
                $"{FrontendBase()}/portal/fees/return?reference={payment.Reference}",
                new PaystackSplit(business.PaystackSubaccountCode, ToMinor(fee), schoolOptions.Value.PaystackFeeBearer),
                new Dictionary<string, string>
                {
                    ["purpose"] = "school_fee",
                    ["school"] = business.BusinessName,
                    ["bill_id"] = bill.Id.ToString(),
                    ["payment_reference"] = payment.Reference
                }, ct);
            return Ok(new { paymentUrl = url, reference = payment.Reference, amount = pay }, "Continue to payment");
        }
        catch (Exception ex) when (ex is PaystackApiException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Paystack checkout for school fee {Reference} could not start.", payment.Reference);
            payment.Status = "Failed";
            payment.Note = "Payment could not start.";
            unitOfWork.Update(payment);
            await unitOfWork.SaveChangesAsync(ct);
            return Fail(StatusCodes.Status502BadGateway, "We couldn't start the payment. Please try again.", "PaymentStartFailed");
        }
    }

    /// <summary>
    /// Checks a fee payment with Paystack and, if it succeeded, credits the bill once. Safe to call from
    /// the webhook and the return page at the same time. Retry is true when Paystack couldn't be reached.
    /// </summary>
    public async Task<(ApiResponse<object> Response, bool Retry)> ConfirmFeePaymentAsync(string reference, CancellationToken ct)
    {
        var clean = (reference ?? string.Empty).Trim();
        if (!clean.StartsWith(FeeReferencePrefix, StringComparison.Ordinal) || clean.Length > 100)
            return (NotFound("Payment"), false);

        await FeeLock.WaitAsync(ct);
        try
        {
            var payment = await unitOfWork.Query<SchoolFeePayment>().FirstOrDefaultAsync(x => x.Reference == clean && !x.IsDeleted, ct);
            if (payment is null) return (NotFound("Payment"), false);
            if (payment.Status == "Paid") return (Ok(PaymentView(payment)), false);

            PaystackTransaction? tx;
            try { tx = await paystack.VerifyTransactionAsync(clean, ct); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or PaystackApiException)
            {
                logger.LogWarning(ex, "Couldn't verify school fee {Reference} with Paystack.", clean);
                return (Ok(PaymentView(payment)), true);
            }
            if (tx is null) return (Ok(PaymentView(payment)), false);
            if (!string.Equals(tx.Status, "success", StringComparison.OrdinalIgnoreCase))
            {
                if (tx.Status is "failed" or "reversed")
                {
                    payment.Status = "Failed";
                    payment.Note = Clip(tx.GatewayResponse, 500);
                    payment.DateUpdated = DateTime.UtcNow;
                    unitOfWork.Update(payment);
                    await unitOfWork.SaveChangesAsync(ct);
                }
                return (Ok(PaymentView(payment)), false);
            }

            var paidMinor = tx.RequestedAmountMinor ?? tx.AmountMinor;
            var wrongSub = tx.SubaccountCode is not null && payment.PaystackSubaccountCode is not null &&
                           !string.Equals(tx.SubaccountCode, payment.PaystackSubaccountCode, StringComparison.OrdinalIgnoreCase);
            if (paidMinor < ToMinor(payment.Amount) || !string.Equals(tx.Currency, "NGN", StringComparison.OrdinalIgnoreCase) || wrongSub)
            {
                logger.LogWarning("School fee {Reference} paid {Paid} {Currency} to {Sub}; expected {Expected} to {ExpectedSub}.",
                    clean, paidMinor, tx.Currency, tx.SubaccountCode, ToMinor(payment.Amount), payment.PaystackSubaccountCode);
                return (Fail(StatusCodes.Status409Conflict, "This payment doesn't match the bill. The school has been told.", "PaymentMismatch"), false);
            }

            var now = DateTime.UtcNow;
            // Claim the payment with a guarded update so a second API instance can't credit it twice.
            var claimed = await unitOfWork.Query<SchoolFeePayment>()
                .Where(x => x.Id == payment.Id && x.Status != "Paid")
                .ExecuteUpdateAsync(u => u
                    .SetProperty(x => x.Status, "Paid")
                    .SetProperty(x => x.PaidAtUtc, tx.PaidAtUtc ?? now)
                    .SetProperty(x => x.PaystackTransactionId, tx.Id)
                    .SetProperty(x => x.DateUpdated, now), ct);
            if (claimed == 1)
            {
                await unitOfWork.Query<SchoolFeeBill>()
                    .Where(x => x.Id == payment.BillId)
                    .ExecuteUpdateAsync(u => u
                        .SetProperty(x => x.AmountPaid, x => x.AmountPaid + payment.Amount)
                        .SetProperty(x => x.DateUpdated, now), ct);
                await unitOfWork.Query<SchoolFeeBill>()
                    .Where(x => x.Id == payment.BillId)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.Status,
                        x => x.AmountPaid <= 0 ? "Unpaid" : x.AmountPaid >= x.Total ? "Paid" : "PartPaid"), ct);
            }
            var fresh = await unitOfWork.Query<SchoolFeePayment>().AsNoTracking().FirstAsync(x => x.Id == payment.Id, ct);
            return (Ok(PaymentView(fresh), "Payment received"), false);
        }
        finally
        {
            FeeLock.Release();
        }
    }

    internal static object PaymentView(SchoolFeePayment p) =>
        new { p.Reference, p.Amount, p.Status, p.Channel, p.PaidAtUtc, p.BillId, p.StudentId };

    // ---------------------------------------------------------------- payroll

    public async Task<ApiResponse<object>> ListPayrollAsync(long userId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Payroll, ct);
        if (error is not null) return error;
        if (RequireFeature(ctx.Profile, "payroll", "Payroll") is { } off) return off;
        var b = ctx.BusinessId;
        var staff = await unitOfWork.Query<Staff>().Include(x => x.Role).Where(x => x.BusinessId == b && !x.IsDeleted).OrderBy(x => x.FullName).ToListAsync(ct);
        var salaries = await unitOfWork.Query<SchoolSalary>().Where(x => x.BusinessId == b && !x.IsDeleted).ToListAsync(ct);
        var runs = await unitOfWork.Query<SchoolPayrollRun>().Where(x => x.BusinessId == b && !x.IsDeleted).OrderByDescending(x => x.Month).Take(24).ToListAsync(ct);
        return Ok(new
        {
            staff = staff.Select(s =>
            {
                var sal = salaries.FirstOrDefault(x => x.StaffId == s.Id);
                var allow = sal is null ? [] : Read<List<SchoolPayLine>>(sal.AllowancesJson) ?? [];
                var ded = sal is null ? [] : Read<List<SchoolPayLine>>(sal.DeductionsJson) ?? [];
                var gross = (sal?.BaseSalary ?? 0) + allow.Sum(x => x.Amount);
                return new
                {
                    staffId = s.Id, s.FullName, s.JobTitle, role = s.Role?.Name, s.IsActive,
                    salary = sal is null ? null : new
                    {
                        sal.BaseSalary, allowances = allow, deductions = ded, sal.BankName,
                        accountNumber = Mask(sal.AccountNumber), sal.AccountName,
                        gross, net = gross - ded.Sum(x => x.Amount)
                    }
                };
            }),
            runs = runs.Select(r => new { r.Id, r.Month, r.TotalGross, r.TotalNet, r.PaidAtUtc, r.PaymentNote, approval = ApprovalView(r) })
        });
    }

    private static string? Mask(string? account) =>
        string.IsNullOrEmpty(account) || account.Length < 4 ? account : new string('•', account.Length - 4) + account[^4..];

    public async Task<ApiResponse<object>> SaveSalaryAsync(long userId, long staffId, SaveSchoolSalaryRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Payroll, ct);
        if (error is not null) return error;
        if (RequireFeature(ctx.Profile, "payroll", "Payroll") is { } off) return off;
        if (!await IsStaffAsync(ctx.BusinessId, staffId, ct)) return NotFound("Staff member");
        if (r.BaseSalary < 0 || r.BaseSalary > 100_000_000) return Bad("Enter a valid salary");
        var allow = (r.Allowances ?? []).Where(x => !string.IsNullOrWhiteSpace(x.Name) && x.Amount > 0).ToList();
        var ded = (r.Deductions ?? []).Where(x => !string.IsNullOrWhiteSpace(x.Name) && x.Amount > 0).ToList();
        if (ded.Sum(x => x.Amount) > r.BaseSalary + allow.Sum(x => x.Amount)) return Bad("Deductions can't be more than the gross pay");
        if (r.AccountNumber is { Length: > 0 } acct && (acct.Length != 10 || !acct.All(char.IsDigit))) return Bad("Account numbers are 10 digits");

        var sal = await unitOfWork.Query<SchoolSalary>().FirstOrDefaultAsync(x => x.BusinessId == ctx.BusinessId && x.StaffId == staffId && !x.IsDeleted, ct);
        var isNew = sal is null;
        if (sal is null) { sal = New<SchoolSalary>(ctx); sal.BusinessId = ctx.BusinessId; sal.StaffId = staffId; }
        else Touch(sal, ctx);
        sal.BaseSalary = Math.Round(r.BaseSalary, 2);
        sal.AllowancesJson = Write(allow);
        sal.DeductionsJson = Write(ded);
        sal.BankName = Clip(r.BankName, 100) ?? sal.BankName;
        if (!string.IsNullOrWhiteSpace(r.AccountNumber)) sal.AccountNumber = r.AccountNumber.Trim();
        sal.AccountName = Clip(r.AccountName, 200) ?? sal.AccountName;
        await Upsert(sal, isNew, ct);
        return Ok(new { sal.Id }, "Salary saved");
    }

    /// <summary>Drafts a month's payroll from current salaries. A draft can be rebuilt until it is sent for approval.</summary>
    public async Task<ApiResponse<object>> CreatePayrollRunAsync(long userId, CreateSchoolPayrollRunRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Payroll, ct);
        if (error is not null) return error;
        if (RequireFeature(ctx.Profile, "payroll", "Payroll") is { } off) return off;
        if (!DateTime.TryParseExact(r.Month, "yyyy-MM", null, System.Globalization.DateTimeStyles.None, out _)) return Bad("Pick a month");
        var b = ctx.BusinessId;

        var run = await unitOfWork.Query<SchoolPayrollRun>().FirstOrDefaultAsync(x => x.BusinessId == b && x.Month == r.Month && !x.IsDeleted, ct);
        if (run is { Status: not (SchoolApprovalStatus.Draft or SchoolApprovalStatus.Rejected) })
            return Bad($"{r.Month} payroll is already {run.Status.ToLowerInvariant()}");

        var staff = await unitOfWork.Query<Staff>().Where(x => x.BusinessId == b && !x.IsDeleted && x.IsActive).ToListAsync(ct);
        var salaries = await unitOfWork.Query<SchoolSalary>().Where(x => x.BusinessId == b && !x.IsDeleted && x.BaseSalary > 0).ToListAsync(ct);
        var paid = staff.Select(s => (s, sal: salaries.FirstOrDefault(x => x.StaffId == s.Id))).Where(x => x.sal is not null).ToList();
        if (paid.Count == 0) return Bad("Set salaries for your staff first");

        var isNew = run is null;
        if (run is null)
        {
            run = New<SchoolPayrollRun>(ctx);
            Stamp(run, ctx);
            run.Month = r.Month;
            await unitOfWork.CreateAsync(run, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }
        else
        {
            var old = await unitOfWork.Query<SchoolPayslip>().Where(x => x.RunId == run.Id && !x.IsDeleted).ToListAsync(ct);
            foreach (var o in old) SoftDelete(o, ctx);
            run.Status = SchoolApprovalStatus.Draft;
            Touch(run, ctx);
        }

        decimal gross = 0, net = 0;
        foreach (var (s, sal) in paid)
        {
            var allow = Read<List<SchoolPayLine>>(sal!.AllowancesJson) ?? [];
            var ded = Read<List<SchoolPayLine>>(sal.DeductionsJson) ?? [];
            var g = sal.BaseSalary + allow.Sum(x => x.Amount);
            var d = ded.Sum(x => x.Amount);
            var slip = New<SchoolPayslip>(ctx);
            slip.BusinessId = b;
            slip.RunId = run.Id;
            slip.StaffId = s.Id;
            slip.StaffName = s.FullName;
            slip.Gross = g;
            slip.Deductions = d;
            slip.Net = g - d;
            slip.LinesJson = Write(new { basic = sal.BaseSalary, allowances = allow, deductions = ded });
            slip.Status = "Pending";
            await unitOfWork.CreateAsync(slip, ct);
            gross += g;
            net += g - d;
        }
        run.TotalGross = gross;
        run.TotalNet = net;
        unitOfWork.Update(run);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { run.Id, run.Month, gross, net, staff = paid.Count },
            isNew ? $"{r.Month} payroll drafted for {paid.Count} staff" : $"{r.Month} payroll rebuilt");
    }

    public async Task<ApiResponse<object>> GetPayrollRunAsync(long userId, long id, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        var run = await Find<SchoolPayrollRun>(ctx, id, ct);
        if (run is null) return NotFound("Payroll");
        // Approvers who aren't payroll staff can see a run waiting for them.
        if (!ctx.Can(SchoolPermissions.Payroll) && !(run.Status == SchoolApprovalStatus.Pending && await CanActOnStepAsync(ctx, run, ct)))
            return Fail(StatusCodes.Status403Forbidden, "You don't have access to payroll", "PermissionDenied");
        var slips = await unitOfWork.Query<SchoolPayslip>().Where(x => x.RunId == run.Id && !x.IsDeleted).OrderBy(x => x.StaffName).ToListAsync(ct);
        return Ok(new
        {
            run.Id, run.Month, run.TotalGross, run.TotalNet, run.PaidAtUtc, run.PaymentNote, approval = ApprovalView(run),
            payslips = slips.Select(s => new { s.Id, s.StaffId, s.StaffName, s.Gross, s.Deductions, s.Net, s.Status, s.PaidAtUtc, s.Reference, lines = Read<object>(s.LinesJson) })
        });
    }

    /// <summary>
    /// Records that an approved payroll has been paid (by bank transfer from the school's own account).
    /// AutVent doesn't move salary money itself.
    /// </summary>
    public async Task<ApiResponse<object>> MarkPayrollPaidAsync(long userId, long id, MarkSchoolPayrollPaidRequest r, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.Payroll, ct);
        if (error is not null) return error;
        var run = await Find<SchoolPayrollRun>(ctx, id, ct);
        if (run is null) return NotFound("Payroll");
        if (run.Status != SchoolApprovalStatus.Approved) return Bad("Payroll has to be approved before it's paid");
        if (run.PaidAtUtc is not null) return Bad("This payroll is already marked paid");
        var now = DateTime.UtcNow;
        var slips = await unitOfWork.Query<SchoolPayslip>().Where(x => x.RunId == run.Id && !x.IsDeleted).ToListAsync(ct);
        foreach (var s in slips)
        {
            s.Status = "Paid";
            s.PaidAtUtc = now;
            s.Reference ??= $"PAY-{run.Month}-{s.StaffId}";
            Touch(s, ctx);
            unitOfWork.Update(s);
        }
        run.PaidAtUtc = now;
        run.PaymentNote = Clip(r.Note, 500);
        Touch(run, ctx);
        unitOfWork.Update(run);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { run.Id, paid = slips.Count }, $"{run.Month} payroll marked paid");
    }

    public async Task<ApiResponse<object>> MyPayslipsAsync(long userId, CancellationToken ct)
    {
        var (ctx, error) = await CtxAsync(userId, SchoolPermissions.View, ct);
        if (error is not null) return error;
        if (ctx.Staff is null) return Ok(Array.Empty<object>());
        var slips = await unitOfWork.Query<SchoolPayslip>()
            .Where(x => x.BusinessId == ctx.BusinessId && x.StaffId == ctx.Staff.Id && !x.IsDeleted)
            .Join(unitOfWork.Query<SchoolPayrollRun>().Where(r => r.Status == SchoolApprovalStatus.Approved && !r.IsDeleted),
                s => s.RunId, r => r.Id, (s, r) => new { s.Id, r.Month, s.Gross, s.Deductions, s.Net, s.Status, s.PaidAtUtc, s.Reference, s.LinesJson })
            .OrderByDescending(x => x.Month).ToListAsync(ct);
        return Ok(slips.Select(s => new { s.Id, s.Month, s.Gross, s.Deductions, s.Net, s.Status, s.PaidAtUtc, s.Reference, lines = Read<object>(s.LinesJson) }));
    }
}
