using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static AutVent.CorePlatform.Api.Services.Edu.EduService;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// AutVent's control of Edu earnings: the referral reward (or ending the program), the course-fee share,
/// withdrawal limits, who's earning, and authorising withdrawals.
/// </summary>
public sealed partial class AdminEduService
{
    public async Task<ApiResponse<object>> EarningsAsync(CancellationToken ct) => await EarningsAsync(null, 1, 0, ct);

    /// <summary>Settings, totals, and a page of earners (searched by name, email or code).</summary>
    public async Task<ApiResponse<object>> EarningsAsync(string? search, int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Paging(page, pageSize);
        var settings = await edu.GetEarningsSettingsAsync(ct);
        var perUser = await unitOfWork.Query<EduEarning>().AsNoTracking().Where(x => !x.IsDeleted)
            .GroupBy(x => x.UserId).Select(g => new
            {
                UserId = g.Key,
                Earned = g.Sum(x => x.Amount),
                FromReferrals = g.Where(x => x.Source == EduEarningSource.Referral).Sum(x => x.Amount),
                FromCourses = g.Where(x => x.Source == EduEarningSource.CourseFee).Sum(x => x.Amount),
            }).ToListAsync(ct);
        var perUserOut = await unitOfWork.Query<EduWithdrawal>().AsNoTracking().Where(x => !x.IsDeleted)
            .GroupBy(x => x.UserId).Select(g => new
            {
                UserId = g.Key,
                Waiting = g.Where(x => EduWithdrawalStatus.Open.Contains(x.Status)).Sum(x => x.Amount),
                Paid = g.Where(x => x.Status == EduWithdrawalStatus.Paid).Sum(x => x.Amount),
            }).ToDictionaryAsync(x => x.UserId, ct);

        // Earners on Edu: anyone who has earned, or who is on Edu and has referred someone. The count is everyone
        // who signed up with their code, as the person sees on their own page (paid or not, set up on Edu or not).
        var eduUserIds = unitOfWork.Query<EduProfile>().Where(x => !x.IsDeleted).Select(x => x.UserId)
            .Union(unitOfWork.Query<EduTutor>().Where(x => !x.IsDeleted).Select(x => x.UserId));
        var referredCounts = await unitOfWork.Query<ReferralRecord>().AsNoTracking()
            .Where(x => !x.IsDeleted && eduUserIds.Contains(x.ReferrerId))
            .GroupBy(x => x.ReferrerId).Select(g => new { UserId = g.Key, N = g.Count() }).ToDictionaryAsync(x => x.UserId, x => x.N, ct);
        // How many of each earner's referrals have paid for something, rewarded or not (paused program, first payment only).
        var payerIds = unitOfWork.Query<EduPayment>().Where(x => !x.IsDeleted && x.Status == "Paid" && !x.IsGrant).Select(x => x.PaidByUserId ?? x.UserId);
        var payingCounts = await unitOfWork.Query<ReferralRecord>().AsNoTracking()
            .Where(x => !x.IsDeleted && eduUserIds.Contains(x.ReferrerId) && payerIds.Contains(x.ReferredUserId))
            .GroupBy(x => x.ReferrerId).Select(g => new { UserId = g.Key, N = g.Select(x => x.ReferredUserId).Distinct().Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.N, ct);

        var ids = perUser.Select(x => x.UserId).Union(referredCounts.Keys).ToList();
        var users = await unitOfWork.Query<User>().AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.FullName, x.EmailAddress, x.ReferralCode }).ToDictionaryAsync(x => x.Id, ct);
        var withAccount = await unitOfWork.Query<EduPayoutAccount>().AsNoTracking().Where(x => ids.Contains(x.UserId) && !x.IsDeleted)
            .Select(x => x.UserId).ToListAsync(ct);
        var tutors = await unitOfWork.Query<EduTutor>().AsNoTracking().Where(x => ids.Contains(x.UserId) && !x.IsDeleted).Select(x => x.UserId).ToListAsync(ct);

