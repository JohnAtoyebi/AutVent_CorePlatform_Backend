using System.Security.Cryptography;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Common.Security;
using AutVent.CorePlatform.Api.Infrastructure.Payments;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.Edu;

// ---------------------------------------------------------------- earnings settings (PlatformSetting "edu-earnings")

public static class EduReferralStatus
{
    public const string Active = "Active";
    /// <summary>No one earns for now; codes still count sign-ups.</summary>
    public const string Paused = "Paused";
    /// <summary>The program is over. Balances already earned can still be withdrawn.</summary>
    public const string Ended = "Ended";
}

public static class EduReferralRewardType
{
    public const string Percent = "Percent";
    public const string Fixed = "Fixed";
}

public sealed class EduReferralRules
{
    public string Status { get; set; } = EduReferralStatus.Paused;
    public string RewardType { get; set; } = EduReferralRewardType.Percent;
    public decimal Percent { get; set; } = 10;
    public decimal FixedNaira { get; set; } = 200;
    /// <summary>False: only the referred person's first paid plan earns. True: every plan they pay for.</summary>
    public bool EveryPayment { get; set; }
    public DateTime? EndedAt { get; set; }
}

public sealed class EduCourseFeeRules
{
    /// <summary>Tutors may charge for their courses.</summary>
    public bool Enabled { get; set; }
    /// <summary>AutVent's share of each course fee; the tutor earns the rest.</summary>
    public decimal AutVentPercent { get; set; } = 20;
    public decimal MinPriceNaira { get; set; } = 500;
    public decimal MaxPriceNaira { get; set; } = 100_000;
}

public sealed class EduWithdrawalRules
{
    public decimal MinimumNaira { get; set; } = 1000;
    /// <summary>Most a person can take in one withdrawal; 0 means no limit.</summary>
    public decimal MaximumNaira { get; set; }
    /// <summary>Taken from every payout and kept by AutVent; 0 means none.</summary>
    public decimal FeeNaira { get; set; } = 100;
}

/// <summary>Set by AutVent's admin. Kept apart from <see cref="EduConfig"/> so saving one never resets the other.</summary>
public sealed class EduEarningsSettings
{
    public EduReferralRules Referrals { get; set; } = new();
    public EduCourseFeeRules CourseFees { get; set; } = new();
    public EduWithdrawalRules Withdrawals { get; set; } = new();
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

public sealed record SaveEduPayoutAccountRequest(string BankCode, string AccountNumber);
public sealed record RequestEduWithdrawalRequest(decimal? Amount);
public sealed record EduWithdrawalDecisionRequest(string? Reason);
public sealed record EduWithdrawalOtpRequest(string Otp);

public sealed partial class EduService
{
    public const string EarningsSettingsKey = "edu-earnings";
    public const string WithdrawalReferencePrefix = "avedu_wd_";
    private static readonly SemaphoreSlim WithdrawalLock = new(1, 1);

    public async Task<EduEarningsSettings> GetEarningsSettingsAsync(CancellationToken ct)
    {
        var row = await unitOfWork.Query<PlatformSetting>().AsNoTracking().FirstOrDefaultAsync(x => x.Key == EarningsSettingsKey && !x.IsDeleted, ct);
        var s = Read<EduEarningsSettings>(row?.ValueJson) ?? new EduEarningsSettings();
        // Settings saved before the payout fee existed can have a smallest withdrawal at or below it.
        var w = s.Withdrawals ??= new();
        if (w.FeeNaira > 0 && w.MinimumNaira <= w.FeeNaira) w.MinimumNaira = w.FeeNaira + 1;
        return s;
    }

