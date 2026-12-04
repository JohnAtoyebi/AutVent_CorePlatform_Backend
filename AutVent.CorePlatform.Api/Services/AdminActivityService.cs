using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public interface IAdminActivityService
{
    Task<ApiResponse<ActivitySummaryResponse>> GetSummaryAsync(CancellationToken cancellationToken = default);
    Task<ApiResponse<EmailDeliveryPageResponse>> GetEmailsAsync(EmailDeliveryQuery query, CancellationToken cancellationToken = default);
    Task<ApiResponse<IReadOnlyCollection<ScheduledEmailResponse>>> GetScheduledEmailsAsync(int days, CancellationToken cancellationToken = default);
    Task<ApiResponse<PagedResponse<NewAccountResponse>>> GetAccountsAsync(NewAccountQuery query, CancellationToken cancellationToken = default);
    Task<ApiResponse<PagedResponse<ActivityEventResponse>>> GetFeedAsync(ActivityFeedQuery query, CancellationToken cancellationToken = default);
}

/// <summary>
/// What is happening across the platform, for the admin console: emails sent and failed,
/// emails waiting for their send time, new accounts and the audit trail. Read only.
/// </summary>
public sealed class AdminActivityService(IUnitOfWork unitOfWork, OrgEmailQueue emailQueue) : IAdminActivityService
{
    // The workspaces the email scheduler sends for (see OrgEmailScheduler).
    private static readonly List<OrganizationType> ScheduledOrgTypes =
        [OrganizationType.Church, OrganizationType.Ngo, OrganizationType.Association, OrganizationType.Company];

    private static readonly List<OrganizationType> AnnouncementOrgTypes =
        [OrganizationType.Church, OrganizationType.Ngo, OrganizationType.Association];

    // ── Summary ───────────────────────────────────────────────────────────────

    public async Task<ApiResponse<ActivitySummaryResponse>> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var day = await WindowAsync(now.AddHours(-24), cancellationToken);
        var week = await WindowAsync(now.AddDays(-7), cancellationToken);

        var emails = unitOfWork.Query<EmailDelivery>().Where(x => !x.IsDeleted);
        var lastSent = await emails.Where(x => x.Status == EmailDeliveryStatus.Sent)
            .MaxAsync(x => (DateTime?)x.AttemptedAtUtc, cancellationToken);
        var lastFailed = await emails.Where(x => x.Status == EmailDeliveryStatus.Failed)
            .MaxAsync(x => (DateTime?)x.AttemptedAtUtc, cancellationToken);

