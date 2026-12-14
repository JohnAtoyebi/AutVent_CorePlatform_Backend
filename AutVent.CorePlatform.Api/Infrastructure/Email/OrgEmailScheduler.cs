using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Services;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Infrastructure.Email;

/// <summary>
/// Every 5 minutes, sends the time-based organization emails:
/// - event/meeting reminders to members, and duty reminders to volunteers, for anything starting in the next 24 hours;
/// - recurring dues: on each due date, a pending dues entry for every active member (see OrgDuesSchedule);
/// - dues reminders for dues/contributions still pending, at most every 7 days and 3 times in all
///   (weekly recurring dues get just the one: next week's reminder follows anyway);
/// - the weekly summary to each owner, from Monday 8am WAT;
/// - "new event" notices and announcement emails the owner scheduled for later, once they're due.
/// OrgEmailLog makes each step safe to repeat, so a restart never double-sends.
/// </summary>
public sealed class OrgEmailScheduler(
    IServiceScopeFactory scopeFactory,
    ILogger<OrgEmailScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan DuesReminderGap = TimeSpan.FromDays(7);
    internal const int MaxDuesReminders = 3;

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
        var context = scope.ServiceProvider.GetRequiredService<CorePlatformDbContext>();

        // With more than one instance of the API, only one runs each tick: no double emails or dues.
        var ran = await SchedulerLock.TryRunAsync(context, SchedulerLock.OrgEmails,
            () => RunLockedAsync(scope.ServiceProvider, cancellationToken), cancellationToken);
        if (!ran) logger.LogInformation("Organization email run skipped: another instance is running it.");
    }

    private async Task RunLockedAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<IUnitOfWork>();
        var emails = services.GetRequiredService<IOrgEmailService>();

        var businesses = await db.Query<Business>()
            .Where(b => !b.IsDeleted && b.IsActive && b.DateSuspended == null && OrgTypes.Contains(b.OrganizationType))
            .ToListAsync(cancellationToken);
        if (businesses.Count == 0) return;
        var byId = businesses.ToDictionary(b => b.Id);
        var ids = byId.Keys.ToList();

        await SendScheduledAsync(db, emails, byId, ids, cancellationToken);
        await SendEventRemindersAsync(db, emails, byId, ids, cancellationToken);
        await RaiseScheduledDuesAsync(db, businesses, cancellationToken);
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

    /// <summary>
    /// For each organization with recurring dues switched on: once the current period has fallen due,
    /// record a pending dues entry for every active member who doesn't have one for it yet.
    /// The period's reference (e.g. DUES-2026-12) makes this safe to repeat; an entry the owner
    /// cancelled or deleted is never raised again. The reminder step right after emails each new entry.
    /// </summary>
    private static async Task RaiseScheduledDuesAsync(IUnitOfWork db, List<Business> businesses, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        foreach (var business in businesses)
        {
            var schedules = OrgDuesSchedule.ParseAll(business.DuesScheduleJson);
            if (!schedules.Any(s => s.Enabled)) continue;

            // Only as many run as the plan allows (e.g. after a downgrade); the rest stop, not deleted.
            var limits = await PlanLimits.ForBusinessAsync(db, business.Id, ct);
            var running = OrgDuesSchedule.RunningIds(schedules, limits.MaxRecurringDues);
            await TrackPlanStopsAsync(db, business, schedules, running, now, ct);

            foreach (var schedule in schedules.Where(s => running.Contains(s.Id)))
            {
                await RaiseScheduleAsync(db, business, schedule, now, ct);
            }
        }
    }

    /// <summary>
    /// Marks schedules the plan has stopped, and restarts ones it lets run again from now, so a period
    /// that fell due while a schedule was stopped is never billed.
    /// </summary>
    private static async Task TrackPlanStopsAsync(
        IUnitOfWork db, Business business, List<OrgDuesSchedule> schedules, HashSet<string> running, DateTime now, CancellationToken ct)
    {
        var changed = false;
        foreach (var schedule in schedules.Where(s => s.Enabled))
        {
            var stopped = !running.Contains(schedule.Id);
            if (stopped == schedule.StoppedByPlan) continue;
            schedule.StoppedByPlan = stopped;
            if (!stopped) schedule.StartedOnUtc = now;
            changed = true;
        }
        if (!changed) return;

        business.DuesScheduleJson = OrgDuesSchedule.ToJson(schedules);
        business.DateUpdated = now;
        db.Update(business);
        await db.SaveChangesAsync(ct);
    }

    internal static async Task RaiseScheduleAsync(IUnitOfWork db, Business business, OrgDuesSchedule schedule, DateTime now, CancellationToken ct)
    {
        if (!schedule.Enabled || schedule.Amount <= 0 || schedule.Normalize() is not null) return;

        var dueUtc = schedule.LatestDueUtc(now);
        if (schedule.StartedOnUtc is null || dueUtc < schedule.StartedOnUtc) return;

        var reference = schedule.PeriodReference(dueUtc);
        var members = await db.Query<OrgPerson>()
            .Where(p => p.BusinessId == business.Id && !p.IsDeleted && p.Role == OrgPersonRole.Member
                        && p.Status == OrgRecordStatus.Active && p.MembershipStatus != OrgMembershipStatus.Pending
                        // Someone who joined after the due date starts with the next period.
                        && p.DateCreated <= dueUtc)
            .Select(p => p.Id)
            .ToListAsync(ct);
        if (members.Count == 0) return;

        // Deleted and cancelled entries count too, so an owner who waived someone's dues isn't overruled.
        // Paying keeps the period's reference; the note catches entries paid before it did.
        var notes = schedule.PeriodNote(dueUtc);
        var already = await db.Query<OrgLedgerEntry>()
            .Where(e => e.BusinessId == business.Id && e.EntryType == OrgLedgerEntryType.Dues && e.PersonId != null
                        && (e.Reference == reference
                            || (e.CreatedBy == "system" && e.Notes != null && e.Notes.StartsWith(notes))))
            .Select(e => e.PersonId!.Value)
            .ToListAsync(ct);
        var owing = members.Except(already).ToList();
        if (owing.Count == 0) return;

        foreach (var personId in owing)
        {
            await db.CreateAsync(new OrgLedgerEntry
            {
                BusinessId = business.Id,
                EntryType = OrgLedgerEntryType.Dues,
                Amount = schedule.Amount,
                Currency = schedule.Currency,
                OccurredAtUtc = dueUtc,
                PersonId = personId,
                Reference = reference,
                Notes = notes,
                Status = OrgLedgerEntryStatus.Pending,
                IsActive = true,
                CreatedBy = "system",
                DateCreated = now
            }, ct);
        }
        await db.SaveChangesAsync(ct);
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
        var due = pending.Where(entry =>
        {
            var maxReminders = OrgDuesSchedule.IsWeeklyReference(entry.Reference) ? 1 : MaxDuesReminders;
            return !history.TryGetValue(entry.Id, out var sent)
                   || (sent.Count < maxReminders && now - sent.Last >= DuesReminderGap);
        });

        // One email per member and kind, covering everything they owe, however many entries are due a reminder.
        foreach (var group in due.GroupBy(e => (e.BusinessId, e.PersonId, e.EntryType, e.Currency)))
        {
            await emails.DuesReminderAsync(byId[group.Key.BusinessId], group.OrderBy(e => e.OccurredAtUtc).ToList(), ct);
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
