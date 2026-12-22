using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using static AutVent.CorePlatform.Api.Services.Edu.EduService;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>Edu payments for the admin: the list with filters, totals for the money that came in, and a daily view.</summary>
public sealed partial class AdminEduService
{
    /// <summary>Most days the daily view covers, so a wide date range can't build a huge series.</summary>
    private const int MaxDailyDays = 92;

    /// <summary>Payments, newest first, with the totals of everything the filter matches (whatever its status) and a daily view.</summary>
    public async Task<ApiResponse<object>> PaymentsAsync(EduPaymentQuery r, CancellationToken ct)
    {
        var (page, pageSize) = Paging(r.Page, r.PageSize);
        var now = DateTime.UtcNow;
        // Everything the filter matches except its status: the status tabs and the totals are read from this.
        var scope = Scope(r);

        var counts = await scope.GroupBy(x => x.Status).Select(g => new { status = g.Key, n = g.Count() }).ToListAsync(ct);
        var paid = scope.Where(x => x.Status == "Paid");
        var paidMoney = paid.Where(x => !x.IsGrant);
        var bySource = await paidMoney
            .GroupBy(x => x.Method != null)
            .Select(g => new { recorded = g.Key, count = g.Count(), amount = g.Sum(x => x.Amount) })
            .ToListAsync(ct);
        var payers = await paidMoney.Select(x => x.PaidByUserId ?? x.UserId).Distinct().CountAsync(ct);
        var students = await paid.Select(x => x.UserId).Distinct().CountAsync(ct);
        var grants = await paid.Where(x => x.IsGrant).GroupBy(_ => 1).Select(g => new { count = g.Count(), days = g.Sum(x => x.Days) }).FirstOrDefaultAsync(ct);
        var voided = await scope.Where(x => x.Status == "Voided" && !x.IsGrant).SumAsync(x => (decimal?)x.Amount, ct) ?? 0;
        var pending = await scope.Where(x => x.Status == "Pending").SumAsync(x => (decimal?)x.Amount, ct) ?? 0;
        var plans = await paidMoney.GroupBy(x => x.PlanName)
            .Select(g => new { name = g.Key, count = g.Count(), amount = g.Sum(x => x.Amount) })
            .OrderByDescending(x => x.amount).Take(6).ToListAsync(ct);

        // The daily view: the filter's dates, or the last 30 days, at most MaxDailyDays.
        var to = (r.To ?? now.Date.AddDays(1)).Date;
        var from = (r.From ?? to.AddDays(-30)).Date;
        if ((to - from).TotalDays > MaxDailyDays) from = to.AddDays(-MaxDailyDays);
        var dailyRows = await paidMoney.Where(x => (x.PaidAtUtc ?? x.DateCreated) >= from && (x.PaidAtUtc ?? x.DateCreated) < to)
            .GroupBy(x => new { day = (x.PaidAtUtc ?? x.DateCreated).Date, recorded = x.Method != null })
            .Select(g => new { g.Key.day, g.Key.recorded, amount = g.Sum(x => x.Amount) })
            .ToListAsync(ct);
        var daily = Enumerable.Range(0, (int)(to - from).TotalDays).Select(i => from.AddDays(i)).Select(d => new
        {
            date = d.ToString("yyyy-MM-dd"),
            paystack = dailyRows.Where(x => x.day == d && !x.recorded).Sum(x => x.amount),
            recorded = dailyRows.Where(x => x.day == d && x.recorded).Sum(x => x.amount),
        }).ToList();

        var list = Status(scope, r.Status);
        var total = await list.CountAsync(ct);
        var rows = await list
            .Join(unitOfWork.Query<User>(), p => p.UserId, u => u.Id, (p, u) => new { p, u.FullName, u.EmailAddress })
            .OrderByDescending(x => x.p.PaidAtUtc ?? x.p.DateCreated).ThenByDescending(x => x.p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                x.p.Id, x.p.Reference, x.p.UserId, name = x.FullName, email = x.EmailAddress, x.p.PlanName, x.p.Amount, x.p.Days, x.p.Status, x.p.PaidAtUtc, x.p.IsGrant, x.p.DateCreated,
                x.p.CourseId, x.p.PaidByUserId, byLink = x.p.PayLinkId != null, x.p.PayerEmail,
                x.p.Method, x.p.ExternalReference, x.p.Note, x.p.VoidedAtUtc, x.p.VoidReason,
                // The admin who gave a grant or recorded an offline payment.
                recordedBy = x.p.IsGrant || x.p.Method != null ? unitOfWork.Query<User>().Where(u => u.Id.ToString() == x.p.CreatedBy).Select(u => u.FullName).FirstOrDefault() : null,
                paidBy = x.p.PaidByUserId == null ? null : unitOfWork.Query<User>().Where(u => u.Id == x.p.PaidByUserId).Select(u => u.FullName).FirstOrDefault(),
            })
            .ToListAsync(ct);