        var weekAgo = now.AddDays(-7);
        var topFailures = await emails
            .Where(x => x.Status != EmailDeliveryStatus.Sent && x.AttemptedAtUtc >= weekAgo)
            .GroupBy(x => x.Kind)
            .Select(g => new EmailKindCountResponse { Kind = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .Take(5)
            .ToListAsync(cancellationToken);

        var scheduled = await ScheduledAsync(now, now.AddYears(5), includeAutomatic: false, cancellationToken);

        return ApiResponse<ActivitySummaryResponse>.Ok(new ActivitySummaryResponse
        {
            Last24Hours = day,
            Last7Days = week,
            ScheduledEmails = scheduled.Count,
            NextScheduledAtUtc = scheduled.Where(x => !x.Overdue).Select(x => (DateTime?)x.SendAtUtc).Min(),
            QueuedEmails = emailQueue.Pending,
            LastEmailSentAtUtc = lastSent,
            LastEmailFailedAtUtc = lastFailed,
            TopFailures = topFailures
        });
    }

    private async Task<ActivityWindowResponse> WindowAsync(DateTime since, CancellationToken ct)
    {
        var users = unitOfWork.Query<User>().Where(x => !x.IsDeleted && x.DateCreated >= since);
        var emails = unitOfWork.Query<EmailDelivery>().Where(x => !x.IsDeleted && x.AttemptedAtUtc >= since);
        var byStatus = await emails.GroupBy(x => x.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, ct);

        return new ActivityWindowResponse
        {
            AccountsCreated = await users.CountAsync(ct),
            AccountsVerified = await users.CountAsync(x => x.IsEmailVerified, ct),
            WorkspacesCreated = await unitOfWork.Query<Business>().CountAsync(x => !x.IsDeleted && x.DateCreated >= since, ct),
            EmailsSent = byStatus.GetValueOrDefault(EmailDeliveryStatus.Sent),
            EmailsFailed = byStatus.GetValueOrDefault(EmailDeliveryStatus.Failed),
            EmailsSkipped = byStatus.GetValueOrDefault(EmailDeliveryStatus.Skipped),
            SignIns = await unitOfWork.Query<AuditLog>()
                .CountAsync(x => x.Action == AuditAction.UserSignedIn && x.DateCreated >= since, ct)
        };
    }

    // ── Emails sent ───────────────────────────────────────────────────────────

    public async Task<ApiResponse<EmailDeliveryPageResponse>> GetEmailsAsync(EmailDeliveryQuery query, CancellationToken cancellationToken = default)
    {
        var rows = unitOfWork.Query<EmailDelivery>().Where(x => !x.IsDeleted);

        if (query.Status.HasValue) rows = rows.Where(x => x.Status == query.Status.Value);
        if (!string.IsNullOrWhiteSpace(query.Kind)) rows = rows.Where(x => x.Kind == query.Kind.Trim());
        if (query.BusinessId.HasValue) rows = rows.Where(x => x.BusinessId == query.BusinessId.Value);
        if (query.From.HasValue) rows = rows.Where(x => x.AttemptedAtUtc >= AsUtc(query.From.Value));
        if (query.To.HasValue) rows = rows.Where(x => x.AttemptedAtUtc < AsUtc(query.To.Value));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLower();
            var matchingBusinesses = unitOfWork.Query<Business>()
                .Where(b => b.BusinessName.ToLower().Contains(search))
                .Select(b => (long?)b.Id);
            rows = rows.Where(x =>
                x.ToEmail.ToLower().Contains(search) ||
                x.Subject.ToLower().Contains(search) ||
                matchingBusinesses.Contains(x.BusinessId));
        }

        var total = await rows.CountAsync(cancellationToken);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);
        var pageNumber = Math.Max(1, query.PageNumber);