    public async Task<EduEarningsSettings> SaveEarningsSettingsAsync(EduEarningsSettings s, string actor, CancellationToken ct)
    {
        var before = await GetEarningsSettingsAsync(ct);
        var r = s.Referrals ?? new();
        r.Status = r.Status is EduReferralStatus.Active or EduReferralStatus.Ended ? r.Status : EduReferralStatus.Paused;
        r.EndedAt = r.Status == EduReferralStatus.Ended ? before.Referrals.EndedAt ?? DateTime.UtcNow : null;
        r.RewardType = r.RewardType == EduReferralRewardType.Fixed ? EduReferralRewardType.Fixed : EduReferralRewardType.Percent;
        r.Percent = Math.Clamp(Math.Round(r.Percent, 2), 0, 100);
        r.FixedNaira = Math.Max(0, Math.Round(r.FixedNaira, 2));
        var c = s.CourseFees ?? new();
        c.AutVentPercent = Math.Clamp(Math.Round(c.AutVentPercent, 2), 0, 100);
        c.MinPriceNaira = Math.Max(100, Math.Round(c.MinPriceNaira, 2));
        c.MaxPriceNaira = Math.Max(c.MinPriceNaira, Math.Round(c.MaxPriceNaira, 2));
        var w = s.Withdrawals ?? new();
        w.MinimumNaira = Math.Max(0, Math.Round(w.MinimumNaira, 2));
        w.MaximumNaira = Math.Max(0, Math.Round(w.MaximumNaira, 2));
        if (w.MaximumNaira > 0 && w.MaximumNaira < w.MinimumNaira) w.MaximumNaira = w.MinimumNaira;
        w.FeeNaira = Math.Max(0, Math.Round(w.FeeNaira, 2));
        // A withdrawal must always leave something to send after the fee.
        if (w.FeeNaira > 0 && w.MinimumNaira <= w.FeeNaira) w.MinimumNaira = w.FeeNaira + 1;
        var saved = new EduEarningsSettings { Referrals = r, CourseFees = c, Withdrawals = w, UpdatedAt = DateTime.UtcNow, UpdatedBy = actor };

        var row = await unitOfWork.Query<PlatformSetting>().FirstOrDefaultAsync(x => x.Key == EarningsSettingsKey, ct);
        if (row is null)
        {
            await unitOfWork.CreateAsync(new PlatformSetting
            {
                Key = EarningsSettingsKey, ValueJson = Write(saved), IsActive = true, CreatedBy = actor, DateCreated = DateTime.UtcNow
            }, ct);
        }
        else
        {
            row.ValueJson = Write(saved);
            row.IsDeleted = false;
            row.DateUpdated = DateTime.UtcNow;
            row.UpdatedBy = actor;
            unitOfWork.Update(row);
        }
        await unitOfWork.SaveChangesAsync(ct);
        return saved;
    }

    /// <summary>e.g. "10% of their first paid plan" or "NGN 200 each time they pay for a plan".</summary>
    internal static string RewardText(EduReferralRules s) => (s.RewardType, s.EveryPayment) switch
    {
        (EduReferralRewardType.Fixed, true) => $"NGN {s.FixedNaira:N0} each time they pay for a plan",
        (EduReferralRewardType.Fixed, false) => $"NGN {s.FixedNaira:N0} when they first pay for a plan",
        (_, true) => $"{s.Percent:0.##}% of every plan they pay for",
        _ => $"{s.Percent:0.##}% of their first paid plan",
    };

    /// <summary>The Friday a withdrawal is due: today if it's Friday in Lagos, else the next one.</summary>
    internal static DateTime NextPayoutDate(DateTime nowUtc)
    {
        var lagos = (nowUtc + Wat).Date;
        return lagos.AddDays(((int)DayOfWeek.Friday - (int)lagos.DayOfWeek + 7) % 7);
    }

    // ---------------------------------------------------------------- earning

    /// <summary>
    /// Called once a payment is confirmed, in the same save. A plan payment can earn the payer's referrer;
    /// a course payment earns the course's tutor (less AutVent's share). The unique (Source, PaymentId) index stops doubles.
    /// </summary>
    private async Task RecordEarningsAsync(EduPayment payment, EduCourse? course, CancellationToken ct)
    {
        if (payment.IsGrant || payment.Amount <= 0) return;
        var settings = await GetEarningsSettingsAsync(ct);
        if (course is not null) await RecordCourseFeeAsync(payment, course, settings.CourseFees, ct);
        else await RecordReferralAsync(payment, settings.Referrals, ct);
    }

    private async Task RecordCourseFeeAsync(EduPayment payment, EduCourse course, EduCourseFeeRules rules, CancellationToken ct)
    {
        if (await unitOfWork.Query<EduEarning>().AnyAsync(x => x.Source == EduEarningSource.CourseFee && x.PaymentId == payment.Id, ct)) return;
        var cut = Math.Round(payment.Amount * rules.AutVentPercent / 100m, 2, MidpointRounding.AwayFromZero);
        var amount = payment.Amount - cut;
        if (amount <= 0) return;
        await unitOfWork.CreateAsync(new EduEarning
        {
            UserId = course.TutorUserId, Source = EduEarningSource.CourseFee, SourceUserId = payment.UserId, PaymentId = payment.Id,
            CourseId = course.Id, GrossAmount = payment.Amount, Amount = amount,
            Basis = $"NGN {payment.Amount:N0} less AutVent's {rules.AutVentPercent:0.##}%",
            IsActive = true, CreatedBy = "edu-course-fee", DateCreated = DateTime.UtcNow,
        }, ct);
        logger.LogInformation("Edu course fee: tutor {Tutor} earned {Amount} from payment {Reference}.", course.TutorUserId, amount, payment.Reference);
    }