        var earners = ids.Select(id =>
        {
            var e = perUser.FirstOrDefault(x => x.UserId == id);
            var o = perUserOut.GetValueOrDefault(id);
            users.TryGetValue(id, out var u);
            var earned = e?.Earned ?? 0;
            var withdrawn = (o?.Waiting ?? 0) + (o?.Paid ?? 0);
            return new
            {
                userId = id,
                name = u?.FullName ?? "Unknown",
                email = u?.EmailAddress,
                code = u?.ReferralCode,
                isTutor = tutors.Contains(id),
                referred = referredCounts.GetValueOrDefault(id),
                paying = payingCounts.GetValueOrDefault(id),
                fromReferrals = e?.FromReferrals ?? 0,
                fromCourses = e?.FromCourses ?? 0,
                earned,
                available = earned - withdrawn,
                waiting = o?.Waiting ?? 0,
                paidOut = o?.Paid ?? 0,
                hasBankAccount = withAccount.Contains(id),
            };
        }).OrderByDescending(x => x.earned).ThenByDescending(x => x.referred).ToList();
        var term = (search ?? string.Empty).Trim();
        var shown = term.Length == 0 ? earners
            : earners.Where(x => $"{x.name} {x.email} {x.code}".Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();

        var pending = unitOfWork.Query<EduWithdrawal>().Where(x => !x.IsDeleted && x.Status == EduWithdrawalStatus.PendingApproval);
        return Ok(new
        {
            settings,
            reward = RewardText(settings.Referrals),
            nextPayoutDate = NextPayoutDate(DateTime.UtcNow).ToString("yyyy-MM-dd"),
            stats = new
            {
                earners = earners.Count,
                referred = referredCounts.Values.Sum(),
                fromReferrals = perUser.Sum(x => x.FromReferrals),
                fromCourses = perUser.Sum(x => x.FromCourses),
                owed = earners.Sum(x => x.available + x.waiting),
                paidOut = earners.Sum(x => x.paidOut),
                awaitingApproval = await pending.CountAsync(ct),
                awaitingApprovalAmount = await pending.SumAsync(x => (decimal?)x.Amount, ct) ?? 0,
            },
            earners = shown.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
            total = shown.Count, page, pageSize,
        });
    }

    public async Task<ApiResponse<object>> SaveEarningsSettingsAsync(long adminId, EduEarningsSettings settings, CancellationToken ct)
    {
        var admin = await AdminAsync(adminId, ct);
        var saved = await edu.SaveEarningsSettingsAsync(settings, admin.FullName, ct);
        return Ok(new { settings = saved, reward = RewardText(saved.Referrals) }, "Earnings settings saved");
    }

    public async Task<ApiResponse<object>> WithdrawalsAsync(string? status, CancellationToken ct) => await WithdrawalsAsync(status, 1, 0, ct);

    /// <summary>A page of withdrawals. status "Open" means everything still waiting on the admin or Paystack.</summary>
    public async Task<ApiResponse<object>> WithdrawalsAsync(string? status, int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Paging(page, pageSize);
        var q = unitOfWork.Query<EduWithdrawal>().AsNoTracking().Where(x => !x.IsDeleted);
        if (status == "Open") q = q.Where(x => EduWithdrawalStatus.Open.Contains(x.Status));
        else if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var total = await q.CountAsync(ct);
        var openCount = await unitOfWork.Query<EduWithdrawal>().CountAsync(x => !x.IsDeleted && EduWithdrawalStatus.Open.Contains(x.Status), ct);
        var allCount = await unitOfWork.Query<EduWithdrawal>().CountAsync(x => !x.IsDeleted, ct);
        var rows = await q.OrderByDescending(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var ids = rows.Select(x => x.UserId).Distinct().ToList();
        var users = await unitOfWork.Query<User>().AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.FullName, x.EmailAddress }).ToDictionaryAsync(x => x.Id, ct);
        return Ok(new
        {
            withdrawals = rows.Select(w => new
            {
                withdrawal = WithdrawalView(w),
                name = users.GetValueOrDefault(w.UserId)?.FullName,
                email = users.GetValueOrDefault(w.UserId)?.EmailAddress,
            }),
            total, page, pageSize, openCount, allCount,
        });
    }

    public async Task<ApiResponse<object>> ApproveWithdrawalAsync(long adminId, long id, CancellationToken ct)
    {
        var admin = await AdminAsync(adminId, ct);
        return await edu.SendWithdrawalAsync(id, admin.FullName, ct);
    }

    public async Task<ApiResponse<object>> RejectWithdrawalAsync(long adminId, long id, string? reason, CancellationToken ct)
    {
        var admin = await AdminAsync(adminId, ct);
        return await edu.RejectWithdrawalAsync(id, reason, admin.FullName, ct);
    }

    public Task<ApiResponse<object>> FinalizeWithdrawalAsync(long id, string otp, CancellationToken ct) => edu.FinalizeWithdrawalAsync(id, otp, ct);

    public async Task<ApiResponse<object>> RefreshWithdrawalAsync(long id, CancellationToken ct)
    {
        var reference = await unitOfWork.Query<EduWithdrawal>().Where(x => x.Id == id && !x.IsDeleted).Select(x => x.Reference).FirstOrDefaultAsync(ct);
        return reference is null ? NotFound("Withdrawal") : await edu.RefreshWithdrawalAsync(reference, ct);
    }
}