        var items = await rows
            .OrderByDescending(x => x.AttemptedAtUtc).ThenByDescending(x => x.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var names = await BusinessNamesAsync(items.Where(x => x.BusinessId.HasValue).Select(x => x.BusinessId!.Value), cancellationToken);
        var kinds = await unitOfWork.Query<EmailDelivery>()
            .Select(x => x.Kind).Distinct().OrderBy(x => x).ToListAsync(cancellationToken);

        return ApiResponse<EmailDeliveryPageResponse>.Ok(new EmailDeliveryPageResponse
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)pageSize),
            Kinds = kinds,
            Items = items.Select(x => new EmailDeliveryResponse
            {
                Id = x.Id,
                Kind = x.Kind,
                ToEmail = x.ToEmail,
                DeliveredTo = x.DeliveredTo,
                Subject = x.Subject,
                BusinessId = x.BusinessId,
                BusinessName = x.BusinessId.HasValue ? names.GetValueOrDefault(x.BusinessId.Value) : null,
                Status = x.Status.ToString(),
                Error = x.Error,
                ProviderMessageId = x.ProviderMessageId,
                AttemptedAtUtc = Utc(x.AttemptedAtUtc)
            }).ToList()
        });
    }

    // ── Emails scheduled ──────────────────────────────────────────────────────

    public async Task<ApiResponse<IReadOnlyCollection<ScheduledEmailResponse>>> GetScheduledEmailsAsync(int days, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var until = now.AddDays(Math.Clamp(days, 1, 90));
        var items = await ScheduledAsync(now, until, includeAutomatic: true, cancellationToken);
        return ApiResponse<IReadOnlyCollection<ScheduledEmailResponse>>.Ok(items);
    }

    /// <summary>
    /// Event notices and announcement emails with a send time, plus (optionally) the automatic
    /// day-before reminders for upcoming events. Mirrors the rules in OrgEmailScheduler.
    /// </summary>
    private async Task<List<ScheduledEmailResponse>> ScheduledAsync(
        DateTime now, DateTime until, bool includeAutomatic, CancellationToken ct)
    {
        var result = new List<ScheduledEmailResponse>();

        var notices = await unitOfWork.Query<OrgEvent>()
            .Include(e => e.Business)
            .Where(e => !e.IsDeleted && e.NoticeAtUtc != null && e.NoticeAtUtc < until)
            .ToListAsync(ct);
        foreach (var e in notices)
        {
            var settings = OrgEmailSettings.Parse(e.Business.MemberEmailSettingsJson);
            result.Add(new ScheduledEmailResponse
            {
                Kind = "event-notice",
                RecordId = e.Id,
                Title = e.Title,
                BusinessId = e.BusinessId,
                BusinessName = e.Business.BusinessName,
                SendAtUtc = Utc(e.NoticeAtUtc!.Value),
                EventStartsAtUtc = Utc(e.StartsAtUtc),
                Overdue = e.NoticeAtUtc < now.AddMinutes(-10),
                Warning = WorkspaceWarning(e.Business)
                    ?? (!settings.EventNotices ? "Event notices are turned off for this workspace." : null)
                    ?? (e.Status != OrgEventStatus.Scheduled ? $"The event is {e.Status.ToString().ToLower()}, so it won't send." : null)
                    ?? (e.StartsAtUtc <= e.NoticeAtUtc ? "Send time is after the event starts, so it won't send." : null)
            });
        }

        var announcements = await unitOfWork.Query<OrgAnnouncement>()
            .Include(a => a.Business)
            .Where(a => !a.IsDeleted && a.EmailAtUtc != null && a.EmailAtUtc < until)
            .ToListAsync(ct);
        foreach (var a in announcements)
        {
            result.Add(new ScheduledEmailResponse
            {
                Kind = "announcement",
                RecordId = a.Id,
                Title = a.Title,
                BusinessId = a.BusinessId,
                BusinessName = a.Business.BusinessName,
                SendAtUtc = Utc(a.EmailAtUtc!.Value),
                Overdue = a.EmailAtUtc < now.AddMinutes(-10),
                Warning = WorkspaceWarning(a.Business)
                    ?? (!AnnouncementOrgTypes.Contains(a.Business.OrganizationType) ? "Only churches, NGOs and associations email announcements." : null)
                    ?? (a.Status != OrgAnnouncementStatus.Published ? $"The announcement is {a.Status.ToString().ToLower()}, so it won't send." : null)
            });
        }

        if (includeAutomatic)
        {
            // Reminders go out from 24 hours before the start, but not for events created in the 12 hours before that.
            var upcoming = await unitOfWork.Query<OrgEvent>()
                .Include(e => e.Business)
                .Where(e => !e.IsDeleted && e.Status == OrgEventStatus.Scheduled
                            && e.StartsAtUtc > now && e.StartsAtUtc < until.AddHours(24)
                            && ScheduledOrgTypes.Contains(e.Business.OrganizationType))
                .ToListAsync(ct);
            var ids = upcoming.Select(e => e.Id).ToList();
            var reminded = (await unitOfWork.Query<OrgEmailLog>()
                .Where(l => l.Kind == "event-reminder" && ids.Contains(l.EntityId) && !l.IsDeleted)
                .Select(l => l.EntityId)
                .Distinct()
                .ToListAsync(ct)).ToHashSet();

            foreach (var e in upcoming)
            {
                if (reminded.Contains(e.Id)) continue;
                var created = Utc(e.DateCreated);
                var starts = Utc(e.StartsAtUtc);
                var sendAt = new[] { starts.AddHours(-24), created.AddHours(12) }.Max();
                if (sendAt >= starts || sendAt >= until) continue;

                var settings = OrgEmailSettings.Parse(e.Business.MemberEmailSettingsJson);
                result.Add(new ScheduledEmailResponse
                {
                    Kind = "event-reminder",
                    Automatic = true,
                    RecordId = e.Id,
                    Title = e.Title,
                    BusinessId = e.BusinessId,
                    BusinessName = e.Business.BusinessName,
                    // The scheduler runs every 5 minutes, so "now" means the next run.
                    SendAtUtc = sendAt < now ? now : sendAt,
                    EventStartsAtUtc = starts,
                    Warning = WorkspaceWarning(e.Business)
                        ?? (!settings.EventReminders ? "Event reminders are turned off for this workspace." : null)
                });
            }
        }

        return result.OrderBy(x => x.SendAtUtc).ToList();
    }

    private static string? WorkspaceWarning(Business business)
    {
        if (business.IsDeleted) return "The workspace was deleted, so it won't send.";
        if (business.DateSuspended != null) return "The workspace is suspended, so it won't send.";
        if (!business.IsActive) return "The workspace is inactive, so it won't send.";
        if (!ScheduledOrgTypes.Contains(business.OrganizationType)) return "Scheduled emails only go out for organizations.";
        return null;
    }

    // ── Accounts created ──────────────────────────────────────────────────────

    public async Task<ApiResponse<PagedResponse<NewAccountResponse>>> GetAccountsAsync(NewAccountQuery query, CancellationToken cancellationToken = default)
    {
        var rows = unitOfWork.Query<User>().Where(x => !x.IsDeleted);

        switch (query.State?.Trim().ToLowerInvariant())
        {
            case "unverified":
                rows = rows.Where(x => !x.IsEmailVerified && x.DateSuspended == null && !x.IsActive);
                break;
            case "verified":
                rows = rows.Where(x => x.IsActive);
                break;
            case "suspended":
                rows = rows.Where(x => !x.IsActive && (x.IsEmailVerified || x.DateSuspended != null));
                break;
        }
        if (query.From.HasValue) rows = rows.Where(x => x.DateCreated >= AsUtc(query.From.Value));
        if (query.To.HasValue) rows = rows.Where(x => x.DateCreated < AsUtc(query.To.Value));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLower();
            rows = rows.Where(x =>
                x.FullName.ToLower().Contains(search) ||
                x.EmailAddress.ToLower().Contains(search) ||
                x.PhoneNumber.Contains(search));
        }

        var total = await rows.CountAsync(cancellationToken);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);
        var pageNumber = Math.Max(1, query.PageNumber);

        var users = await rows
            .OrderByDescending(x => x.DateCreated).ThenByDescending(x => x.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new
            {
                x.Id, x.FullName, x.EmailAddress, x.PhoneNumber, x.DateCreated,
                x.IsActive, x.IsEmailVerified, x.DateSuspended
            })
            .ToListAsync(cancellationToken);

        var userIds = users.Select(x => x.Id).ToList();
        var emails = users.Select(x => x.EmailAddress.ToLower()).ToList();

        var workspaces = (await unitOfWork.Query<Business>()
                .Where(b => userIds.Contains(b.UserId) && !b.IsDeleted)
                .Select(b => new { b.UserId, b.Id, b.BusinessName, b.OrganizationType })
                .ToListAsync(cancellationToken))
            .ToLookup(b => b.UserId);

        var lastSignIns = await unitOfWork.Query<AuditLog>()
            .Where(a => a.Action == AuditAction.UserSignedIn && userIds.Contains(a.UserId))
            .GroupBy(a => a.UserId)
            .Select(g => new { UserId = g.Key, Last = g.Max(a => a.DateCreated) })
            .ToDictionaryAsync(x => x.UserId, x => x.Last, cancellationToken);

        // Latest row per address: ids grow with time, so the max id is the last attempt.
        var lastIds = await unitOfWork.Query<EmailDelivery>()
            .Where(e => !e.IsDeleted && emails.Contains(e.ToEmail.ToLower()))
            .GroupBy(e => e.ToEmail.ToLower())
            .Select(g => g.Max(e => e.Id))
            .ToListAsync(cancellationToken);
        var recentEmails = await unitOfWork.Query<EmailDelivery>()
            .Where(e => lastIds.Contains(e.Id))
            .ToListAsync(cancellationToken);
        var lastEmail = recentEmails.ToDictionary(e => e.ToEmail.ToLower());

        var items = users.Select(u =>
        {
            lastEmail.TryGetValue(u.EmailAddress.ToLower(), out var mail);
            return new NewAccountResponse
            {
                UserId = u.Id,
                FullName = u.FullName,
                EmailAddress = u.EmailAddress,
                PhoneNumber = string.IsNullOrWhiteSpace(u.PhoneNumber) ? null : u.PhoneNumber,
                CreatedAtUtc = Utc(u.DateCreated),
                State = u.IsActive ? "Active"
                    : !u.IsEmailVerified && u.DateSuspended == null ? "Unverified"
                    : "Suspended",
                Workspaces = workspaces[u.Id].Select(b => new AccountWorkspaceResponse
                {
                    Id = b.Id,
                    Name = b.BusinessName,
                    OrganizationType = b.OrganizationType.ToString()
                }).ToList(),
                LastSignInAtUtc = lastSignIns.TryGetValue(u.Id, out var signedIn) ? Utc(signedIn) : null,
                LastEmail = mail is null ? null : new AccountLastEmailResponse
                {
                    Kind = mail.Kind,
                    Status = mail.Status.ToString(),
                    Error = mail.Error,
                    AttemptedAtUtc = Utc(mail.AttemptedAtUtc)
                }
            };
        }).ToList();

        return ApiResponse<PagedResponse<NewAccountResponse>>.Ok(new PagedResponse<NewAccountResponse>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)pageSize),
            Items = items
        });
    }

    // ── Everything else: the audit trail ──────────────────────────────────────

    public async Task<ApiResponse<PagedResponse<ActivityEventResponse>>> GetFeedAsync(ActivityFeedQuery query, CancellationToken cancellationToken = default)
    {
        var rows = unitOfWork.Query<AuditLog>().Where(x => !x.IsDeleted);

        if (query.Action.HasValue) rows = rows.Where(x => x.Action == query.Action.Value);
        if (query.BusinessId.HasValue) rows = rows.Where(x => x.BusinessId == query.BusinessId.Value);
        if (query.From.HasValue) rows = rows.Where(x => x.DateCreated >= AsUtc(query.From.Value));
        if (query.To.HasValue) rows = rows.Where(x => x.DateCreated < AsUtc(query.To.Value));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLower();
            rows = rows.Where(x =>
                x.Description.ToLower().Contains(search) ||
                x.User.FullName.ToLower().Contains(search) ||
                x.User.EmailAddress.ToLower().Contains(search) ||
                (x.Business != null && x.Business.BusinessName.ToLower().Contains(search)));
        }

        var total = await rows.CountAsync(cancellationToken);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);
        var pageNumber = Math.Max(1, query.PageNumber);

        var items = await rows
            .OrderByDescending(x => x.DateCreated).ThenByDescending(x => x.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new
            {
                x.Id, x.Action, x.Description, x.EntityType, x.EntityId, x.UserId,
                UserName = x.User.FullName,
                UserEmail = x.User.EmailAddress,
                x.BusinessId,
                BusinessName = x.Business != null ? x.Business.BusinessName : null,
                x.DateCreated
            })
            .ToListAsync(cancellationToken);

        return ApiResponse<PagedResponse<ActivityEventResponse>>.Ok(new PagedResponse<ActivityEventResponse>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)pageSize),
            Items = items.Select(x => new ActivityEventResponse
            {
                Id = x.Id,
                Action = x.Action.ToString(),
                Description = x.Description,
                EntityType = x.EntityType,
                EntityId = x.EntityId,
                UserId = x.UserId,
                UserName = x.UserName,
                UserEmail = x.UserEmail,
                BusinessId = x.BusinessId,
                BusinessName = x.BusinessName,
                TimestampUtc = Utc(x.DateCreated)
            }).ToList()
        });
    }

    // ── helpers ───────────────────────────────────────────────────────────────

    private async Task<Dictionary<long, string>> BusinessNamesAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return await unitOfWork.Query<Business>()
            .Where(b => list.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.BusinessName, ct);
    }

    /// <summary>Stored times are UTC; mark them so the JSON carries a "Z".</summary>
    private static DateTime Utc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static DateTime AsUtc(DateTime value) =>
        value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