    private async Task RecordReferralAsync(EduPayment payment, EduReferralRules rules, CancellationToken ct)
    {
        if (rules.Status != EduReferralStatus.Active) return;
        // Whoever paid: a parent paying for their child earns their own referrer the reward.
        var payer = payment.PaidByUserId ?? payment.UserId;
        var referral = await unitOfWork.Query<ReferralRecord>().AsNoTracking()
            .Where(x => x.ReferredUserId == payer && !x.IsDeleted)
            .OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (referral is null || referral.ReferrerId == payer) return;
        // An organisation's owner earns only if AutVent turned it on for that organisation.
        if (await ApprovedOrganisationOfAsync(referral.ReferrerId, ct) is { ReferralEarnings: false }) return;

        var earnings = unitOfWork.Query<EduEarning>().Where(x => x.Source == EduEarningSource.Referral && x.SourceUserId == payer && !x.IsDeleted);
        if (await earnings.AnyAsync(x => x.PaymentId == payment.Id, ct)) return;
        if (!rules.EveryPayment && await earnings.AnyAsync(ct)) return;

        decimal amount;
        string basis;
        if (rules.RewardType == EduReferralRewardType.Fixed)
        {
            amount = Math.Min(rules.FixedNaira, payment.Amount);
            basis = $"NGN {rules.FixedNaira:N0} per paid plan";
        }
        else
        {
            amount = Math.Round(payment.Amount * rules.Percent / 100m, 2, MidpointRounding.AwayFromZero);
            basis = $"{rules.Percent:0.##}% of NGN {payment.Amount:N0}";
        }
        if (amount <= 0) return;

        await unitOfWork.CreateAsync(new EduEarning
        {
            UserId = referral.ReferrerId, Source = EduEarningSource.Referral, SourceUserId = payer, PaymentId = payment.Id,
            GrossAmount = payment.Amount, Amount = amount, Basis = basis,
            IsActive = true, CreatedBy = "edu-referral", DateCreated = DateTime.UtcNow,
        }, ct);
        logger.LogInformation("Edu referral: user {Referrer} earned {Amount} from payment {Reference}.", referral.ReferrerId, amount, payment.Reference);
    }

    /// <summary>The organisation this person runs, once AutVent has approved it (suspended ones too); null for everyone else.</summary>
    private Task<EduOrganisation?> ApprovedOrganisationOfAsync(long userId, CancellationToken ct) =>
        Organisations.AsNoTracking().FirstOrDefaultAsync(x => x.OwnerUserId == userId && x.ApprovedAtUtc != null, ct);

    /// <summary>Earned minus withdrawn (including withdrawals still waiting or on their way).</summary>
    private async Task<(decimal Earned, decimal Withdrawn, decimal Available)> BalanceAsync(long userId, CancellationToken ct)
    {
        var earned = await unitOfWork.Query<EduEarning>().Where(x => x.UserId == userId && !x.IsDeleted).SumAsync(x => (decimal?)x.Amount, ct) ?? 0;
        var withdrawn = await unitOfWork.Query<EduWithdrawal>().Where(x => x.UserId == userId && !x.IsDeleted && EduWithdrawalStatus.Counted.Contains(x.Status))
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0;
        return (earned, withdrawn, earned - withdrawn);
    }

    // ---------------------------------------------------------------- the earner's page

    /// <summary>Accounts without a code (from before codes existed) generate one from their Earnings page.</summary>
    public async Task<ApiResponse<object>> GenerateReferralCodeAsync(long userId, CancellationToken ct)
    {
        var (ctx, error) = await OpenAsync(userId, ct);
        if (error is not null) return error;
        var had = !string.IsNullOrWhiteSpace(ctx!.User.ReferralCode);
        var code = await EnsureReferralCodeAsync(ctx.User, ct);
        return Ok(new { code }, had ? "You already have a referral code." : "Your referral code is ready. Share it to start earning.");
    }

    private async Task<string> EnsureReferralCodeAsync(User user, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(user.ReferralCode)) return user.ReferralCode;
        string code;
        do code = ReferralCodeGenerator.Generate();
        while (await unitOfWork.Query<User>().AnyAsync(x => x.ReferralCode == code, ct));
        user.ReferralCode = code;
        user.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(user);
        await unitOfWork.SaveChangesAsync(ct);
        return code;
    }