        int Count(string s) => counts.FirstOrDefault(c => c.status == s)?.n ?? 0;
        var paystack = bySource.FirstOrDefault(x => !x.recorded);
        var recorded = bySource.FirstOrDefault(x => x.recorded);
        return Ok(new
        {
            payments = rows, total, page, pageSize,
            summary = new
            {
                paidAmount = (paystack?.amount ?? 0) + (recorded?.amount ?? 0),
                paidCount = (paystack?.count ?? 0) + (recorded?.count ?? 0),
                payers, students,
                paystack = new { count = paystack?.count ?? 0, amount = paystack?.amount ?? 0 },
                recorded = new { count = recorded?.count ?? 0, amount = recorded?.amount ?? 0 },
                grants = new { count = grants?.count ?? 0, days = grants?.days ?? 0 },
                pendingAmount = pending, voidedAmount = voided,
                statuses = new { all = counts.Sum(c => c.n), paid = Count("Paid"), pending = Count("Pending"), failed = Count("Failed"), voided = Count("Voided") },
                plans,
                daily, dailyFrom = from.ToString("yyyy-MM-dd"), dailyTo = to.AddDays(-1).ToString("yyyy-MM-dd"),
            },
        });
    }

    /// <summary>A checkout this new may still be going on, so it gets no reminder.</summary>
    private static readonly TimeSpan ReminderGrace = TimeSpan.FromHours(1);
    /// <summary>The same checkout isn't reminded about again within this.</summary>
    private static readonly TimeSpan ReminderCooldown = TimeSpan.FromDays(3);

    /// <summary>
    /// Emails each person whose checkout is still pending (on the filter) a reminder to finish paying, with a link back.
    /// One email per person, about their newest pending checkout. Left out: checkouts under an hour old, ones reminded
    /// about in the last 3 days, "pay for me" link checkouts (the payer may have no account), and anyone who has since
    /// paid for the same plan or course.
    /// </summary>
    public async Task<ApiResponse<object>> RemindPendingAsync(long adminId, RemindPendingEduRequest r, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var source = (r.Source ?? "").Trim().ToLowerInvariant();
        if (source is "recorded" or "grant")
            return Ok(new { people = 0, payments = 0, alreadyPaid = 0, recentlyReminded = 0, unticked = 0, recipients = Array.Empty<object>(), neverRemind = Array.Empty<object>() }, "Only Paystack checkouts can be pending");
        var pending = await Scope(new EduPaymentQuery { Source = "paystack", Search = r.Search, From = r.From, To = r.To })
            .Where(x => x.Status == "Pending" && x.PayLinkId == null && x.DateCreated <= now - ReminderGrace)
            .Select(x => new { x.Id, x.UserId, x.PaidByUserId, x.PlanCode, x.PlanName, x.CourseId, x.Amount, x.DateCreated, x.RemindedAtUtc })
            .ToListAsync(ct);

        // Anyone who has since paid for the same thing doesn't need reminding.
        var userIds = pending.Select(x => x.UserId).Distinct().ToList();
        var paid = await unitOfWork.Query<EduPayment>()
            .Where(x => !x.IsDeleted && x.Status == "Paid" && !x.IsGrant && userIds.Contains(x.UserId))
            .Select(x => new { x.UserId, x.PlanCode, x.CourseId, x.DateCreated })
            .ToListAsync(ct);
        var open = pending.Where(p => !paid.Any(q => q.UserId == p.UserId && q.CourseId == p.CourseId && (p.CourseId != null || q.PlanCode == p.PlanCode) && q.DateCreated >= p.DateCreated)).ToList();
        var alreadyPaid = pending.Count - open.Count;
        var due = open.Where(p => p.RemindedAtUtc is null || p.RemindedAtUtc <= now - ReminderCooldown).ToList();
        var recentlyReminded = open.Count - due.Count;
        // Whoever started the checkout gets the email: a parent paying for their child, or the student.
        var grouped = due.GroupBy(p => p.PaidByUserId ?? p.UserId).ToList();

        // Left out for good by an admin (Students & parents, or "Never remind" here).
        var payerIds = grouped.Select(g => g.Key).ToList();
        var never = await unitOfWork.Query<EduProfile>().Where(x => payerIds.Contains(x.UserId) && x.NoCheckoutReminders)
            .Select(x => x.UserId).ToListAsync(ct);
        var unticked = (r.ExcludeUserIds ?? []).ToHashSet();
        var byPayer = grouped.Where(g => !never.Contains(g.Key) && !unticked.Contains(g.Key)).ToList();
        var untickedCount = grouped.Count(g => !never.Contains(g.Key) && unticked.Contains(g.Key));

        if (r.Preview)
        {
            var people = await unitOfWork.Query<User>().Where(x => payerIds.Contains(x.Id))
                .Select(x => new { x.Id, x.FullName, x.EmailAddress }).ToDictionaryAsync(x => x.Id, ct);
            var courseIds = due.Where(x => x.CourseId != null).Select(x => x.CourseId!.Value).Distinct().ToList();
            var courses = await unitOfWork.Query<EduCourse>().Where(x => courseIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Title, ct);
            // One row per person, about the checkout the email would be about: their newest.
            var all = grouped.Select(g =>
            {
                var newest = g.OrderByDescending(x => x.DateCreated).First();
                people.TryGetValue(g.Key, out var u);
                var what = newest.CourseId is { } c && courses.TryGetValue(c, out var title) ? title : newest.PlanName;
                return (key: g.Key, row: (object)new
                {
                    userId = g.Key, name = u?.FullName, email = u?.EmailAddress, what,
                    amount = newest.Amount, startedAt = newest.DateCreated, checkouts = g.Count(),
                });
            }).ToList();
            return Ok(new
            {
                people = byPayer.Count, payments = byPayer.Sum(g => g.Count()), alreadyPaid, recentlyReminded, unticked = untickedCount,
                recipients = all.Where(x => !never.Contains(x.key)).Select(x => x.row),
                neverRemind = all.Where(x => never.Contains(x.key)).Select(x => x.row),
            });
        }

        var sent = 0;
        foreach (var g in byPayer)
        {
            var newest = g.OrderByDescending(x => x.DateCreated).First();
            var payment = await unitOfWork.Query<EduPayment>().FirstAsync(x => x.Id == newest.Id, ct);
            if (await edu.QueueCheckoutReminderAsync(g.Key, payment, ct)) sent++;
            foreach (var id in g.Select(x => x.Id))
            {
                var p = id == payment.Id ? payment : await unitOfWork.Query<EduPayment>().FirstAsync(x => x.Id == id, ct);
                p.RemindedAtUtc = now;
                p.DateUpdated = now;
                unitOfWork.Update(p);
            }
        }
        await unitOfWork.SaveChangesAsync(ct);
        await auditLog.LogAsync(adminId, AuditAction.EduCheckoutRemindersSent, "EduPayment",
            $"Emailed {sent} {(sent == 1 ? "person" : "people")} a reminder to finish their Edu checkout", cancellationToken: ct);
        return Ok(new { people = sent, payments = byPayer.Sum(g => g.Count()), alreadyPaid, recentlyReminded, unticked = untickedCount, neverRemind = never.Count },
            sent == 0 ? "Nobody needed a reminder" : $"Reminder emailed to {sent} {(sent == 1 ? "person" : "people")}");
    }

    /// <summary>Turns checkout reminders off for one person for good, or back on.</summary>
    public async Task<ApiResponse<object>> SetCheckoutRemindersAsync(long adminId, long userId, EduCheckoutRemindersRequest r, CancellationToken ct)
    {
        var p = await unitOfWork.Query<EduProfile>().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        if (p is null) return NotFound("Edu user");
        if (p.NoCheckoutReminders != r.Off)
        {
            p.NoCheckoutReminders = r.Off;
            p.DateUpdated = DateTime.UtcNow;
            unitOfWork.Update(p);
            await unitOfWork.SaveChangesAsync(ct);
            await auditLog.LogAsync(adminId, AuditAction.EduCheckoutRemindersChanged, "EduProfile",
                r.Off ? $"Checkout reminders turned off for {p.FullName}" : $"Checkout reminders turned back on for {p.FullName}", entityId: userId, cancellationToken: ct);
        }
        return Ok(new { userId, noCheckoutReminders = p.NoCheckoutReminders },
            r.Off ? "They won't get checkout reminders" : "Checkout reminders are back on for them");
    }

    /// <summary>Payments matching the filter's source, search and dates, whatever their status.</summary>
    private IQueryable<EduPayment> Scope(EduPaymentQuery r)
    {
        var q = unitOfWork.Query<EduPayment>().Where(x => !x.IsDeleted);
        q = (r.Source ?? "").Trim().ToLowerInvariant() switch
        {
            "paystack" => q.Where(x => !x.IsGrant && x.Method == null),
            "recorded" => q.Where(x => x.Method != null),
            "grant" => q.Where(x => x.IsGrant),
            // Everything that never went through Paystack: what Reconciliation can't see in Paystack's own records.
            "offline" => q.Where(x => x.IsGrant || x.Method != null),
            _ => q,
        };
        if (r.From is { } from) q = q.Where(x => (x.PaidAtUtc ?? x.DateCreated) >= from);
        if (r.To is { } to) q = q.Where(x => (x.PaidAtUtc ?? x.DateCreated) < to);
        if (!string.IsNullOrWhiteSpace(r.Search))
        {
            var term = r.Search.Trim().ToLower();
            var users = unitOfWork.Query<User>().Where(u => u.FullName.ToLower().Contains(term) || u.EmailAddress.ToLower().Contains(term)).Select(u => u.Id);
            q = q.Where(x => x.Reference.ToLower().Contains(term) || (x.ExternalReference != null && x.ExternalReference.ToLower().Contains(term))
                || (x.PayerEmail != null && x.PayerEmail.ToLower().Contains(term)) || users.Contains(x.UserId));
        }
        return q;
    }

    private static IQueryable<EduPayment> Status(IQueryable<EduPayment> q, string? status) => (status ?? "").Trim().ToLowerInvariant() switch
    {
        "paid" => q.Where(x => x.Status == "Paid"),
        "pending" => q.Where(x => x.Status == "Pending"),
        "failed" => q.Where(x => x.Status == "Failed"),
        "voided" => q.Where(x => x.Status == "Voided"),
        _ => q,
    };
}
