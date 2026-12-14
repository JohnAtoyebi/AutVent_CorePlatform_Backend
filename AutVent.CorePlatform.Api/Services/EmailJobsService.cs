using System.Globalization;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

public interface IEmailJobsService
{
    Task<ApiResponse<EmailJobsResponse>> GetJobsAsync(CancellationToken cancellationToken = default);
    Task<ApiResponse<IReadOnlyList<UpcomingEmailResponse>>> GetUpcomingAsync(int days, CancellationToken cancellationToken = default);
    Task<ApiResponse<EmailPreviewResponse>> PreviewUpcomingAsync(string reference, int show, CancellationToken cancellationToken = default);
    Task<ApiResponse<EmailJobsResponse>> PauseAsync(long adminUserId, string jobKey, PauseEmailJobRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<EmailJobsResponse>> ResumeAsync(long adminUserId, string jobKey, CancellationToken cancellationToken = default);
    Task<ApiResponse<UpcomingEmailResponse>> CancelScheduledAsync(long adminUserId, string reference, CancellationToken cancellationToken = default);
    Task<ApiResponse<HeldEmailPageResponse>> GetHeldAsync(HeldEmailQuery query, CancellationToken cancellationToken = default);
    Task<ApiResponse<EmailPreviewResponse>> PreviewHeldAsync(long id, CancellationToken cancellationToken = default);
    Task<ApiResponse<HeldEmailDecisionResponse>> ReleaseAsync(long adminUserId, HeldEmailDecisionRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<HeldEmailDecisionResponse>> DiscardAsync(long adminUserId, HeldEmailDecisionRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// The admin console's view of every automatic email: what each job sends and to whom, what's coming up
/// (with the real recipients and content, from a dry run), and the controls to stop it: pause a job or
/// everything (its emails are held), cancel a send time someone picked, and release or discard held emails.
/// </summary>
public sealed class EmailJobsService(
    IUnitOfWork unitOfWork,
    IAuditLogService auditLogService,
    IOrgEmailQueue emailQueue,
    EmailDryRun dryRun,
    EmailPreviewRenderer renderer,
    IOptions<EmailOptions> emailOptions,
    IOptions<AppOptions> appOptions) : IEmailJobsService
{
    private const int MaxRecipientsListed = 500;
    private const int MaxReasonLength = 500;

    // The workspaces the organization email scheduler sends for (see OrgEmailScheduler).
    private static readonly List<OrganizationType> OrgTypes =
        [OrganizationType.Church, OrganizationType.Ngo, OrganizationType.Association, OrganizationType.Company];

    private static readonly TimeSpan WatOffset = TimeSpan.FromHours(1);
    private static readonly CultureInfo Ng = CultureInfo.GetCultureInfo("en-NG");

    // ── Jobs ─────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<EmailJobsResponse>> GetJobsAsync(CancellationToken cancellationToken = default) =>
        ApiResponse<EmailJobsResponse>.Ok(await JobsAsync(cancellationToken));

    private async Task<EmailJobsResponse> JobsAsync(CancellationToken ct)
    {
        var pauses = await PausesAsync(ct);
        var weekAgo = DateTime.UtcNow.AddDays(-7);
        var kinds = EmailJobs.List.SelectMany(j => j.Kinds).ToList();

        var sent = await unitOfWork.Query<EmailDelivery>()
            .Where(x => !x.IsDeleted && kinds.Contains(x.Kind) && x.AttemptedAtUtc >= weekAgo)
            .GroupBy(x => new { x.Kind, x.Status })
            .Select(g => new { g.Key.Kind, g.Key.Status, Count = g.Count(), Last = g.Max(x => x.AttemptedAtUtc) })
            .ToListAsync(ct);
        var held = await unitOfWork.Query<HeldEmail>()
            .Where(x => !x.IsDeleted && x.Status == HeldEmailStatus.Held)
            .GroupBy(x => x.JobKey)
            .Select(g => new { Job = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Job, x => x.Count, ct);
        var comingUp = (await UpcomingAsync(7, pauses, ct))
            .GroupBy(x => x.Job)
            .ToDictionary(g => g.Key, g => g.Count());

        return new EmailJobsResponse
        {
            AllPaused = pauses.GetValueOrDefault(EmailJobs.All),
            Jobs = EmailJobs.List.Select(job =>
            {
                var mine = sent.Where(x => job.Kinds.Contains(x.Kind)).ToList();
                return new EmailJobResponse
                {
                    Key = job.Key,
                    Name = job.Name,
                    What = job.What,
                    When = job.When,
                    Who = job.Who,
                    Product = job.Product,
                    Kinds = job.Kinds,
                    Paused = pauses.GetValueOrDefault(job.Key),
                    SentLast7Days = mine.Where(x => x.Status == EmailDeliveryStatus.Sent).Sum(x => x.Count),
                    FailedLast7Days = mine.Where(x => x.Status != EmailDeliveryStatus.Sent).Sum(x => x.Count),
                    LastSentAtUtc = mine.Where(x => x.Status == EmailDeliveryStatus.Sent).Select(x => (DateTime?)Utc(x.Last)).Max(),
                    Held = held.GetValueOrDefault(job.Key),
                    ComingUp = comingUp.GetValueOrDefault(job.Key)
                };
            }).ToList()
        };
    }

    private async Task<Dictionary<string, EmailPauseResponse>> PausesAsync(CancellationToken ct)
    {
        var pauses = await unitOfWork.Query<EmailJobPause>().Where(p => !p.IsDeleted).ToListAsync(ct);
        var names = await AdminNamesAsync(pauses.Select(p => p.PausedByUserId), ct);
        return pauses.ToDictionary(p => p.JobKey, p => new EmailPauseResponse
        {
            PausedAtUtc = Utc(p.PausedAtUtc),
            PausedBy = names.GetValueOrDefault(p.PausedByUserId, "An admin"),
            Reason = p.Reason
        });
    }

    public async Task<ApiResponse<EmailJobsResponse>> PauseAsync(
        long adminUserId, string jobKey, PauseEmailJobRequest request, CancellationToken cancellationToken = default)
    {
        var name = JobName(jobKey);
        if (name is null) return UnknownJob<EmailJobsResponse>();
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is { Length: > MaxReasonLength })
            return ApiResponse<EmailJobsResponse>.Failed(StatusCodes.Status400BadRequest, "Reason too long",
                [new ApiError("ReasonTooLong", $"Keep the reason under {MaxReasonLength} characters.", "reason")]);

        var existing = await unitOfWork.Query<EmailJobPause>().FirstOrDefaultAsync(p => p.JobKey == jobKey, cancellationToken);
        var now = DateTime.UtcNow;
        if (existing is null)
        {
            await unitOfWork.CreateAsync(new EmailJobPause
            {
                JobKey = jobKey,
                Reason = reason,
                PausedByUserId = adminUserId,
                PausedAtUtc = now,
                IsActive = true,
                CreatedBy = adminUserId.ToString(CultureInfo.InvariantCulture),
                DateCreated = now
            }, cancellationToken);
        }
        else if (existing.IsDeleted || existing.Reason != reason)
        {
            if (existing.IsDeleted)
            {
                existing.PausedByUserId = adminUserId;
                existing.PausedAtUtc = now;
            }
            existing.IsDeleted = false;
            existing.DateDeleted = null;
            existing.Reason = reason;
            existing.DateUpdated = now;
            existing.UpdatedBy = adminUserId.ToString(CultureInfo.InvariantCulture);
            unitOfWork.Update(existing);
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(adminUserId, AuditAction.EmailJobPaused, nameof(EmailJobPause),
            $"Paused {name}: new emails are held until released." + (reason is null ? "" : $" Reason: {reason}"),
            cancellationToken: cancellationToken);
        return ApiResponse<EmailJobsResponse>.Ok(await JobsAsync(cancellationToken), $"{name} paused.");
    }

    public async Task<ApiResponse<EmailJobsResponse>> ResumeAsync(long adminUserId, string jobKey, CancellationToken cancellationToken = default)
    {
        var name = JobName(jobKey);
        if (name is null) return UnknownJob<EmailJobsResponse>();

        var existing = await unitOfWork.Query<EmailJobPause>().FirstOrDefaultAsync(p => p.JobKey == jobKey && !p.IsDeleted, cancellationToken);
        if (existing is not null)
        {
            unitOfWork.Delete(existing);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await auditLogService.LogAsync(adminUserId, AuditAction.EmailJobResumed, nameof(EmailJobPause),
                $"Resumed {name}. Emails held while it was paused stay held until released or discarded.",
                cancellationToken: cancellationToken);
        }
        return ApiResponse<EmailJobsResponse>.Ok(await JobsAsync(cancellationToken), $"{name} resumed.");
    }

    private static string? JobName(string jobKey) =>
        jobKey == EmailJobs.All ? "all automatic emails" : EmailJobs.Find(jobKey)?.Name;

    // ── Coming up ────────────────────────────────────────────────────────────

    public async Task<ApiResponse<IReadOnlyList<UpcomingEmailResponse>>> GetUpcomingAsync(int days, CancellationToken cancellationToken = default)
    {
        var pauses = await PausesAsync(cancellationToken);
        return ApiResponse<IReadOnlyList<UpcomingEmailResponse>>.Ok(await UpcomingAsync(Math.Clamp(days, 1, 31), pauses, cancellationToken));
    }

    /// <summary>
    /// Everything due to go out between now and <paramref name="days"/> days from now, mirroring each
    /// scheduler's rules. Some items are many emails (an announcement to 300 members): the preview lists them.
    /// </summary>
    private async Task<List<UpcomingEmailResponse>> UpcomingAsync(int days, Dictionary<string, EmailPauseResponse> pauses, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var until = now.AddDays(days);
        var items = new List<UpcomingEmailResponse>();
        bool Held(string job) => pauses.ContainsKey(EmailJobs.All) || pauses.ContainsKey(job);
        UpcomingEmailResponse Item(string job, string reference, string title, DateTime sendAt, Business? business,
            int? recipients = null, string? detail = null, string? warning = null, bool canCancel = false) => new()
        {
            Ref = reference,
            Job = job,
            JobName = EmailJobs.Find(job)!.Name,
            Title = title,
            BusinessId = business?.Id,
            BusinessName = business?.BusinessName,
            SendAtUtc = sendAt < now ? now : sendAt,
            Overdue = sendAt < now.AddMinutes(-10),
            Recipients = recipients,
            Detail = detail,
            Warning = warning ?? (business is null ? null : WorkspaceWarning(business)),
            WillBeHeld = Held(job),
            CanCancel = canCancel
        };

        // Announcements and event notices with a send time someone picked.
        var announcements = await unitOfWork.Query<OrgAnnouncement>()
            .Include(a => a.Business)
            .Where(a => !a.IsDeleted && a.EmailAtUtc != null && a.EmailAtUtc < until)
            .ToListAsync(ct);
        foreach (var a in announcements)
        {
            items.Add(Item("announcement", $"announcement:{a.Id}", a.Title, Utc(a.EmailAtUtc!.Value), a.Business,
                detail: "Announcement email at the time the workspace picked.",
                warning: a.Status != OrgAnnouncementStatus.Published
                    ? $"The announcement is {a.Status.ToString().ToLowerInvariant()}, so it won't send."
                    : null,
                canCancel: true));
        }

        var notices = await unitOfWork.Query<OrgEvent>()
            .Include(e => e.Business)
            .Where(e => !e.IsDeleted && e.NoticeAtUtc != null && e.NoticeAtUtc < until)
            .ToListAsync(ct);
        foreach (var e in notices)
        {
            var settings = OrgEmailSettings.Parse(e.Business.MemberEmailSettingsJson);
            items.Add(Item("event-notice", $"event-notice:{e.Id}", $"New {Noun(e)}: {e.Title}", Utc(e.NoticeAtUtc!.Value), e.Business,
                detail: $"Starts {Wat(e.StartsAtUtc)}.",
                warning: !settings.EventNotices ? "Event notices are turned off for this workspace."
                    : e.Status != OrgEventStatus.Scheduled ? $"The {Noun(e)} is {e.Status.ToString().ToLowerInvariant()}, so it won't send."
                    : e.StartsAtUtc <= e.NoticeAtUtc ? "The send time is after it starts, so it won't send."
                    : null,
                canCancel: true));
        }

        // Day-before reminders (and duty reminders) for events: not for events created in the 12 hours before.
        var events = await unitOfWork.Query<OrgEvent>()
            .Include(e => e.Business)
            .Where(e => !e.IsDeleted && e.Status == OrgEventStatus.Scheduled
                        && e.StartsAtUtc > now && e.StartsAtUtc < until.AddHours(24)
                        && OrgTypes.Contains(e.Business.OrganizationType))
            .ToListAsync(ct);
        var eventIds = events.Select(e => e.Id).ToList();
        var reminded = (await unitOfWork.Query<OrgEmailLog>()
            .Where(l => (l.Kind == "event-reminder" || l.Kind == "duty-reminder") && eventIds.Contains(l.EntityId) && !l.IsDeleted)
            .Select(l => new { l.Kind, l.EntityId })
            .Distinct()
            .ToListAsync(ct)).Select(x => (x.Kind, x.EntityId)).ToHashSet();
        var duties = await unitOfWork.Query<OrgEventAssignment>()
            .Where(a => eventIds.Contains(a.EventId) && !a.IsDeleted && !a.Person.IsDeleted)
            .GroupBy(a => a.EventId)
            .Select(g => new { EventId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.EventId, x => x.Count, ct);
        foreach (var e in events)
        {
            var starts = Utc(e.StartsAtUtc);
            var sendAt = new[] { starts.AddHours(-24), Utc(e.DateCreated).AddHours(12) }.Max();
            if (sendAt >= starts || sendAt >= until) continue;
            var settings = OrgEmailSettings.Parse(e.Business.MemberEmailSettingsJson);
            if (!reminded.Contains(("event-reminder", e.Id)))
            {
                items.Add(Item("event-reminder", $"event-reminder:{e.Id}", $"Reminder: {e.Title} is tomorrow", sendAt, e.Business,
                    detail: $"The {Noun(e)} starts {Wat(e.StartsAtUtc)}.",
                    warning: !settings.EventReminders ? "Event reminders are turned off for this workspace." : null));
            }
            if (duties.TryGetValue(e.Id, out var dutyCount) && !reminded.Contains(("duty-reminder", e.Id)))
            {
                items.Add(Item("duty-reminder", $"duty-reminder:{e.Id}", $"Reminder: you're on duty for {e.Title}", sendAt, e.Business,
                    recipients: dutyCount,
                    detail: $"{dutyCount} volunteer{(dutyCount == 1 ? "" : "s")} on duty; starts {Wat(e.StartsAtUtc)}.",
                    warning: !settings.VolunteerDuty ? "Volunteer duty emails are turned off for this workspace." : null));
            }
        }

        await AddDuesRemindersAsync(items, Item, now, until, ct);
        await AddRecurringDuesAsync(items, Item, now, until, ct);
        await AddWeeklySummariesAsync(items, Item, now, until, ct);
        await AddPlanRemindersAsync(items, Item, now, until, ct);

        // Restrictions ending: the owner hears it's lifted.
        var restricted = await unitOfWork.Query<Business>()
            .Where(b => !b.IsDeleted && b.RestrictedUntil != null && b.RestrictedUntil < until
                        && (!b.IsActive || b.DateSuspended != null || b.AccessForce == "locked"))
            .ToListAsync(ct);
        foreach (var b in restricted)
        {
            items.Add(Item("restriction-lifted", $"restriction-lifted:{b.Id}", $"{b.BusinessName} is back to normal",
                Utc(b.RestrictedUntil!.Value), null, recipients: 1,
                detail: $"The restriction on {b.BusinessName} ends {Wat(b.RestrictedUntil!.Value)}; the owner is told."));
        }

        return items.OrderBy(x => x.SendAtUtc).ThenBy(x => x.JobName).ToList();
    }

    private delegate UpcomingEmailResponse ItemFactory(string job, string reference, string title, DateTime sendAt, Business? business,
        int? recipients = null, string? detail = null, string? warning = null, bool canCancel = false);

    /// <summary>Dues and contributions owed: one email per member, mirroring OrgEmailScheduler's 7-day gap and limits.</summary>
    private async Task AddDuesRemindersAsync(List<UpcomingEmailResponse> items, ItemFactory item, DateTime now, DateTime until, CancellationToken ct)
    {
        var pending = await unitOfWork.Query<OrgLedgerEntry>()
            .Where(e => !e.IsDeleted && e.Status == OrgLedgerEntryStatus.Pending && e.PersonId != null
                        && (e.EntryType == OrgLedgerEntryType.Dues || e.EntryType == OrgLedgerEntryType.Contribution)
                        && e.Business.IsActive && !e.Business.IsDeleted && e.Business.DateSuspended == null
                        && OrgTypes.Contains(e.Business.OrganizationType))
            .ToListAsync(ct);
        if (pending.Count == 0) return;

        var entryIds = pending.Select(e => e.Id).ToList();
        var history = await unitOfWork.Query<OrgEmailLog>()
            .Where(l => l.Kind == "dues-reminder" && entryIds.Contains(l.EntityId) && !l.IsDeleted)
            .GroupBy(l => l.EntityId)
            .Select(g => new { EntryId = g.Key, Count = g.Count(), Last = g.Max(l => l.SentAtUtc) })
            .ToDictionaryAsync(x => x.EntryId, ct);

        DateTime? NextReminder(OrgLedgerEntry entry)
        {
            var max = OrgDuesSchedule.IsWeeklyReference(entry.Reference) ? 1 : OrgEmailScheduler.MaxDuesReminders;
            if (!history.TryGetValue(entry.Id, out var sent)) return now;
            return sent.Count < max ? Utc(sent.Last) + OrgEmailScheduler.DuesReminderGap : null;
        }

        var businessIds = pending.Select(e => e.BusinessId).Distinct().ToList();
        var businesses = await unitOfWork.Query<Business>().Where(b => businessIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);
        var personIds = pending.Select(e => e.PersonId!.Value).Distinct().ToList();
        var people = await unitOfWork.Query<OrgPerson>()
            .Where(p => personIds.Contains(p.Id))
            .Select(p => new { p.Id, p.FullName, p.Email, p.IsDeleted, p.Status })
            .ToDictionaryAsync(p => p.Id, ct);

        foreach (var group in pending.GroupBy(e => (e.BusinessId, PersonId: e.PersonId!.Value, e.EntryType, e.Currency)))
        {
            var next = group.Select(NextReminder).Where(x => x is not null).Min();
            if (next is null || next >= until) continue;

            var business = businesses[group.Key.BusinessId];
            var person = people.GetValueOrDefault(group.Key.PersonId);
            var owed = group.ToList();
            var label = group.Key.EntryType == OrgLedgerEntryType.Dues ? "dues" : "contributions";
            var settings = OrgEmailSettings.Parse(business.MemberEmailSettingsJson);
            items.Add(item("dues-reminder",
                $"dues-reminder:{business.Id}:{group.Key.PersonId}:{(int)group.Key.EntryType}:{group.Key.Currency}",
                $"Reminder: {person?.FullName ?? "a member"}'s {label}", next.Value, business,
                recipients: 1,
                detail: $"{person?.FullName ?? "Member"} owes {Money(owed.Sum(e => e.Amount), group.Key.Currency)}"
                        + (owed.Count == 1 ? "." : $" ({owed.Count} periods)."),
                warning: !settings.DuesReminders ? "Dues reminders are turned off for this workspace."
                    : person is null || person.IsDeleted || person.Status != OrgRecordStatus.Active ? "The member is no longer active, so it won't send."
                    : string.IsNullOrWhiteSpace(person.Email) ? "The member has no email address, so it won't send."
                    : null));
        }
    }

    /// <summary>Recurring dues falling due: each active member is recorded as owing, and the reminder goes right after.</summary>
    private async Task AddRecurringDuesAsync(List<UpcomingEmailResponse> items, ItemFactory item, DateTime now, DateTime until, CancellationToken ct)
    {
        var businesses = await unitOfWork.Query<Business>()
            .Where(b => !b.IsDeleted && b.IsActive && b.DateSuspended == null && b.DuesScheduleJson != null
                        && OrgTypes.Contains(b.OrganizationType))
            .ToListAsync(ct);
        foreach (var business in businesses)
        {
            var schedules = OrgDuesSchedule.ParseAll(business.DuesScheduleJson);
            if (!schedules.Any(s => s.Enabled)) continue;
            var limits = await PlanLimits.ForBusinessAsync(unitOfWork, business.Id, ct);
            var running = OrgDuesSchedule.RunningIds(schedules, limits.MaxRecurringDues);
            var members = await unitOfWork.Query<OrgPerson>().CountAsync(p => p.BusinessId == business.Id && !p.IsDeleted
                && p.Role == OrgPersonRole.Member && p.Status == OrgRecordStatus.Active
                && p.MembershipStatus != OrgMembershipStatus.Pending && p.Email != null && p.Email != "", ct);
            var settings = OrgEmailSettings.Parse(business.MemberEmailSettingsJson);

            foreach (var schedule in schedules.Where(s => running.Contains(s.Id) && s.Amount > 0 && s.Normalize() is null))
            {
                var due = schedule.NextDueUtc(now);
                if (due >= until) continue;
                items.Add(item("dues-reminder", $"recurring-dues:{business.Id}:{schedule.Id}",
                    $"{schedule.PeriodNote(due)}: new dues reminders", due, business,
                    recipients: members,
                    detail: $"{Money(schedule.Amount, schedule.Currency)} is recorded as owed by each active member, then each is reminded (one email covering all they owe).",
                    warning: !settings.DuesReminders ? "Dues reminders are turned off for this workspace: the dues are still recorded." : null));
            }
        }
    }

    /// <summary>The owners' and Edu parents' summaries, next Monday from 8am WAT (or now, if this Monday's are still going).</summary>
    private async Task AddWeeklySummariesAsync(List<UpcomingEmailResponse> items, ItemFactory item, DateTime now, DateTime until, CancellationToken ct)
    {
        var send = NextMondayEightWatUtc(now);
        if (send >= until) return;

        var owners = await unitOfWork.Query<Business>()
            .Where(b => !b.IsDeleted && b.IsActive && b.DateSuspended == null && OrgTypes.Contains(b.OrganizationType)
                        && b.OrganizationType != OrganizationType.Company)
            .Select(b => b.MemberEmailSettingsJson)
            .ToListAsync(ct);
        var ownerCount = owners.Count(json => OrgEmailSettings.Parse(json).WeeklySummary);
        if (ownerCount > 0)
        {
            items.Add(item("weekly-summary", "weekly-summary", "Your week at ... (owner weekly summary)", send, null,
                recipients: ownerCount,
                detail: $"Up to {ownerCount} organization owners get last week's summary."));
        }

        var dueUtc = send;
        var parents = await unitOfWork.Query<EduProfile>()
            .CountAsync(x => !x.IsDeleted && x.IsParent && x.EmailWeeklySummary && !x.IsSuspended
                             && (x.WeeklySummarySentAtUtc == null || x.WeeklySummarySentAtUtc < dueUtc), ct);
        if (parents > 0)
        {
            items.Add(item("edu-weekly", "edu-weekly", "...'s week on AutVent Edu (parents' summary)", send, null,
                recipients: parents,
                detail: $"Up to {parents} parents who follow a student (those whose children practised or not)."));
        }
    }

    /// <summary>The 7-day and 1-day "your plan ends" reminders, mirroring PlanLifecycleScheduler.</summary>
    private async Task AddPlanRemindersAsync(List<UpcomingEmailResponse> items, ItemFactory item, DateTime now, DateTime until, CancellationToken ct)
    {
        var days = PlanLifecycleScheduler.RenewalReminderDays;
        var horizon = until.AddDays(days.Max());
        var ending = await unitOfWork.Query<BusinessSubscription>()
            .Include(x => x.Business)
            .Include(x => x.SubscriptionPlan)
            .Where(x => !x.IsDeleted && x.IsActive && x.Status == SubscriptionStatus.Active
                        && x.PlanEndDate > now && x.PlanEndDate <= horizon
                        && x.SubscriptionPlan.MonthlyPrice > 0
                        && x.Business.IsActive && !x.Business.IsDeleted && x.Business.DateSuspended == null)
            .ToListAsync(ct);
        if (ending.Count == 0) return;
        var ids = ending.Select(x => x.BusinessId).Distinct().ToList();
        var queued = (await unitOfWork.Query<BusinessSubscription>()
            .Where(x => ids.Contains(x.BusinessId) && !x.IsDeleted && x.Status == SubscriptionStatus.Scheduled)
            .Select(x => x.BusinessId)
            .ToListAsync(ct)).ToHashSet();

        foreach (var sub in ending)
        {
            if (queued.Contains(sub.BusinessId)) continue;
            var end = Utc(sub.PlanEndDate!.Value);
            foreach (var d in days.OrderByDescending(d => d))
            {
                if (sub.RenewalReminderDays is { } sentDays && d >= sentDays) continue;
                var sendAt = end.AddDays(-d);
                if (sendAt >= until) continue;
                // Past the 7-day mark with only the 1-day one left: just the nearest reminder goes.
                if (d != days.Min() && end - now <= TimeSpan.FromDays(days.Min())) continue;
                items.Add(item("plan-renewal-reminder", $"plan-renewal-reminder:{sub.Id}:{d}",
                    d == 1 ? $"Your {sub.SubscriptionPlan.Name} plan ends tomorrow" : $"Your {sub.SubscriptionPlan.Name} plan ends on {end:d MMMM yyyy}",
                    sendAt, sub.Business, recipients: 1,
                    detail: $"{sub.Business.BusinessName}'s {sub.SubscriptionPlan.Name} plan ends {Wat(end)}."));
            }
        }
    }

    // ── Preview ──────────────────────────────────────────────────────────────

    public async Task<ApiResponse<EmailPreviewResponse>> PreviewUpcomingAsync(string reference, int show, CancellationToken cancellationToken = default)
    {
        var parts = (reference ?? string.Empty).Split(':');
        long Id(int i) => parts.Length > i && long.TryParse(parts[i], out var v) ? v : 0;
        var id1 = Id(1);
        var now = DateTime.UtcNow;
        string? note = null;

        List<EmailMessage> messages;
        switch (parts[0])
        {
            case "announcement":
            {
                var a = await unitOfWork.Query<OrgAnnouncement>().Include(x => x.Business)
                    .FirstOrDefaultAsync(x => x.Id == id1 && !x.IsDeleted, cancellationToken);
                if (a is null) return NotFound<EmailPreviewResponse>();
                messages = await dryRun.RunAsync(run => run.OrgEmails.AnnouncementAsync(a.Business, a, cancellationToken), cancellationToken);
                break;
            }
            case "event-notice" or "event-reminder":
            {
                var e = await unitOfWork.Query<OrgEvent>().Include(x => x.Business)
                    .FirstOrDefaultAsync(x => x.Id == id1 && !x.IsDeleted, cancellationToken);
                if (e is null) return NotFound<EmailPreviewResponse>();
                var isReminder = parts[0] == "event-reminder";
                messages = await dryRun.RunAsync(run => run.OrgEmails.EventNoticeAsync(e.Business, e, isReminder, cancellationToken), cancellationToken);
                break;
            }
            case "duty-reminder":
            {
                var e = await unitOfWork.Query<OrgEvent>().Include(x => x.Business)
                    .FirstOrDefaultAsync(x => x.Id == id1 && !x.IsDeleted, cancellationToken);
                if (e is null) return NotFound<EmailPreviewResponse>();
                messages = await dryRun.RunAsync(async run =>
                {
                    var assignments = await run.Db.Query<OrgEventAssignment>().Include(a => a.Person)
                        .Where(a => a.EventId == e.Id && !a.IsDeleted && !a.Person.IsDeleted)
                        .ToListAsync(cancellationToken);
                    foreach (var a in assignments)
                        await run.OrgEmails.VolunteerDutyAsync(e.Business, e, a.Person, a.Duty, isReminder: true, cancellationToken);
                }, cancellationToken);
                break;
            }
            case "dues-reminder":
            {
                var business = await unitOfWork.Query<Business>().FirstOrDefaultAsync(b => b.Id == id1, cancellationToken);
                if (business is null || parts.Length < 5) return NotFound<EmailPreviewResponse>();
                var personId = Id(2);
                var type = (OrgLedgerEntryType)Id(3);
                var currency = parts[4];
                messages = await dryRun.RunAsync(async run =>
                {
                    var owed = await run.Db.Query<OrgLedgerEntry>()
                        .Where(x => x.BusinessId == business.Id && !x.IsDeleted && x.Status == OrgLedgerEntryStatus.Pending
                                    && x.PersonId == personId && x.EntryType == type && x.Currency == currency)
                        .OrderBy(x => x.OccurredAtUtc)
                        .ToListAsync(cancellationToken);
                    if (owed.Count > 0) await run.OrgEmails.DuesReminderAsync(business, owed, cancellationToken);
                }, cancellationToken);
                break;
            }
            case "recurring-dues":
            {
                var business = await unitOfWork.Query<Business>().FirstOrDefaultAsync(b => b.Id == id1, cancellationToken);
                var schedule = business is null ? null
                    : OrgDuesSchedule.ParseAll(business.DuesScheduleJson).FirstOrDefault(s => parts.Length > 2 && s.Id == parts[2]);
                if (business is null || schedule is null) return NotFound<EmailPreviewResponse>();
                var due = schedule.NextDueUtc(now);
                note = $"Built as if the dues were raised now: on {Wat(due)} it uses the members and balances of that day.";
                messages = await dryRun.RunAsync(async run =>
                {
                    // Raise the period exactly as the scheduler will (rolled back), then remind each member.
                    var tracked = await run.Db.Query<Business>().FirstAsync(b => b.Id == business.Id, cancellationToken);
                    var reference2 = schedule.PeriodReference(due);
                    await OrgEmailScheduler.RaiseScheduleAsync(run.Db, tracked, schedule, due.AddMinutes(1), cancellationToken);
                    var raised = await run.Db.Query<OrgLedgerEntry>()
                        .Where(x => x.BusinessId == business.Id && !x.IsDeleted && x.Reference == reference2
                                    && x.Status == OrgLedgerEntryStatus.Pending && x.PersonId != null)
                        .ToListAsync(cancellationToken);
                    foreach (var entry in raised.GroupBy(x => x.PersonId).Select(g => g.First()))
                        await run.OrgEmails.DuesReminderAsync(tracked, [entry], cancellationToken);
                }, cancellationToken);
                break;
            }
            case "weekly-summary":
            {
                var send = NextMondayEightWatUtc(now);
                var weekStartWat = (send + WatOffset).Date;
                note = "Built from today's numbers: on Monday each owner's summary covers the week that just ended.";
                messages = await dryRun.RunAsync(async run =>
                {
                    var businesses = await run.Db.Query<Business>()
                        .Where(b => !b.IsDeleted && b.IsActive && b.DateSuspended == null && OrgTypes.Contains(b.OrganizationType))
                        .OrderBy(b => b.Id)
                        .Take(MaxRecipientsListed)
                        .ToListAsync(cancellationToken);
                    foreach (var b in businesses)
                        await run.OrgEmails.WeeklySummaryAsync(b, weekStartWat, cancellationToken);
                }, cancellationToken);
                break;
            }
            case "edu-weekly":
            {
                var send = NextMondayEightWatUtc(now);
                note = "Built from today's practice: on Monday each summary covers the week that just ended. The first 200 parents are shown.";
                messages = await dryRun.RunAsync(run => run.Edu.SendWeeklySummariesAsync(send.AddMinutes(1), cancellationToken), cancellationToken);
                break;
            }
            case "plan-renewal-reminder":
            {
                var sub = await unitOfWork.Query<BusinessSubscription>().Include(x => x.Business).Include(x => x.SubscriptionPlan)
                    .FirstOrDefaultAsync(x => x.Id == id1, cancellationToken);
                if (sub?.PlanEndDate is null) return NotFound<EmailPreviewResponse>();
                var owner = await unitOfWork.Query<User>().FirstOrDefaultAsync(u => u.Id == sub.Business.UserId && !u.IsDeleted, cancellationToken);
                var template = emailOptions.Value.Resend.Templates.OrgAnnouncement;
                messages = owner is null || string.IsNullOrWhiteSpace(owner.EmailAddress) || string.IsNullOrWhiteSpace(template)
                    ? []
                    : [PlanLifecycleScheduler.RenewalReminder(owner.EmailAddress, owner.FullName, sub.Business.BusinessName,
                        sub.SubscriptionPlan.Name, sub.BusinessId, Utc(sub.PlanEndDate.Value), (int)Id(2), template,
                        PlanLifecycleScheduler.BillingUrl(appOptions.Value.FrontendBaseUrl), now)];
                break;
            }
            case "restriction-lifted":
            {
                var business = await unitOfWork.Query<Business>().FirstOrDefaultAsync(b => b.Id == id1, cancellationToken);
                if (business is null) return NotFound<EmailPreviewResponse>();
                var owner = await unitOfWork.Query<User>().FirstOrDefaultAsync(u => u.Id == business.UserId, cancellationToken);
                messages = owner is null || string.IsNullOrWhiteSpace(owner.EmailAddress)
                    ? []
                    : [RestrictionService.LiftedNotice(owner.EmailAddress.Trim(), owner.FullName, business, appOptions.Value.AutVentLoginUrl, emailOptions)];
                break;
            }
            default:
                return NotFound<EmailPreviewResponse>();
        }

        return ApiResponse<EmailPreviewResponse>.Ok(await PreviewAsync(messages, show, note, cancellationToken));
    }

    private async Task<EmailPreviewResponse> PreviewAsync(List<EmailMessage> messages, int show, string? note, CancellationToken ct)
    {
        if (messages.Count == 0)
        {
            return new EmailPreviewResponse
            {
                Note = note ?? "Nothing would go out right now: everyone has had it, nobody qualifies, or the workspace turned these emails off."
            };
        }
        var index = Math.Clamp(show, 0, messages.Count - 1);
        var shown = messages[index];
        var variables = EmailPreviewRenderer.Values(shown.TemplateVariables);
        return new EmailPreviewResponse
        {
            Recipients = messages.Take(MaxRecipientsListed).Select(m => new EmailPreviewRecipient
            {
                ToEmail = m.To,
                Name = System.Net.WebUtility.HtmlDecode(EmailPreviewRenderer.Values(m.TemplateVariables).GetValueOrDefault("fullName", "")),
                Subject = m.Subject
            }).ToList(),
            Total = messages.Count,
            Truncated = messages.Count > MaxRecipientsListed,
            Shown = index,
            Subject = shown.Subject,
            ToEmail = shown.To,
            Html = await renderer.RenderAsync(shown.TemplateAlias, variables, ct),
            Variables = variables,
            Note = note
        };
    }

    // ── Cancel a picked send time ────────────────────────────────────────────

    public async Task<ApiResponse<UpcomingEmailResponse>> CancelScheduledAsync(long adminUserId, string reference, CancellationToken cancellationToken = default)
    {
        var parts = (reference ?? string.Empty).Split(':');
        if (parts.Length != 2 || !long.TryParse(parts[1], out var id)) return NotFound<UpcomingEmailResponse>();
        var now = DateTime.UtcNow;

        switch (parts[0])
        {
            case "announcement":
            {
                var a = await unitOfWork.Query<OrgAnnouncement>().Include(x => x.Business)
                    .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted && x.EmailAtUtc != null, cancellationToken);
                if (a is null) return NotFound<UpcomingEmailResponse>();
                var was = a.EmailAtUtc!.Value;
                a.EmailAtUtc = null;
                a.DateUpdated = now;
                a.UpdatedBy = adminUserId.ToString(CultureInfo.InvariantCulture);
                unitOfWork.Update(a);
                await unitOfWork.SaveChangesAsync(cancellationToken);
                await auditLogService.LogAsync(adminUserId, AuditAction.ScheduledEmailCancelled, nameof(OrgAnnouncement),
                    $"AutVent cancelled the email for the announcement '{a.Title}' (it was due {Wat(was)}). The announcement itself stays.",
                    businessId: a.BusinessId, entityId: a.Id, cancellationToken: cancellationToken);
                return ApiResponse<UpcomingEmailResponse>.Ok(new UpcomingEmailResponse
                {
                    Ref = reference!, Job = "announcement", JobName = EmailJobs.Find("announcement")!.Name, Title = a.Title,
                    BusinessId = a.BusinessId, BusinessName = a.Business.BusinessName, SendAtUtc = Utc(was)
                }, "Email cancelled. The announcement stays.");
            }
            case "event-notice":
            {
                var e = await unitOfWork.Query<OrgEvent>().Include(x => x.Business)
                    .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted && x.NoticeAtUtc != null, cancellationToken);
                if (e is null) return NotFound<UpcomingEmailResponse>();
                var was = e.NoticeAtUtc!.Value;
                e.NoticeAtUtc = null;
                e.DateUpdated = now;
                e.UpdatedBy = adminUserId.ToString(CultureInfo.InvariantCulture);
                unitOfWork.Update(e);
                await unitOfWork.SaveChangesAsync(cancellationToken);
                await auditLogService.LogAsync(adminUserId, AuditAction.ScheduledEmailCancelled, nameof(OrgEvent),
                    $"AutVent cancelled the notice email for '{e.Title}' (it was due {Wat(was)}). The {Noun(e)} itself stays.",
                    businessId: e.BusinessId, entityId: e.Id, cancellationToken: cancellationToken);
                return ApiResponse<UpcomingEmailResponse>.Ok(new UpcomingEmailResponse
                {
                    Ref = reference!, Job = "event-notice", JobName = EmailJobs.Find("event-notice")!.Name, Title = e.Title,
                    BusinessId = e.BusinessId, BusinessName = e.Business.BusinessName, SendAtUtc = Utc(was)
                }, $"Notice cancelled. The {Noun(e)} stays.");
            }
            default:
                return ApiResponse<UpcomingEmailResponse>.Failed(StatusCodes.Status400BadRequest, "Can't cancel",
                    [new ApiError("NotCancellable", "Only a send time someone picked can be cancelled. Pause the job to hold automatic emails.")]);
        }
    }

    // ── Held emails ──────────────────────────────────────────────────────────

    public async Task<ApiResponse<HeldEmailPageResponse>> GetHeldAsync(HeldEmailQuery query, CancellationToken cancellationToken = default)
    {
        var rows = unitOfWork.Query<HeldEmail>().Where(x => !x.IsDeleted);
        switch (query.Status?.Trim().ToLowerInvariant())
        {
            case "released": rows = rows.Where(x => x.Status == HeldEmailStatus.Released); break;
            case "discarded": rows = rows.Where(x => x.Status == HeldEmailStatus.Discarded); break;
            case "all": break;
            default: rows = rows.Where(x => x.Status == HeldEmailStatus.Held); break;
        }
        if (!string.IsNullOrWhiteSpace(query.Job)) rows = rows.Where(x => x.JobKey == query.Job.Trim());
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLower();
            rows = rows.Where(x => x.ToEmail.ToLower().Contains(search) || x.Subject.ToLower().Contains(search));
        }

        var total = await rows.CountAsync(cancellationToken);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);
        var pageNumber = Math.Max(1, query.PageNumber);
        var items = await rows.OrderByDescending(x => x.HeldAtUtc).ThenByDescending(x => x.Id)
            .Skip((pageNumber - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);

        var businessIds = items.Where(x => x.BusinessId != null).Select(x => x.BusinessId!.Value).Distinct().ToList();
        var businessNames = await unitOfWork.Query<Business>().Where(b => businessIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.BusinessName, cancellationToken);
        var admins = await AdminNamesAsync(items.Where(x => x.DecidedByUserId != null).Select(x => x.DecidedByUserId!.Value), cancellationToken);
        var heldByJob = await unitOfWork.Query<HeldEmail>()
            .Where(x => !x.IsDeleted && x.Status == HeldEmailStatus.Held)
            .GroupBy(x => x.JobKey)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

        return ApiResponse<HeldEmailPageResponse>.Ok(new HeldEmailPageResponse
        {
            Items = items.Select(x => new HeldEmailResponse
            {
                Id = x.Id,
                Job = x.JobKey,
                JobName = EmailJobs.Find(x.JobKey)?.Name ?? x.JobKey,
                Kind = x.Kind,
                ToEmail = x.ToEmail,
                Subject = x.Subject,
                BusinessId = x.BusinessId,
                BusinessName = x.BusinessId is { } b ? businessNames.GetValueOrDefault(b) : null,
                HeldAtUtc = Utc(x.HeldAtUtc),
                Status = x.Status.ToString(),
                DecidedAtUtc = x.DecidedAtUtc is { } d ? Utc(d) : null,
                DecidedBy = x.DecidedByUserId is { } u ? admins.GetValueOrDefault(u, "An admin") : null
            }).ToList(),
            TotalCount = total,
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalPages = (int)Math.Ceiling(total / (double)pageSize),
            HeldByJob = heldByJob
        });
    }

    public async Task<ApiResponse<EmailPreviewResponse>> PreviewHeldAsync(long id, CancellationToken cancellationToken = default)
    {
        var held = await unitOfWork.Query<HeldEmail>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (held is null) return NotFound<EmailPreviewResponse>();
        var variables = EmailPreviewRenderer.Values(held.VariablesJson);
        return ApiResponse<EmailPreviewResponse>.Ok(new EmailPreviewResponse
        {
            Recipients = [new EmailPreviewRecipient
            {
                ToEmail = held.ToEmail,
                Name = System.Net.WebUtility.HtmlDecode(variables.GetValueOrDefault("fullName", "")),
                Subject = held.Subject
            }],
            Total = 1,
            Subject = held.Subject,
            ToEmail = held.ToEmail,
            Html = await renderer.RenderAsync(held.TemplateAlias, variables, cancellationToken),
            Variables = variables
        });
    }

    public Task<ApiResponse<HeldEmailDecisionResponse>> ReleaseAsync(long adminUserId, HeldEmailDecisionRequest request, CancellationToken cancellationToken = default) =>
        DecideAsync(adminUserId, request, release: true, cancellationToken);

    public Task<ApiResponse<HeldEmailDecisionResponse>> DiscardAsync(long adminUserId, HeldEmailDecisionRequest request, CancellationToken cancellationToken = default) =>
        DecideAsync(adminUserId, request, release: false, cancellationToken);

    private async Task<ApiResponse<HeldEmailDecisionResponse>> DecideAsync(
        long adminUserId, HeldEmailDecisionRequest request, bool release, CancellationToken ct)
    {
        var rows = unitOfWork.Query<HeldEmail>().Where(x => !x.IsDeleted && x.Status == HeldEmailStatus.Held);
        var ids = request.Ids?.Distinct().ToList() ?? [];
        if (ids.Count > 0) rows = rows.Where(x => ids.Contains(x.Id));
        else if (request.Job == EmailJobs.All) { }
        else if (!string.IsNullOrWhiteSpace(request.Job) && EmailJobs.Find(request.Job) is not null) rows = rows.Where(x => x.JobKey == request.Job);
        else
            return ApiResponse<HeldEmailDecisionResponse>.Failed(StatusCodes.Status400BadRequest, "Nothing picked",
                [new ApiError("NothingPicked", "Pick the held emails, or a job (or \"all\").")]);

        var held = await rows.OrderBy(x => x.HeldAtUtc).ThenBy(x => x.Id).ToListAsync(ct);
        var now = DateTime.UtcNow;
        foreach (var email in held)
        {
            email.Status = release ? HeldEmailStatus.Released : HeldEmailStatus.Discarded;
            email.DecidedByUserId = adminUserId;
            email.DecidedAtUtc = now;
            email.DateUpdated = now;
            email.UpdatedBy = adminUserId.ToString(CultureInfo.InvariantCulture);
            unitOfWork.Update(email);
        }
        await unitOfWork.SaveChangesAsync(ct);

        if (release)
        {
            // Through the usual queue (paced under the provider's limit); the delivery log records each one.
            foreach (var email in held)
            {
                emailQueue.Enqueue(new EmailMessage
                {
                    To = email.ToEmail,
                    Subject = email.Subject,
                    TemplateAlias = email.TemplateAlias,
                    TemplateVariables = string.IsNullOrWhiteSpace(email.VariablesJson)
                        ? null
                        : EmailPreviewRenderer.Values(email.VariablesJson).ToDictionary(x => x.Key, x => (object)x.Value),
                    FromName = email.FromName,
                    ReplyTo = email.ReplyTo,
                    Kind = email.Kind,
                    BusinessId = email.BusinessId,
                    SkipPauseCheck = true
                });
            }
        }

        if (held.Count > 0)
        {
            var jobs = string.Join(", ", held.Select(x => EmailJobs.Find(x.JobKey)?.Name ?? x.JobKey).Distinct());
            await auditLogService.LogAsync(adminUserId, release ? AuditAction.HeldEmailsReleased : AuditAction.HeldEmailsDiscarded,
                nameof(HeldEmail),
                $"{(release ? "Released" : "Discarded")} {held.Count} held email{(held.Count == 1 ? "" : "s")} ({jobs}).",
                cancellationToken: ct);
        }

        var verb = release ? "sent on" : "discarded";
        return ApiResponse<HeldEmailDecisionResponse>.Ok(new HeldEmailDecisionResponse { Count = held.Count },
            held.Count == 1 ? $"1 email {verb}." : $"{held.Count} emails {verb}.");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private async Task<Dictionary<long, string>> AdminNamesAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return await unitOfWork.Query<User>().Where(u => list.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => string.IsNullOrWhiteSpace(u.FullName) ? u.EmailAddress : u.FullName, ct);
    }

    private static string? WorkspaceWarning(Business business)
    {
        if (business.IsDeleted) return "The workspace was deleted, so it won't send.";
        if (business.DateSuspended != null) return "The workspace is suspended, so it won't send.";
        if (!business.IsActive) return "The workspace is inactive, so it won't send.";
        return null;
    }

    /// <summary>The next Monday 8am WAT, in UTC; now, if it's Monday after 8am (this week's are still going out).</summary>
    private static DateTime NextMondayEightWatUtc(DateTime nowUtc)
    {
        var wat = nowUtc + WatOffset;
        var monday = wat.Date.AddDays(-(((int)wat.DayOfWeek + 6) % 7)).AddHours(8);
        if (wat >= monday && wat < monday.AddDays(1)) return nowUtc;
        if (wat >= monday) monday = monday.AddDays(7);
        return DateTime.SpecifyKind(monday - WatOffset, DateTimeKind.Utc);
    }

    private static string Noun(OrgEvent e) => e.Kind == OrgEventKind.Meeting ? "meeting" : "event";

    private static string Wat(DateTime utc) => (Utc(utc) + WatOffset).ToString("ddd d MMM, h:mm tt", Ng) + " WAT";

    private static string Money(decimal amount, string currency) =>
        (currency == "NGN" ? "₦" : currency + " ") + amount.ToString(amount % 1 == 0 ? "N0" : "N2", Ng);

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static ApiResponse<T> NotFound<T>() =>
        ApiResponse<T>.Failed(StatusCodes.Status404NotFound, "Not found",
            [new ApiError("NotFound", "That email isn't scheduled any more.")]);

    private static ApiResponse<T> UnknownJob<T>() =>
        ApiResponse<T>.Failed(StatusCodes.Status404NotFound, "Unknown job",
            [new ApiError("UnknownJob", "There's no automatic email job with that name.")]);
}
