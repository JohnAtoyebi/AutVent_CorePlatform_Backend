using AutVent.CorePlatform.Api.Services;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Infrastructure.Email;

/// <summary>
/// Every 5 minutes, sends the time-based organization emails:
/// - event/meeting reminders to members, and duty reminders to volunteers, for anything starting in the next 24 hours;
/// - dues reminders for dues/contributions still pending, at most every 7 days and 3 times in all;
/// - the weekly summary to each owner, from Monday 8am WAT;
/// - "new event" notices and announcement emails the owner scheduled for later, once they're due.
/// OrgEmailLog makes each step safe to repeat, so a restart never double-sends.
/// </summary>
public sealed class OrgEmailScheduler(
    IServiceScopeFactory scopeFactory,
    ILogger<OrgEmailScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan DuesReminderGap = TimeSpan.FromDays(7);
    private const int MaxDuesReminders = 3;

    // A List, not an array: with C# 14 an array's Contains binds to the span overload, which EF can't translate.
    private static readonly List<OrganizationType> OrgTypes =
        [OrganizationType.Church, OrganizationType.Ngo, OrganizationType.Association, OrganizationType.Company];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the app finish starting (and migrating) first.
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Organization email schedule run failed.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var emails = scope.ServiceProvider.GetRequiredService<IOrgEmailService>();

        var businesses = await db.Query<Business>()
            .Where(b => !b.IsDeleted && b.IsActive && b.DateSuspended == null && OrgTypes.Contains(b.OrganizationType))
            .ToListAsync(cancellationToken);
        if (businesses.Count == 0) return;
        var byId = businesses.ToDictionary(b => b.Id);
        var ids = byId.Keys.ToList();

        await SendScheduledAsync(db, emails, byId, ids, cancellationToken);
        await SendEventRemindersAsync(db, emails, byId, ids, cancellationToken);
        await SendDuesRemindersAsync(db, emails, byId, ids, cancellationToken);
        await SendWeeklySummariesAsync(emails, businesses, cancellationToken);
    }

    /// <summary>Notices and announcements whose send time has come. Each is cleared after sending.</summary>
    private static async Task SendScheduledAsync(
        IUnitOfWork db, IOrgEmailService emails, Dictionary<long, Business> byId, List<long> ids, CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        var events = await db.Query<OrgEvent>()
            .Where(e => ids.Contains(e.BusinessId) && !e.IsDeleted && e.NoticeAtUtc != null && e.NoticeAtUtc <= now)
            .ToListAsync(ct);
        foreach (var orgEvent in events)
        {
            await emails.EventNoticeAsync(byId[orgEvent.BusinessId], orgEvent, isReminder: false, ct);
            orgEvent.NoticeAtUtc = null;
            db.Update(orgEvent);
            await db.SaveChangesAsync(ct);
        }

        var announcements = await db.Query<OrgAnnouncement>()
            .Where(a => ids.Contains(a.BusinessId) && !a.IsDeleted && a.EmailAtUtc != null && a.EmailAtUtc <= now)
            .ToListAsync(ct);
        foreach (var announcement in announcements)
        {
            if (announcement.Status == OrgAnnouncementStatus.Published)
            {
                await emails.AnnouncementAsync(byId[announcement.BusinessId], announcement, ct);
            }
            announcement.EmailAtUtc = null;
            db.Update(announcement);
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task SendEventRemindersAsync(
        IUnitOfWork db, IOrgEmailService emails, Dictionary<long, Business> byId, List<long> ids, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var events = await db.Query<OrgEvent>()
            .Where(e => ids.Contains(e.BusinessId) && !e.IsDeleted && e.Status == OrgEventStatus.Scheduled
                        && e.StartsAtUtc > now && e.StartsAtUtc <= now.AddHours(24)
                        // Anything created in the last 12 hours already got its "new event" email.
                        && e.DateCreated <= now.AddHours(-12))
            .ToListAsync(ct);

        foreach (var orgEvent in events)
        {
            var business = byId[orgEvent.BusinessId];
            await emails.EventNoticeAsync(business, orgEvent, isReminder: true, ct);

            var assignments = await db.Query<OrgEventAssignment>()
                .Include(a => a.Person)
                .Where(a => a.EventId == orgEvent.Id && !a.IsDeleted && !a.Person.IsDeleted)
                .ToListAsync(ct);
            foreach (var assignment in assignments)
            {
                await emails.VolunteerDutyAsync(business, orgEvent, assignment.Person, assignment.Duty, isReminder: true, ct);
            }
        }
    }

    private static async Task SendDuesRemindersAsync(
        IUnitOfWork db, IOrgEmailService emails, Dictionary<long, Business> byId, List<long> ids, CancellationToken ct)
    {
        var pending = await db.Query<OrgLedgerEntry>()
            .Where(e => ids.Contains(e.BusinessId) && !e.IsDeleted && e.Status == OrgLedgerEntryStatus.Pending
                        && e.PersonId != null
                        && (e.EntryType == OrgLedgerEntryType.Dues || e.EntryType == OrgLedgerEntryType.Contribution))
            .ToListAsync(ct);
        if (pending.Count == 0) return;

        var entryIds = pending.Select(e => e.Id).ToList();
        var history = await db.Query<OrgEmailLog>()
            .Where(l => l.Kind == "dues-reminder" && entryIds.Contains(l.EntityId) && !l.IsDeleted)
            .GroupBy(l => l.EntityId)
            .Select(g => new { EntryId = g.Key, Count = g.Count(), Last = g.Max(l => l.SentAtUtc) })
            .ToDictionaryAsync(x => x.EntryId, ct);

        var now = DateTime.UtcNow;
        foreach (var entry in pending)
        {
            if (history.TryGetValue(entry.Id, out var sent)
                && (sent.Count >= MaxDuesReminders || now - sent.Last < DuesReminderGap))
            {
                continue;
            }
            await emails.DuesReminderAsync(byId[entry.BusinessId], entry, ct);
        }
    }

    private static async Task SendWeeklySummariesAsync(IOrgEmailService emails, List<Business> businesses, CancellationToken ct)
    {
        var nowWat = OrgEmailService.ToWat(DateTime.UtcNow);
        if (nowWat.DayOfWeek != DayOfWeek.Monday || nowWat.Hour < 8) return;

        var weekStart = nowWat.Date; // Monday 00:00 WAT
        foreach (var business in businesses)
        {
            await emails.WeeklySummaryAsync(business, weekStart, ct);
        }
    }
}
