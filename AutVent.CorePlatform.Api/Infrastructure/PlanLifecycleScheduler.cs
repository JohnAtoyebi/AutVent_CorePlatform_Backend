using System.Net;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Api.Services;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Infrastructure;

/// <summary>
/// Every hour: starts plans that were queued to begin when the previous one ended (downgrades), and
/// emails owners 7 days and 1 day before a paid plan ends. Nothing renews by itself, so the reminder is
/// how they keep their plan. RenewalReminderDays makes each reminder go once.
/// </summary>
public sealed class PlanLifecycleScheduler(
    IServiceScopeFactory scopeFactory,
    ILogger<PlanLifecycleScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    private static readonly int[] ReminderDays = [7, 1];
    private const string SystemActor = "system";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the app finish starting (and migrating) first.
        await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken);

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
                logger.LogError(ex, "Plan lifecycle run failed.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var now = DateTime.UtcNow;

        var started = await PlanChange.StartDueAsync(db, now, cancellationToken);
        if (started > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Started {Count} queued plan(s).", started);
        }

        await SendRemindersAsync(scope.ServiceProvider, db, now, cancellationToken);
    }

    /// <summary>The "your plan ends on ..." email, <paramref name="daysBefore"/> days before the plan ends.</summary>
    public static EmailMessage RenewalReminder(
        string toEmail, string? fullName, string businessName, string planName, long businessId,
        DateTime planEndUtc, int daysBefore, string template, string billingUrl, DateTime now)
    {
        var endText = planEndUtc.ToString("d MMMM yyyy");
        var subject = daysBefore == 1
            ? $"Your {planName} plan ends tomorrow"
            : $"Your {planName} plan ends on {endText}";
        var body =
            $"{businessName}'s {planName} plan ends on {endText}. Plans don't renew by themselves, so pay for the next period to keep it.\n\n"
            + $"Renew here: {billingUrl}\n\n"
            + $"If it isn't renewed, you get {PlanLimits.GracePeriod.Days} more days, then the workspace moves to Starter's limits. "
            + "Nothing is deleted and your virtual accounts keep receiving money, but you can't add more, and team members beyond Starter's limit can't sign in until you renew.";
        var first = fullName?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "there";
        return new EmailMessage
        {
            To = toEmail,
            Subject = subject,
            TemplateAlias = template,
            Kind = "plan-renewal-reminder",
            BusinessId = businessId,
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = WebUtility.HtmlEncode(first),
                ["organizationName"] = "AutVent",
                ["year"] = now.Year,
                ["title"] = WebUtility.HtmlEncode(subject),
                ["bodyHtml"] = WebUtility.HtmlEncode(body).Replace("\n", "<br />"),
            },
        };
    }

    /// <summary>The billing page an owner renews on.</summary>
    public static string BillingUrl(string? frontendBaseUrl) =>
        (string.IsNullOrWhiteSpace(frontendBaseUrl) ? "https://www.autvent.com" : frontendBaseUrl.TrimEnd('/')) + "/billing";

    /// <summary>Days before the end a reminder goes: the 7-day one, then the 1-day one.</summary>
    public static IReadOnlyList<int> RenewalReminderDays => ReminderDays;

    private static async Task SendRemindersAsync(IServiceProvider services, IUnitOfWork db, DateTime now, CancellationToken ct)
    {
        var template = services.GetRequiredService<IOptions<EmailOptions>>().Value.Resend.Templates.OrgAnnouncement;
        if (string.IsNullOrWhiteSpace(template)) return;
        var queue = services.GetRequiredService<IOrgEmailQueue>();
        var baseUrl = services.GetRequiredService<IOptions<AppOptions>>().Value.FrontendBaseUrl;
        var billingUrl = BillingUrl(baseUrl);

        var horizon = now.AddDays(ReminderDays.Max());
        var ending = await db.Query<BusinessSubscription>()
            .Where(x => !x.IsDeleted && x.IsActive && x.Status == SubscriptionStatus.Active
                        && x.PlanEndDate > now && x.PlanEndDate <= horizon
                        && x.SubscriptionPlan.MonthlyPrice > 0
                        && x.Business.IsActive && !x.Business.IsDeleted && x.Business.DateSuspended == null)
            .Select(x => new
            {
                Subscription = x,
                PlanName = x.SubscriptionPlan.Name,
                x.Business.BusinessName,
                x.Business.UserId,
            })
            .ToListAsync(ct);
        if (ending.Count == 0) return;

        // A plan already queued to follow this one means they've sorted it: no reminder.
        var ids = ending.Select(x => x.Subscription.BusinessId).Distinct().ToList();
        var queued = (await db.Query<BusinessSubscription>()
            .Where(x => ids.Contains(x.BusinessId) && !x.IsDeleted && x.Status == SubscriptionStatus.Scheduled)
            .Select(x => x.BusinessId)
            .ToListAsync(ct)).ToHashSet();

        var ownerIds = ending.Select(x => x.UserId).Distinct().ToList();
        var owners = await db.Query<User>()
            .Where(u => ownerIds.Contains(u.Id) && !u.IsDeleted)
            .Select(u => new { u.Id, u.EmailAddress, u.FullName })
            .ToDictionaryAsync(u => u.Id, ct);

        foreach (var item in ending)
        {
            var sub = item.Subscription;
            if (queued.Contains(sub.BusinessId)) continue;

            var daysLeft = (sub.PlanEndDate!.Value - now).TotalDays;
            // The nearest reminder that is due and hasn't gone yet. One that comes due late just goes late: with half a day left only the 1-day one is sent.
            var due = ReminderDays.Where(d => daysLeft <= d && (sub.RenewalReminderDays is null || d < sub.RenewalReminderDays)).DefaultIfEmpty(0).Min();
            if (due == 0) continue;

            if (owners.TryGetValue(item.UserId, out var owner) && !string.IsNullOrWhiteSpace(owner.EmailAddress))
            {
                queue.Enqueue(RenewalReminder(owner.EmailAddress, owner.FullName, item.BusinessName, item.PlanName,
                    sub.BusinessId, sub.PlanEndDate.Value, due, template, billingUrl, now));
            }

            sub.RenewalReminderDays = due;
            sub.DateUpdated = now;
            sub.UpdatedBy = SystemActor;
            db.Update(sub);
        }

        await db.SaveChangesAsync(ct);
    }
}