    /// <summary>
    /// Which of these people have paid for something on Edu (a plan or a course, not an AutVent grant). Someone counts
    /// whether they paid for themselves or, as a parent, for a child. This is "paid", whatever reward it earned.
    /// </summary>
    internal async Task<HashSet<long>> PaidUsersAsync(IReadOnlyCollection<long> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0) return [];
        var payers = await unitOfWork.Query<EduPayment>().AsNoTracking()
            .Where(x => !x.IsDeleted && x.Status == "Paid" && !x.IsGrant)
            .Select(x => x.PaidByUserId ?? x.UserId)
            .Where(id => userIds.Contains(id))
            .Distinct().ToListAsync(ct);
        return [.. payers];
    }

    public async Task<ApiResponse<object>> MyEarningsAsync(long userId, CancellationToken ct)
    {
        var (ctx, error) = await OpenAsync(userId, ct);
        if (error is not null) return error;
        var code = string.IsNullOrWhiteSpace(ctx!.User.ReferralCode) ? null : ctx.User.ReferralCode;
        var settings = await GetEarningsSettingsAsync(ct);

        var referred = await (
            from r in unitOfWork.Query<ReferralRecord>().AsNoTracking()
            join u in unitOfWork.Query<User>().AsNoTracking() on r.ReferredUserId equals u.Id
            where r.ReferrerId == userId && !r.IsDeleted
            orderby r.Id descending
            select new { u.Id, u.FullName, Joined = r.DateCreated }).Take(1000).ToListAsync(ct);
        var ids = referred.Select(x => x.Id).ToList();
        var profiles = await unitOfWork.Query<EduProfile>().AsNoTracking().Where(x => ids.Contains(x.UserId) && !x.IsDeleted)
            .Select(x => new { x.UserId, x.IsStudent, x.IsParent }).ToListAsync(ct);
        var tutors = await unitOfWork.Query<EduTutor>().AsNoTracking().Where(x => ids.Contains(x.UserId) && !x.IsDeleted)
            .Select(x => x.UserId).ToListAsync(ct);
        var earnings = await unitOfWork.Query<EduEarning>().AsNoTracking().Where(x => x.UserId == userId && !x.IsDeleted)
            .Select(x => new { x.Source, x.SourceUserId, x.CourseId, x.GrossAmount, x.Amount, x.Basis, x.DateCreated }).ToListAsync(ct);
        var referralBy = earnings.Where(x => x.Source == EduEarningSource.Referral).GroupBy(x => x.SourceUserId).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var paidIds = await PaidUsersAsync(ids, ct);

        string Role(long id)
        {
            var roles = new List<string>();
            var p = profiles.FirstOrDefault(x => x.UserId == id);
            if (p?.IsStudent == true) roles.Add("Student");
            if (p?.IsParent == true) roles.Add("Parent");
            if (tutors.Contains(id)) roles.Add("Tutor");
            return roles.Count == 0 ? "Signed up" : string.Join(", ", roles);
        }

        // Course sales, newest first, for tutors.
        var sales = earnings.Where(x => x.Source == EduEarningSource.CourseFee).OrderByDescending(x => x.DateCreated).Take(1000).ToList();
        var courseIds = sales.Select(x => x.CourseId ?? 0).Distinct().ToList();
        var buyerIds = sales.Select(x => x.SourceUserId).Distinct().ToList();
        var courseTitles = await unitOfWork.Query<EduCourse>().AsNoTracking().Where(x => courseIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Title, ct);
        var buyers = await unitOfWork.Query<User>().AsNoTracking().Where(x => buyerIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);

        var withdrawals = await unitOfWork.Query<EduWithdrawal>().AsNoTracking().Where(x => x.UserId == userId && !x.IsDeleted)
            .OrderByDescending(x => x.Id).Take(30).ToListAsync(ct);
        var account = await unitOfWork.Query<EduPayoutAccount>().AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        var (earned, _, available) = await BalanceAsync(userId, ct);
        var w = settings.Withdrawals;
        var organisation = await ApprovedOrganisationOfAsync(userId, ct);

        return Ok(new
        {
            code,
            // For someone running an organisation: whether AutVent lets it earn from referrals.
            organisation = organisation is null ? null : new { organisation.Id, organisation.Name, earns = organisation.ReferralEarnings },
            referrals = new
            {
                settings.Referrals.Status,
                reward = RewardText(settings.Referrals),
                settings.Referrals.EndedAt,
            },
            courseFees = new { settings.CourseFees.Enabled, settings.CourseFees.AutVentPercent },
            withdrawals = new
            {
                minimum = w.MinimumNaira,
                maximum = w.MaximumNaira,
                fee = w.FeeNaira,
                nextDate = NextPayoutDate(DateTime.UtcNow).ToString("yyyy-MM-dd"),
            },
            totals = new
            {
                referred = referred.Count,
                paying = paidIds.Count,
                earned,
                fromReferrals = earnings.Where(x => x.Source == EduEarningSource.Referral).Sum(x => x.Amount),
                fromCourses = earnings.Where(x => x.Source == EduEarningSource.CourseFee).Sum(x => x.Amount),
                available,
                onTheWay = withdrawals.Where(x => EduWithdrawalStatus.Open.Contains(x.Status)).Sum(x => x.Amount),
                paidOut = withdrawals.Where(x => x.Status == EduWithdrawalStatus.Paid).Sum(x => x.Amount),
            },
            people = referred.Select(x => new { name = x.FullName, role = Role(x.Id), joined = x.Joined, paid = paidIds.Contains(x.Id), earned = referralBy.GetValueOrDefault(x.Id) }),
            sales = sales.Select(x => new
            {
                course = courseTitles.GetValueOrDefault(x.CourseId ?? 0) ?? "Course",
                student = buyers.GetValueOrDefault(x.SourceUserId) ?? "Student",
                paid = x.GrossAmount,
                earned = x.Amount,
                when = x.DateCreated,
            }),
            withdrawalsList = withdrawals.Select(x => new
            {
                x.Id, dueDate = x.DueDate.ToString("yyyy-MM-dd"), x.Amount, x.Fee, x.Status, x.BankName, account = Mask(x.AccountNumber), x.PaidAtUtc,
                failureReason = EarnerReason(x),
            }),
            account = account is null ? null : new { account.BankCode, account.BankName, accountNumber = Mask(account.AccountNumber), account.AccountName },
        });
    }

    public async Task<ApiResponse<object>> PayoutBanksAsync(long userId, CancellationToken ct)
    {
        var (_, error) = await OpenAsync(userId, ct);
        if (error is not null) return error;
        if (!paystack.IsConfigured) return Fail(StatusCodes.Status503ServiceUnavailable, "Bank payouts aren't available right now", "PaystackOff");
        try
        {
            var banks = await paystack.ListBanksAsync(ct);
            // Paystack lists some codes more than once (e.g. a bank and its old name); one entry per code.
            return Ok(new { banks = banks.DistinctBy(b => b.Code).Select(b => new { b.Code, b.Name }) });
        }
        catch (Exception ex) when (ex is PaystackApiException or HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Couldn't load the bank list for Edu payouts.");
            return Fail(StatusCodes.Status503ServiceUnavailable, "Couldn't load the list of banks. Try again shortly.", "BanksUnavailable");
        }
    }

    /// <summary>Saves where withdrawals are paid, after Paystack confirms the account name.</summary>
    public async Task<ApiResponse<object>> SavePayoutAccountAsync(long userId, SaveEduPayoutAccountRequest r, CancellationToken ct)
    {
        var (_, error) = await OpenAsync(userId, ct);
        if (error is not null) return error;
        var bankCode = (r.BankCode ?? string.Empty).Trim();
        var number = (r.AccountNumber ?? string.Empty).Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(number, "^[0-9]{10}$"))
            return Fail(StatusCodes.Status400BadRequest, "Enter your 10-digit account number", "AccountNumber");
        if (bankCode.Length is 0 or > 20) return Fail(StatusCodes.Status400BadRequest, "Choose your bank", "BankCode");
        if (!paystack.IsConfigured) return Fail(StatusCodes.Status503ServiceUnavailable, "Bank payouts aren't available right now", "PaystackOff");

        string bankName, accountName;
        try
        {
            var bank = (await paystack.ListBanksAsync(ct)).FirstOrDefault(b => b.Code == bankCode);
            if (bank is null) return Fail(StatusCodes.Status400BadRequest, "Choose your bank from the list", "BankCode");
            bankName = bank.Name;
            accountName = await paystack.ResolveAccountNameAsync(number, bankCode, ct);
        }
        catch (PaystackApiException ex)
        {
            return Fail(StatusCodes.Status400BadRequest, $"We couldn't confirm that account: {ex.Message}", "AccountNotResolved");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Couldn't resolve an Edu payout account.");
            return Fail(StatusCodes.Status503ServiceUnavailable, "Couldn't reach the bank check. Try again shortly.", "Unavailable");
        }

        var account = await unitOfWork.Query<EduPayoutAccount>().FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (account is null)
        {
            account = new EduPayoutAccount { UserId = userId, IsActive = true, CreatedBy = userId.ToString(), DateCreated = DateTime.UtcNow };
            await unitOfWork.CreateAsync(account, ct);
        }
        else unitOfWork.Update(account);
        if (account.BankCode != bankCode || account.AccountNumber != number) account.RecipientCode = null;
        account.BankCode = bankCode;
        account.BankName = bankName;
        account.AccountNumber = number;
        account.AccountName = accountName;
        account.IsDeleted = false;
        account.DateUpdated = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { account.BankCode, account.BankName, accountNumber = Mask(number), account.AccountName }, $"Withdrawals will go to {accountName}.");
    }

    // ---------------------------------------------------------------- withdrawals

    /// <summary>
    /// The earner asks for some or all of their balance, within AutVent's minimum and maximum. It waits for
    /// AutVent's admin, who authorises withdrawals on Fridays; nothing is sent until then. One open request at a time.
    /// </summary>
    public async Task<ApiResponse<object>> RequestWithdrawalAsync(long userId, RequestEduWithdrawalRequest r, CancellationToken ct)
    {
        var (_, error) = await OpenAsync(userId, ct);
        if (error is not null) return error;
        var rules = (await GetEarningsSettingsAsync(ct)).Withdrawals;
        var account = await unitOfWork.Query<EduPayoutAccount>().AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        if (account is null) return Fail(StatusCodes.Status400BadRequest, "Add the bank account we should pay first.", "NoBankAccount");

        await WithdrawalLock.WaitAsync(ct);
        try
        {
            if (await unitOfWork.Query<EduWithdrawal>().AnyAsync(x => x.UserId == userId && !x.IsDeleted && EduWithdrawalStatus.Open.Contains(x.Status), ct))
                return Fail(StatusCodes.Status409Conflict, "You already have a withdrawal waiting. You can ask again once it's paid.", "AlreadyRequested");

            var (_, _, available) = await BalanceAsync(userId, ct);
            if (available <= 0) return Fail(StatusCodes.Status400BadRequest, "There's nothing to withdraw yet.", "NothingToWithdraw");
            var most = rules.MaximumNaira > 0 ? Math.Min(available, rules.MaximumNaira) : available;
            var amount = Math.Round(r.Amount ?? most, 2);
            if (amount < rules.MinimumNaira)
                return Fail(StatusCodes.Status400BadRequest, $"You can withdraw from NGN {rules.MinimumNaira:N0}.", "BelowMinimum");
            if (amount > available)
                return Fail(StatusCodes.Status400BadRequest, $"You have NGN {available:N2} available.", "AboveBalance");
            if (rules.MaximumNaira > 0 && amount > rules.MaximumNaira)
                return Fail(StatusCodes.Status400BadRequest, $"You can withdraw up to NGN {rules.MaximumNaira:N0} at a time.", "AboveMaximum");
            var fee = rules.FeeNaira;
            if (amount <= fee)
                return Fail(StatusCodes.Status400BadRequest, $"A withdrawal must be more than the NGN {fee:N0} payout fee.", "BelowFee");

            var w = new EduWithdrawal
            {
                UserId = userId, DueDate = NextPayoutDate(DateTime.UtcNow), Amount = amount, Fee = fee, Status = EduWithdrawalStatus.PendingApproval,
                Reference = NewWithdrawalReference(), BankCode = account.BankCode, BankName = account.BankName,
                AccountNumber = account.AccountNumber, AccountName = account.AccountName,
                IsActive = true, CreatedBy = userId.ToString(), DateCreated = DateTime.UtcNow,
            };
            await unitOfWork.CreateAsync(w, ct);
            await unitOfWork.SaveChangesAsync(ct);
            logger.LogInformation("Edu: user {UserId} asked to withdraw {Amount} ({Reference}).", userId, amount, w.Reference);
            return Ok(WithdrawalView(w), fee > 0
                ? $"Requested. AutVent will check it and pay NGN {amount - fee:N0} (NGN {amount:N0} less the NGN {fee:N0} payout fee) to {account.AccountName} on Friday."
                : $"Requested. AutVent will check it and pay NGN {amount:N0} to {account.AccountName} on Friday.");
        }
        finally { WithdrawalLock.Release(); }
    }

    /// <summary>The admin authorised it: send it by Paystack transfer.</summary>
    internal async Task<ApiResponse<object>> SendWithdrawalAsync(long id, string actor, CancellationToken ct)
    {
        if (!paystack.IsConfigured) return Fail(StatusCodes.Status503ServiceUnavailable, "Paystack isn't set up, so nothing can be sent.", "PaystackOff");
        EduWithdrawal? w;
        await WithdrawalLock.WaitAsync(ct);
        try
        {
            w = await unitOfWork.Query<EduWithdrawal>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
            if (w is null) return NotFound("Withdrawal");
            if (w.Status != EduWithdrawalStatus.PendingApproval)
                return Fail(StatusCodes.Status409Conflict, $"This withdrawal is already {w.Status}.", "NotPending");
            // Marked before calling Paystack, so a second click or a crash can't send it twice.
            w.Status = EduWithdrawalStatus.Processing;
            w.DecidedBy = actor;
            w.DecidedAtUtc = DateTime.UtcNow;
            w.DateUpdated = DateTime.UtcNow;
            await unitOfWork.SaveChangesAsync(ct);
        }
        finally { WithdrawalLock.Release(); }

        try
        {
            var account = await unitOfWork.Query<EduPayoutAccount>().FirstOrDefaultAsync(x => x.UserId == w.UserId && !x.IsDeleted, ct);
            var sameAccount = account is not null && account.BankCode == w.BankCode && account.AccountNumber == w.AccountNumber;
            var recipient = sameAccount ? account!.RecipientCode : null;
            if (string.IsNullOrEmpty(recipient))
            {
                recipient = await paystack.CreateTransferRecipientAsync(w.AccountName, w.AccountNumber, w.BankCode, ct);
                if (sameAccount) { account!.RecipientCode = recipient; unitOfWork.Update(account); }
            }
            var transfer = await paystack.InitiateTransferAsync(ToMinor(w.Amount - w.Fee), recipient, w.Reference, "AutVent Edu earnings", ct);
            w.TransferCode = transfer.TransferCode;
            ApplyTransfer(w, transfer);
        }
        catch (PaystackApiException ex)
        {
            // Paystack said no, so no money moved; it no longer counts against the balance.
            w.Status = EduWithdrawalStatus.Failed;
            w.FailureReason = $"Paystack didn't send it: {ex.Message}";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Unknown whether Paystack got it: leave Processing for Refresh or the webhook to settle.
            logger.LogWarning(ex, "Edu withdrawal {Reference}: no answer from Paystack.", w.Reference);
            w.FailureReason = "No answer from Paystack yet. Use Refresh to check.";
        }
        w.DateUpdated = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(ct);
        if (w.Status == EduWithdrawalStatus.Failed)
            return Fail(StatusCodes.Status502BadGateway, $"{w.FailureReason} The amount is back in their balance; they can request it again.", "TransferFailed");
        return Ok(WithdrawalView(w), WithdrawalMessage(w));
    }

    internal async Task<ApiResponse<object>> RejectWithdrawalAsync(long id, string? reason, string actor, CancellationToken ct)
    {
        await WithdrawalLock.WaitAsync(ct);
        try
        {
            var w = await unitOfWork.Query<EduWithdrawal>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
            if (w is null) return NotFound("Withdrawal");
            if (w.Status != EduWithdrawalStatus.PendingApproval)
                return Fail(StatusCodes.Status409Conflict, $"This withdrawal is already {w.Status}.", "NotPending");
            var note = (reason ?? string.Empty).Trim();
            w.Status = EduWithdrawalStatus.Rejected;
            w.FailureReason = note.Length == 0 ? "Not approved by AutVent." : note[..Math.Min(note.Length, 400)];
            w.DecidedBy = actor;
            w.DecidedAtUtc = DateTime.UtcNow;
            w.DateUpdated = DateTime.UtcNow;
            await unitOfWork.SaveChangesAsync(ct);
            return Ok(WithdrawalView(w), "Rejected. The amount is back in their balance.");
        }
        finally { WithdrawalLock.Release(); }
    }

    internal async Task<ApiResponse<object>> FinalizeWithdrawalAsync(long id, string otp, CancellationToken ct)
    {
        var w = await unitOfWork.Query<EduWithdrawal>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
        if (w is null) return NotFound("Withdrawal");
        if (w.Status != EduWithdrawalStatus.AwaitingOtp || w.TransferCode is null)
            return Fail(StatusCodes.Status409Conflict, "This withdrawal isn't waiting for an OTP.", "NotAwaitingOtp");
        try
        {
            ApplyTransfer(w, await paystack.FinalizeTransferAsync(w.TransferCode, (otp ?? string.Empty).Trim(), ct));
        }
        catch (PaystackApiException ex)
        {
            return Fail(StatusCodes.Status400BadRequest, $"Paystack didn't accept that OTP: {ex.Message}", "OtpRejected");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Edu withdrawal {Reference}: OTP not confirmed.", w.Reference);
            return Fail(StatusCodes.Status503ServiceUnavailable, "Couldn't reach Paystack. Try again.", "Unavailable");
        }
        w.DateUpdated = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(WithdrawalView(w), WithdrawalMessage(w));
    }

    /// <summary>Asks Paystack where a sent withdrawal is. From the admin's Refresh and the transfer webhook.</summary>
    public async Task<ApiResponse<object>> RefreshWithdrawalAsync(string reference, CancellationToken ct)
    {
        var w = await unitOfWork.Query<EduWithdrawal>().FirstOrDefaultAsync(x => x.Reference == reference && !x.IsDeleted, ct);
        if (w is null) return NotFound("Withdrawal");
        if (w.Status is EduWithdrawalStatus.PendingApproval or EduWithdrawalStatus.Rejected) return Ok(WithdrawalView(w));
        try
        {
            var transfer = await paystack.VerifyTransferAsync(w.Reference, ct);
            if (transfer is not null)
            {
                w.TransferCode ??= transfer.TransferCode;
                ApplyTransfer(w, transfer);
                w.DateUpdated = DateTime.UtcNow;
                await unitOfWork.SaveChangesAsync(ct);
            }
        }
        catch (Exception ex) when (ex is PaystackApiException or HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Couldn't check Edu withdrawal {Reference}.", reference);
            return Fail(StatusCodes.Status503ServiceUnavailable, "Couldn't reach Paystack. Try again.", "Unavailable");
        }
        return Ok(WithdrawalView(w), WithdrawalMessage(w));
    }

    private static void ApplyTransfer(EduWithdrawal w, PaystackTransfer transfer)
    {
        switch (transfer.Status)
        {
            case "success":
                w.Status = EduWithdrawalStatus.Paid;
                w.FailureReason = null;
                w.PaidAtUtc ??= DateTime.UtcNow;
                break;
            case "otp":
                w.Status = EduWithdrawalStatus.AwaitingOtp;
                break;
            case "failed" or "abandoned" or "rejected" or "blocked":
                w.Status = EduWithdrawalStatus.Failed;
                w.FailureReason = transfer.Reason ?? $"Paystack marked the transfer {transfer.Status}.";
                break;
            case "reversed":
                w.Status = EduWithdrawalStatus.Reversed;
                w.FailureReason = transfer.Reason ?? "The receiving bank sent the money back.";
                break;
            default:
                if (w.Status != EduWithdrawalStatus.Paid) w.Status = EduWithdrawalStatus.Processing;
                break;
        }
    }

    internal static object WithdrawalView(EduWithdrawal w) => new
    {
        w.Id, dueDate = w.DueDate.ToString("yyyy-MM-dd"), w.UserId, w.Amount, w.Fee, w.Status, w.Reference, w.BankName,
        w.AccountNumber, w.AccountName, w.FailureReason, w.DecidedBy, w.DecidedAtUtc, w.PaidAtUtc,
    };

    private static string WithdrawalMessage(EduWithdrawal w) => w.Status switch
    {
        EduWithdrawalStatus.Paid => "Sent.",
        EduWithdrawalStatus.AwaitingOtp => "Paystack wants the OTP it sent you to finish this transfer.",
        EduWithdrawalStatus.Processing => "Sent to Paystack. It will show Paid once the bank confirms.",
        _ => w.FailureReason ?? w.Status,
    };

    /// <summary>
    /// What the earner is told about a withdrawal. Paystack's own wording (e.g. AutVent's balance being low) is for
    /// AutVent's admin only; the earner sees a plain line. A reason the admin wrote when rejecting is meant for them.
    /// </summary>
    internal static string? EarnerReason(EduWithdrawal w) => w.Status switch
    {
        EduWithdrawalStatus.Rejected => AutVent.CorePlatform.Api.Common.CustomerText.WithoutProvider(w.FailureReason),
        EduWithdrawalStatus.Failed => "This payout couldn't be completed. The full amount is back in your balance, and you can request it again.",
        EduWithdrawalStatus.Reversed => "Your bank sent this payout back. The full amount is back in your balance. Check your bank details, then request it again.",
        _ => null,
    };

    /// <summary>Paystack wants 16–50 lowercase letters, digits, '-' or '_'.</summary>
    private static string NewWithdrawalReference() =>
        $"{WithdrawalReferencePrefix}{DateTime.UtcNow:yyyyMMddHHmmss}_{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}";

    internal static string Mask(string accountNumber) =>
        accountNumber.Length <= 4 ? accountNumber : $"••••{accountNumber[^4..]}";
}
