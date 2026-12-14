using System.Globalization;
using System.Net;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>
/// Builds and queues the automatic emails church, NGO and association workspaces
/// send to their people. Every send is written to OrgEmailLog so scheduled
/// reminders never repeat. All values are HTML-encoded here because the Resend
/// templates render variables unescaped.
/// </summary>
public interface IOrgEmailService
{
    Task WelcomeAsync(Business business, OrgPerson person, CancellationToken cancellationToken = default);

    /// <param name="ignoreSettings">Send even when the workspace turned receipts off or isn't an org type (join-link fees).</param>
    Task PaymentReceiptAsync(Business business, OrgLedgerEntry entry, CancellationToken cancellationToken = default, bool ignoreSettings = false);

    Task DuesReminderAsync(Business business, OrgLedgerEntry entry, CancellationToken cancellationToken = default);

    /// <summary>One reminder for all a member owes; <paramref name="reminding"/> are the entries due a reminder now.</summary>
    Task DuesReminderAsync(Business business, IReadOnlyList<OrgLedgerEntry> reminding, CancellationToken cancellationToken = default);

    Task EventNoticeAsync(Business business, OrgEvent orgEvent, bool isReminder, CancellationToken cancellationToken = default);

    /// <summary>Tells everyone on the event's list about a change (time, meeting link).</summary>
    Task EventUpdatedAsync(Business business, OrgEvent orgEvent, CancellationToken cancellationToken = default);

    Task VolunteerDutyAsync(Business business, OrgEvent orgEvent, OrgPerson person, string? duty, bool isReminder, CancellationToken cancellationToken = default);

    Task<int> AnnouncementAsync(Business business, OrgAnnouncement announcement, CancellationToken cancellationToken = default);

    /// <summary>Receipt to someone who gave through a donation link. They needn't be on the people list.</summary>
    /// <param name="amountPaid">When one payment covered several entries: the whole amount, paid now.</param>
    /// <param name="paymentReference">The payment's own reference, when the entry kept its dues period reference.</param>
    Task DonationReceiptAsync(Business business, OrgLedgerEntry entry, string donorName, string donorEmail, string linkTitle, CancellationToken cancellationToken = default, string kind = "donation", decimal? amountPaid = null, string? paymentReference = null);

    /// <summary>Tells a person they've been added to a programme (or another group), with their role in it.</summary>
    Task ProgrammeAssignedAsync(Business business, OrgUnit unit, OrgPerson person, string? roleLabel, CancellationToken cancellationToken = default);

    Task WeeklySummaryAsync(Business business, DateTime weekStartWat, CancellationToken cancellationToken = default);
}

public sealed class OrgEmailService(
    IUnitOfWork unitOfWork,
    IOrgEmailQueue queue,
    IOptions<EmailOptions> emailOptions,
    IOptions<AppOptions> appOptions,
    IConfiguration configuration) : IOrgEmailService
{
    private const string SystemActor = "system";
    private static readonly CultureInfo Ng = CultureInfo.GetCultureInfo("en-NG");

    /// <summary>West Africa Time (UTC+1, no daylight saving): what members read times in.</summary>
    public static DateTime ToWat(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).AddHours(1);

    public static bool IsOrgWorkspace(Business business) =>
        business.OrganizationType is OrganizationType.Church or OrganizationType.Ngo or OrganizationType.Association;

    private ResendTemplates Templates => emailOptions.Value.Resend.Templates;

    // ---- member emails -------------------------------------------------------------

    public async Task WelcomeAsync(Business business, OrgPerson person, CancellationToken cancellationToken = default)
    {
        if (!IsOrgWorkspace(business) || !OrgEmailSettings.Parse(business.MemberEmailSettingsJson).Welcome) return;
        if (!HasEmail(person) || person.Status != OrgRecordStatus.Active) return;
        if (await AlreadySentAsync(business.Id, "welcome", person.Id, cancellationToken)) return;

        var message = WelcomeMessage(business, person.Role);
        if (message is null) return;

        await SendAsync(business, person, "welcome", person.Id, Templates.OrgMemberWelcome,
            $"Welcome to {business.BusinessName}",
            new Dictionary<string, object> { ["welcomeMessage"] = Encode(message) },
            cancellationToken);
    }

    public async Task PaymentReceiptAsync(Business business, OrgLedgerEntry entry, CancellationToken cancellationToken = default, bool ignoreSettings = false)
    {
        if (!ignoreSettings && (!IsOrgWorkspace(business) || !OrgEmailSettings.Parse(business.MemberEmailSettingsJson).PaymentReceipts)) return;
        if (entry.Status != OrgLedgerEntryStatus.Recorded || !IsIncoming(entry.EntryType) || entry.PersonId is null) return;
        if (await AlreadySentAsync(business.Id, "payment-receipt", entry.Id, cancellationToken)) return;

        var person = await FindPersonAsync(entry.PersonId.Value, cancellationToken);
        if (person is null || !HasEmail(person)) return;

        var label = PaymentLabel(business, entry.EntryType);
        await SendAsync(business, person, "payment-receipt", entry.Id, Templates.OrgPaymentReceipt,
            $"Receipt: {label} to {business.BusinessName}",
            new Dictionary<string, object>
            {
                ["paymentLabel"] = Encode(label),
                ["paymentLabelLower"] = Encode(label.ToLowerInvariant()),
                ["amount"] = Encode(FormatMoney(entry.Amount, entry.Currency)),
                ["paidOn"] = Encode(FormatDate(entry.OccurredAtUtc)),
                ["reference"] = Encode(string.IsNullOrWhiteSpace(entry.Reference) ? "-" : entry.Reference!)
            },
            cancellationToken);
    }

    public async Task DonationReceiptAsync(
        Business business, OrgLedgerEntry entry, string donorName, string donorEmail, string linkTitle,
        CancellationToken cancellationToken = default, string kind = "donation", decimal? amountPaid = null, string? paymentReference = null)
    {
        if (string.IsNullOrWhiteSpace(donorEmail)) return;
        if (await AlreadySentAsync(business.Id, "payment-receipt", entry.Id, cancellationToken)) return;

        // Not saved: just carries the donor's name and address to the template.
        var donor = new OrgPerson { Id = entry.PersonId ?? 0, FullName = donorName, Email = donorEmail.Trim() };
        await SendAsync(business, donor, "payment-receipt", entry.Id, Templates.OrgPaymentReceipt,
            kind switch
            {
                "dues" => $"Receipt: your dues to {business.BusinessName}",
                "contribution" => $"Receipt: your contribution to {business.BusinessName}",
                _ => $"Thank you: your donation to {business.BusinessName}"
            },
            new Dictionary<string, object>
            {
                ["paymentLabel"] = Encode($"{char.ToUpperInvariant(kind[0])}{kind[1..]}: {linkTitle}"),
                ["paymentLabelLower"] = Encode(kind),
                ["amount"] = Encode(FormatMoney(amountPaid ?? entry.Amount, entry.Currency)),
                ["paidOn"] = Encode(FormatDate(amountPaid is null ? entry.OccurredAtUtc : DateTime.UtcNow)),
                ["reference"] = Encode(paymentReference ?? (string.IsNullOrWhiteSpace(entry.Reference) ? "-" : entry.Reference!))
            },
            cancellationToken);
    }

    public Task DuesReminderAsync(Business business, OrgLedgerEntry entry, CancellationToken cancellationToken = default) =>
        DuesReminderAsync(business, [entry], cancellationToken);

    /// <summary>
    /// One reminder for everything a member owes of one kind (dues or contributions): the total, each
    /// period, and their own pay link. <paramref name="reminding"/> are the entries whose turn it is;
    /// each is logged, so every entry still gets at most its own number of reminders.
    /// </summary>
    public async Task DuesReminderAsync(Business business, IReadOnlyList<OrgLedgerEntry> reminding, CancellationToken cancellationToken = default)
    {
        if (!IsOrgWorkspace(business) || !OrgEmailSettings.Parse(business.MemberEmailSettingsJson).DuesReminders) return;
        var first = reminding.FirstOrDefault(e => e.Status == OrgLedgerEntryStatus.Pending && IsDuesLike(e.EntryType) && e.PersonId is not null);
        if (first is null) return;

        var person = await FindPersonAsync(first.PersonId!.Value, cancellationToken);
        if (person is null || !HasEmail(person)) return;

        var owed = await unitOfWork.Query<OrgLedgerEntry>()
            .Where(e => e.BusinessId == business.Id && !e.IsDeleted && e.Status == OrgLedgerEntryStatus.Pending
                        && e.PersonId == person.Id && e.EntryType == first.EntryType && e.Currency == first.Currency)
            .OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.Id)
            .ToListAsync(cancellationToken);
        if (owed.Count == 0) return;

        var label = PaymentLabel(business, first.EntryType);
        var total = FormatMoney(DuesOwed.Total(owed), first.Currency);
        var payLink = await MemberPayLinkAsync(business, first, person.Id, cancellationToken);
        var bankNote = await PaymentNoteAsync(business, cancellationToken);

        // The template renders paymentNote unescaped: what's owed, a pay button, then the bank transfer option.
        var breakdown = owed.Count == 1
            ? string.Empty
            : $"That's {owed.Count} periods: " +
              Encode(string.Join(", ", owed.Select(e => $"{DuesOwed.Label(e)} ({FormatMoney(e.Amount, e.Currency)})"))) +
              ".<br /><br />";
        var partNote = owed.Count == 1
            ? string.Empty
            : Encode($"Can't pay it all now? You can pay part of it, from {FormatMoney(DuesOwed.Minimum(owed), first.Currency)}: " +
                     "it clears your oldest dues first. ");
        var paymentNote = breakdown + (payLink is null
            ? Encode(bankNote)
            : $"<a href=\"{Encode(payLink)}\" style=\"display:inline-block;background:#1f5eff;color:#ffffff;" +
              "text-decoration:none;font-weight:600;padding:12px 22px;border-radius:8px\">" +
              $"Pay {Encode(total)} online</a><br /><br />" +
              partNote +
              Encode("The secure Paystack page marks your dues paid as soon as it goes through. ") +
              Encode(bankNote.StartsWith("You can pay by bank transfer", StringComparison.Ordinal)
                  ? bankNote.Replace("You can pay by bank transfer", "If you'd rather pay by bank transfer, send it", StringComparison.Ordinal)
                    + " and let us know, so we can mark it paid."
                  : "Any questions? Just reply to this email."));

        // Log every entry whose turn it was; SendAsync logs the first and saves.
        var turns = reminding.Where(e => e.Id != first.Id && owed.Any(o => o.Id == e.Id)).ToList();
        foreach (var other in turns)
        {
            await LogAsync(business.Id, "dues-reminder", other.Id, person.Id, person.Email!.Trim(), cancellationToken);
        }

        await SendAsync(business, person, "dues-reminder", first.Id, Templates.OrgDuesReminder,
            $"Reminder: your {label.ToLowerInvariant()} to {business.BusinessName}",
            new Dictionary<string, object>
            {
                ["duesLabelLower"] = Encode(label.ToLowerInvariant()),
                ["amount"] = Encode(total),
                ["dueSince"] = Encode(FormatDate(owed[0].OccurredAtUtc)),
                ["paymentNote"] = paymentNote,
                ["payLink"] = Encode(payLink ?? "")
            },
            cancellationToken);
    }

    /// <summary>
    /// This member's own link to pay this entry online: the organization's dues (or contributions)
    /// payment page, with a signed token that ties the payment to the entry. When the organization
    /// has no open link of that kind yet, one is made for it. Null when links can't be built here.
    /// </summary>
    private async Task<string?> MemberPayLinkAsync(Business business, OrgLedgerEntry entry, long personId, CancellationToken cancellationToken)
    {
        var frontend = (appOptions.Value.FrontendBaseUrl ?? "").TrimEnd('/');
        var key = configuration["Jwt:Key"];
        if (frontend.Length == 0 || string.IsNullOrWhiteSpace(key)) return null;
        if (entry.EntryType is not (OrgLedgerEntryType.Dues or OrgLedgerEntryType.Contribution)) return null;

        var now = DateTime.UtcNow;
        var links = await unitOfWork.Query<OrgDonationLink>()
            .Where(l => l.BusinessId == business.Id && !l.IsDeleted && l.IsActive && l.EntryType == entry.EntryType
                        && (l.ExpiresAtUtc == null || l.ExpiresAtUtc > now))
            .OrderBy(l => l.UnitId == null ? 0 : 1)
            .ThenBy(l => l.FixedAmount == null || l.FixedAmount == entry.Amount ? 0 : 1)
            .ThenByDescending(l => l.Id)
            .Select(l => new { l.Token, l.UnitId })
            .ToListAsync(cancellationToken);
        var token = links.FirstOrDefault(l => l.UnitId == null)?.Token ?? links.FirstOrDefault()?.Token;

        if (token is null)
        {
            var isDues = entry.EntryType == OrgLedgerEntryType.Dues;
            token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
            await unitOfWork.CreateAsync(new OrgDonationLink
            {
                BusinessId = business.Id,
                CreatedByUserId = business.UserId,
                Token = token,
                Title = isDues ? "Membership dues" : "Contributions",
                Description = isDues
                    ? $"Pay your dues to {business.BusinessName}."
                    : $"Pay your contribution to {business.BusinessName}.",
                EntryType = entry.EntryType,
                Currency = entry.Currency,
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = now
            }, cancellationToken);
        }

        return $"{frontend}/donate/{Uri.EscapeDataString(token)}?due={Uri.EscapeDataString(DuesPayToken.Create(personId, key))}";
    }

    public async Task EventNoticeAsync(Business business, OrgEvent orgEvent, bool isReminder, CancellationToken cancellationToken = default)
    {
        if (!SendsEventEmails(business)) return;
        var settings = OrgEmailSettings.Parse(business.MemberEmailSettingsJson);
        if (isReminder ? !settings.EventReminders : !settings.EventNotices) return;
        if (orgEvent.Status != OrgEventStatus.Scheduled || orgEvent.StartsAtUtc <= DateTime.UtcNow) return;

        var kind = isReminder ? "event-reminder" : "event-notice";
        var noun = orgEvent.Kind == OrgEventKind.Meeting ? "meeting" : "event";
        var heading = isReminder
            ? $"Reminder: {orgEvent.Title} is tomorrow"
            : $"New {noun}: {orgEvent.Title}";
        var intro = isReminder
            ? $"Just a reminder that this {noun} is coming up soon. We hope to see you there."
            : $"{business.BusinessName} has scheduled a {noun}. Here are the details.";

        var alreadySent = await SentPersonIdsAsync(business.Id, kind, orgEvent.Id, cancellationToken);
        var alreadyEmailed = await SentEmailsAsync(business.Id, kind, orgEvent.Id, cancellationToken);
        foreach (var person in await EventAudienceAsync(business, orgEvent, cancellationToken))
        {
            // Staff go out with no person id, so a repeat run recognises them by address.
            if (person.Id > 0 ? alreadySent.Contains(person.Id) : alreadyEmailed.Contains(person.Email!.Trim().ToLowerInvariant())) continue;
            await SendAsync(business, person, kind, orgEvent.Id, Templates.OrgEventNotice, heading,
                EventVariables(heading, intro, orgEvent, " "), cancellationToken, save: false);
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task EventUpdatedAsync(Business business, OrgEvent orgEvent, CancellationToken cancellationToken = default)
    {
        if (!SendsEventEmails(business) || !OrgEmailSettings.Parse(business.MemberEmailSettingsJson).EventNotices) return;
        if (orgEvent.Status != OrgEventStatus.Scheduled || orgEvent.StartsAtUtc <= DateTime.UtcNow) return;

        var noun = orgEvent.Kind == OrgEventKind.Meeting ? "meeting" : "event";
        var heading = $"Updated: {orgEvent.Title}";
        var intro = $"{business.BusinessName} has updated this {noun}. Here are the latest details.";
        foreach (var person in await EventAudienceAsync(business, orgEvent, cancellationToken))
        {
            await SendAsync(business, person, "event-update", orgEvent.Id, Templates.OrgEventNotice, heading,
                EventVariables(heading, intro, orgEvent, " "), cancellationToken, save: false);
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Org workspaces, plus companies (their meetings go to staff and members).</summary>
    private static bool SendsEventEmails(Business business) =>
        IsOrgWorkspace(business) || business.OrganizationType == OrganizationType.Company;

    /// <summary>
    /// The people (and, for a company, staff) picked for this event, or the usual audience when
    /// nobody was picked. A company's staff all hear about it unless particular staff were picked.
    /// </summary>
    private async Task<List<OrgPerson>> EventAudienceAsync(Business business, OrgEvent orgEvent, CancellationToken cancellationToken)
    {
        var picked = ParseIds(orgEvent.RecipientPersonIds);
        var pickedStaff = ParseIds(orgEvent.RecipientStaffIds);
        var isCompany = business.OrganizationType == OrganizationType.Company;

        List<OrgPerson> people;
        if (picked.Count == 0 && pickedStaff.Count == 0)
        {
            people = await AudienceAsync(business, cancellationToken);
            if (isCompany) people.AddRange(await StaffAsPeopleAsync(business.Id, null, cancellationToken));
        }
        else
        {
            people = picked.Count == 0
                ? []
                : await unitOfWork.Query<OrgPerson>()
                    .Where(p => p.BusinessId == business.Id && picked.Contains(p.Id) && !p.IsDeleted
                                && p.Status == OrgRecordStatus.Active && p.Email != null && p.Email != "")
                    .ToListAsync(cancellationToken);
            // A company's meeting goes to all staff unless particular staff were picked.
            if (pickedStaff.Count > 0) people.AddRange(await StaffAsPeopleAsync(business.Id, pickedStaff, cancellationToken));
            else if (isCompany) people.AddRange(await StaffAsPeopleAsync(business.Id, null, cancellationToken));
        }

        return people
            .GroupBy(p => p.Email!.Trim().ToLowerInvariant())
            .Select(g => g.First())
            .ToList();
    }

    /// <summary>
    /// Staff, shaped as unsaved org people (Id 0) so they go through the same email path.
    /// Null ids means every staff member with an address.
    /// </summary>
    private async Task<List<OrgPerson>> StaffAsPeopleAsync(long businessId, IReadOnlyList<long>? ids, CancellationToken cancellationToken)
    {
        var query = unitOfWork.Query<Staff>()
            .Where(s => s.BusinessId == businessId && !s.IsDeleted && s.EmailAddress != "");
        if (ids is not null) query = query.Where(s => ids.Contains(s.Id));

        return await query
            .Select(s => new OrgPerson { Id = 0, BusinessId = businessId, FullName = s.FullName, Email = s.EmailAddress })
            .ToListAsync(cancellationToken);
    }

    private async Task<HashSet<string>> SentEmailsAsync(long businessId, string kind, long entityId, CancellationToken cancellationToken) =>
        (await unitOfWork.Query<OrgEmailLog>()
            .Where(x => x.BusinessId == businessId && x.Kind == kind && x.EntityId == entityId && !x.IsDeleted)
            .Select(x => x.ToEmail.ToLower())
            .ToListAsync(cancellationToken)).ToHashSet();

    public static IReadOnlyList<long> ParseIds(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? []
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => long.TryParse(x.Trim(), out var id) ? id : 0)
                .Where(x => x > 0)
                .ToList();

    public async Task VolunteerDutyAsync(
        Business business, OrgEvent orgEvent, OrgPerson person, string? duty, bool isReminder,
        CancellationToken cancellationToken = default)
    {
        if (!IsOrgWorkspace(business) || !OrgEmailSettings.Parse(business.MemberEmailSettingsJson).VolunteerDuty) return;
        if (!HasEmail(person) || orgEvent.Status != OrgEventStatus.Scheduled || orgEvent.StartsAtUtc <= DateTime.UtcNow) return;

        var kind = isReminder ? "duty-reminder" : "duty-assigned";
        if ((await SentPersonIdsAsync(business.Id, kind, orgEvent.Id, cancellationToken)).Contains(person.Id)) return;

        var dutyText = string.IsNullOrWhiteSpace(duty) ? "help out" : duty.Trim();
        var heading = isReminder ? $"Reminder: you're on duty for {orgEvent.Title}" : $"You're on duty: {orgEvent.Title}";
        var intro = isReminder
            ? $"Just a reminder that you've agreed to {dutyText} at this event. Thank you for serving."
            : $"You've been asked to {dutyText} at this event. Thank you for volunteering with {business.BusinessName}.";

        await SendAsync(business, person, kind, orgEvent.Id, Templates.OrgEventNotice, heading,
            EventVariables(heading, intro, orgEvent, "If you can't make it, please reply to this email so we can plan around it."),
            cancellationToken);
    }

    public async Task<int> AnnouncementAsync(Business business, OrgAnnouncement announcement, CancellationToken cancellationToken = default)
    {
        if (!IsOrgWorkspace(business)) return 0;

        var alreadySent = await SentPersonIdsAsync(business.Id, "announcement", announcement.Id, cancellationToken);
        var bodyHtml = Encode(announcement.Body).Replace("\r\n", "\n").Replace("\n", "<br />");
        var count = 0;
        var subject = announcement.Category switch
        {
            OrgAnnouncementCategory.Reminder => $"Reminder: {announcement.Title}",
            OrgAnnouncementCategory.Fundraising => $"Fundraising: {announcement.Title}",
            OrgAnnouncementCategory.Meeting => $"Meeting: {announcement.Title}",
            OrgAnnouncementCategory.Event => $"Event: {announcement.Title}",
            OrgAnnouncementCategory.Urgent => $"Urgent: {announcement.Title}",
            _ => announcement.Title
        };
        foreach (var person in await AnnouncementAudienceAsync(business, announcement, cancellationToken))
        {
            if (alreadySent.Contains(person.Id)) continue;
            await SendAsync(business, person, "announcement", announcement.Id, Templates.OrgAnnouncement, subject,
                new Dictionary<string, object>
                {
                    ["title"] = Encode(announcement.Title),
                    ["bodyHtml"] = bodyHtml
                },
                cancellationToken, save: false);
            count++;
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return count;
    }

    /// <summary>
    /// The people picked for this announcement, else everyone in the chosen unit
    /// (e.g. one programme), else the usual audience.
    /// </summary>
    private async Task<List<OrgPerson>> AnnouncementAudienceAsync(
        Business business, OrgAnnouncement announcement, CancellationToken cancellationToken)
    {
        var picked = ParseIds(announcement.RecipientPersonIds).ToList();
        if (picked.Count == 0 && announcement.RecipientUnitId is { } unitId)
        {
            picked = await unitOfWork.Query<OrgUnitMembership>()
                .Where(m => m.BusinessId == business.Id && m.UnitId == unitId && !m.IsDeleted)
                .Select(m => m.PersonId)
                .ToListAsync(cancellationToken);
            // An empty programme means nobody, not everyone.
            if (picked.Count == 0) return [];
        }
        if (picked.Count == 0) return await AudienceAsync(business, cancellationToken);

        var people = await unitOfWork.Query<OrgPerson>()
            .Where(p => p.BusinessId == business.Id && picked.Contains(p.Id) && !p.IsDeleted
                        && p.Status == OrgRecordStatus.Active && p.Email != null && p.Email != "")
            .ToListAsync(cancellationToken);
        return people
            .GroupBy(p => p.Email!.Trim().ToLowerInvariant())
            .Select(g => g.First())
            .ToList();
    }

    public async Task ProgrammeAssignedAsync(
        Business business, OrgUnit unit, OrgPerson person, string? roleLabel, CancellationToken cancellationToken = default)
    {
        if (!IsOrgWorkspace(business) || !OrgEmailSettings.Parse(business.MemberEmailSettingsJson).ProgrammeAssignments) return;
        if (!HasEmail(person) || unit.Status != OrgRecordStatus.Active) return;

        // One email per person per unit, even if they're removed and added again.
        if ((await SentPersonIdsAsync(business.Id, "unit-assigned", unit.Id, cancellationToken)).Contains(person.Id)) return;

        var kindLabel = unit.Kind switch
        {
            OrgUnitKind.Programme => "programme",
            OrgUnitKind.Class => "class",
            OrgUnitKind.Group => "group",
            _ => "department"
        };
        var role = string.IsNullOrWhiteSpace(roleLabel) ? null : roleLabel.Trim();
        var title = $"You've been added to {unit.Name}";
        var lines = new List<string>
        {
            role is null
                ? $"{business.BusinessName} has added you to the {kindLabel} {unit.Name}."
                : $"{business.BusinessName} has added you to the {kindLabel} {unit.Name} as {role}."
        };
        if (!string.IsNullOrWhiteSpace(unit.Description)) lines.Add(unit.Description.Trim());
        lines.Add("If you have any questions, reply to this email.");

        await SendAsync(business, person, "unit-assigned", unit.Id, Templates.OrgAnnouncement, title,
            new Dictionary<string, object>
            {
                ["title"] = Encode(title),
                ["bodyHtml"] = string.Join("<br /><br />", lines.Select(Encode))
            },
            cancellationToken);
    }

    // ---- owner email ---------------------------------------------------------------

    public async Task WeeklySummaryAsync(Business business, DateTime weekStartWat, CancellationToken cancellationToken = default)
    {
        if (!IsOrgWorkspace(business) || !OrgEmailSettings.Parse(business.MemberEmailSettingsJson).WeeklySummary) return;

        var weekKey = long.Parse(weekStartWat.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        if (await AlreadySentAsync(business.Id, "weekly-summary", weekKey, cancellationToken)) return;

        var owner = await unitOfWork.Query<User>()
            .Where(u => u.Id == business.UserId && !u.IsDeleted && u.IsActive)
            .Select(u => new { u.EmailAddress, u.FullName })
            .FirstOrDefaultAsync(cancellationToken);
        if (owner is null || string.IsNullOrWhiteSpace(owner.EmailAddress)) return;

        // The week just finished: the 7 days before this Monday 00:00 WAT.
        var toUtc = weekStartWat.AddHours(-1);
        var fromUtc = toUtc.AddDays(-7);

        var newPeople = await unitOfWork.Query<OrgPerson>()
            .CountAsync(p => p.BusinessId == business.Id && !p.IsDeleted && p.DateCreated >= fromUtc && p.DateCreated < toUtc, cancellationToken);

        var incoming = new List<OrgLedgerEntryType> { OrgLedgerEntryType.Giving, OrgLedgerEntryType.Donation, OrgLedgerEntryType.Contribution, OrgLedgerEntryType.Dues };
        var moneyIn = await unitOfWork.Query<OrgLedgerEntry>()
            .Where(e => e.BusinessId == business.Id && !e.IsDeleted && e.Status == OrgLedgerEntryStatus.Recorded
                        && incoming.Contains(e.EntryType) && e.OccurredAtUtc >= fromUtc && e.OccurredAtUtc < toUtc)
            .SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;

        var pending = await unitOfWork.Query<OrgLedgerEntry>()
            .Where(e => e.BusinessId == business.Id && !e.IsDeleted && e.Status == OrgLedgerEntryStatus.Pending
                        && (e.EntryType == OrgLedgerEntryType.Dues || e.EntryType == OrgLedgerEntryType.Contribution))
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Total = g.Sum(e => e.Amount) })
            .FirstOrDefaultAsync(cancellationToken);

        var nextWeekUtc = toUtc.AddDays(7);
        var upcoming = await unitOfWork.Query<OrgEvent>()
            .Where(e => e.BusinessId == business.Id && !e.IsDeleted && e.Status == OrgEventStatus.Scheduled
                        && e.StartsAtUtc >= toUtc && e.StartsAtUtc < nextWeekUtc)
            .OrderBy(e => e.StartsAtUtc)
            .Select(e => new { e.Title, e.StartsAtUtc })
            .Take(5)
            .ToListAsync(cancellationToken);

        var upcomingHtml = upcoming.Count == 0
            ? "Nothing scheduled"
            : string.Join("<br />", upcoming.Select(e => $"{Encode(e.Title)} ({Encode(ToWat(e.StartsAtUtc).ToString("ddd d MMM, h:mm tt", Ng))})"));

        var watFrom = ToWat(fromUtc);
        var watTo = ToWat(toUtc).AddDays(-1);
        var dashboard = (appOptions.Value.FrontendBaseUrl ?? "").TrimEnd('/') + "/dashboard";

        var message = new EmailMessage
        {
            To = owner.EmailAddress,
            Subject = $"Your week at {business.BusinessName}",
            TemplateAlias = Templates.OrgWeeklySummary,
            Kind = "weekly-summary",
            BusinessId = business.Id,
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = Encode(FirstName(owner.FullName)),
                ["organizationName"] = Encode(business.BusinessName),
                ["year"] = DateTime.UtcNow.Year,
                ["weekRange"] = Encode($"{watFrom:d MMM} to {watTo:d MMM yyyy}"),
                ["newPeople"] = newPeople.ToString(Ng),
                ["moneyIn"] = Encode(FormatMoney(moneyIn, "NGN")),
                ["pendingDues"] = Encode(pending is null || pending.Count == 0
                    ? "None"
                    : $"{pending.Count} ({FormatMoney(pending.Total, "NGN")})"),
                ["upcomingEvents"] = upcomingHtml,
                ["dashboardLink"] = Encode(dashboard)
            }
        };

        queue.Enqueue(message);
        await LogAsync(business.Id, "weekly-summary", weekKey, null, owner.EmailAddress, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    // ---- helpers ------------------------------------------------------------------

    private async Task SendAsync(
        Business business,
        OrgPerson person,
        string kind,
        long entityId,
        string templateAlias,
        string subject,
        Dictionary<string, object> variables,
        CancellationToken cancellationToken,
        bool save = true)
    {
        if (string.IsNullOrWhiteSpace(templateAlias)) return;

        variables["fullName"] = Encode(FirstName(person.FullName));
        variables["organizationName"] = Encode(business.BusinessName);
        variables["year"] = DateTime.UtcNow.Year;

        queue.Enqueue(new EmailMessage
        {
            To = person.Email!.Trim(),
            Subject = subject,
            TemplateAlias = templateAlias,
            Kind = kind,
            BusinessId = business.Id,
            TemplateVariables = variables,
            FromName = $"{business.BusinessName} via AutVent",
            ReplyTo = string.IsNullOrWhiteSpace(business.Email) ? null : business.Email.Trim()
        });

        await LogAsync(business.Id, kind, entityId, person.Id > 0 ? person.Id : null, person.Email!.Trim(), cancellationToken);
        if (save) await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private Task LogAsync(long businessId, string kind, long entityId, long? personId, string toEmail, CancellationToken cancellationToken) =>
        unitOfWork.CreateAsync(new OrgEmailLog
        {
            BusinessId = businessId,
            Kind = kind,
            EntityId = entityId,
            PersonId = personId,
            ToEmail = toEmail,
            SentAtUtc = DateTime.UtcNow,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow
        }, cancellationToken);

    private Task<bool> AlreadySentAsync(long businessId, string kind, long entityId, CancellationToken cancellationToken) =>
        unitOfWork.Query<OrgEmailLog>().AnyAsync(
            x => x.BusinessId == businessId && x.Kind == kind && x.EntityId == entityId && !x.IsDeleted, cancellationToken);

    private async Task<HashSet<long>> SentPersonIdsAsync(long businessId, string kind, long entityId, CancellationToken cancellationToken) =>
        (await unitOfWork.Query<OrgEmailLog>()
            .Where(x => x.BusinessId == businessId && x.Kind == kind && x.EntityId == entityId && x.PersonId != null && !x.IsDeleted)
            .Select(x => x.PersonId!.Value)
            .ToListAsync(cancellationToken)).ToHashSet();

    private Task<OrgPerson?> FindPersonAsync(long personId, CancellationToken cancellationToken) =>
        unitOfWork.Query<OrgPerson>().FirstOrDefaultAsync(
            p => p.Id == personId && !p.IsDeleted && p.Status == OrgRecordStatus.Active, cancellationToken);

    /// <summary>Who hears about meetings, events and announcements: active members (and volunteers outside associations).</summary>
    private async Task<List<OrgPerson>> AudienceAsync(Business business, CancellationToken cancellationToken)
    {
        var roles = business.OrganizationType switch
        {
            OrganizationType.Association => new List<OrgPersonRole> { OrgPersonRole.Member },
            OrganizationType.Company => new List<OrgPersonRole> { OrgPersonRole.Staff, OrgPersonRole.Member },
            _ => new List<OrgPersonRole> { OrgPersonRole.Member, OrgPersonRole.Volunteer }
        };

        var people = await unitOfWork.Query<OrgPerson>()
            .Where(p => p.BusinessId == business.Id && !p.IsDeleted && p.Status == OrgRecordStatus.Active
                        && p.Email != null && p.Email != "" && roles.Contains(p.Role))
            .ToListAsync(cancellationToken);

        // One email per address, even if the same person is listed twice.
        return people
            // Only people still taking part: not lapsed, inactive, suspended, transferred or deceased.
            .Where(p => p.MembershipStatus is null or OrgMembershipStatus.Active or OrgMembershipStatus.Pending)
            .GroupBy(p => p.Email!.Trim().ToLowerInvariant())
            .Select(g => g.First())
            .ToList();
    }

    private Dictionary<string, object> EventVariables(string heading, string intro, OrgEvent orgEvent, string extraNote) => new()
    {
        ["heading"] = Encode(heading),
        ["intro"] = Encode(intro),
        ["eventTitle"] = Encode(orgEvent.Title),
        ["when"] = Encode(FormatWhen(orgEvent.StartsAtUtc, orgEvent.EndsAtUtc)),
        ["location"] = Encode(!string.IsNullOrWhiteSpace(orgEvent.Location)
            ? orgEvent.Location!
            : string.IsNullOrWhiteSpace(orgEvent.MeetingUrl) ? "To be confirmed" : "Online"),
        // The meeting runs outside AutVent: put the link where people will see it.
        ["extraNote"] = Encode(string.IsNullOrWhiteSpace(orgEvent.MeetingUrl)
            ? extraNote
            : $"Join online: {orgEvent.MeetingUrl}" + (string.IsNullOrWhiteSpace(extraNote) ? string.Empty : $"  {extraNote.Trim()}"))
    };

    private async Task<string> PaymentNoteAsync(Business business, CancellationToken cancellationToken)
    {
        var account = await unitOfWork.Query<BusinessBankAccount>()
            .Where(a => a.BusinessId == business.Id && !a.IsDeleted && a.IsActive)
            .OrderByDescending(a => a.IsDefault)
            .Select(a => new { a.BankName, a.AccountNumber, a.AccountName })
            .FirstOrDefaultAsync(cancellationToken);

        return account is null
            ? "Please pay through your usual channel, or reply to this email if you have any questions."
            : $"You can pay by bank transfer to {account.AccountName}, {account.BankName}, account number {account.AccountNumber}.";
    }

    private static string? WelcomeMessage(Business business, OrgPersonRole role)
    {
        var name = business.BusinessName;
        return (business.OrganizationType, role) switch
        {
            (_, OrgPersonRole.Volunteer) =>
                $"Thank you for volunteering with {name}. We'll email you when you're given a duty, with a reminder the day before.",
            (OrganizationType.Church, OrgPersonRole.Member) =>
                $"We're so glad you're part of {name}. We'll keep you posted about services, events and church news.",
            (OrganizationType.Association, OrgPersonRole.Member) =>
                $"Welcome to {name}. You'll get meeting notices, dues receipts and updates from us by email.",
            (OrganizationType.Ngo, OrgPersonRole.Member) =>
                $"Thank you for joining {name}. We'll keep you updated on our work and how you can get involved.",
            // Beneficiaries, staff, clients and students don't get a welcome email.
            _ => null
        };
    }

    private static string PaymentLabel(Business business, OrgLedgerEntryType type) => type switch
    {
        OrgLedgerEntryType.Dues => "Dues",
        OrgLedgerEntryType.Donation => "Donation",
        OrgLedgerEntryType.Contribution => "Contribution",
        OrgLedgerEntryType.Giving => business.OrganizationType == OrganizationType.Church ? "Giving" : "Gift",
        _ => "Payment"
    };

    private static bool IsIncoming(OrgLedgerEntryType type) =>
        type is OrgLedgerEntryType.Giving or OrgLedgerEntryType.Donation or OrgLedgerEntryType.Contribution or OrgLedgerEntryType.Dues;

    public static bool IsDuesLike(OrgLedgerEntryType type) =>
        type is OrgLedgerEntryType.Dues or OrgLedgerEntryType.Contribution;

    private static bool HasEmail(OrgPerson person) =>
        !string.IsNullOrWhiteSpace(person.Email) && person.Email.Contains('@');

    private static string FormatMoney(decimal amount, string currency)
    {
        var symbol = string.Equals(currency, "NGN", StringComparison.OrdinalIgnoreCase) ? "₦" : $"{currency} ";
        var digits = amount % 1 == 0 ? "N0" : "N2";
        return symbol + amount.ToString(digits, Ng);
    }

    private static string FormatDate(DateTime utc) => ToWat(utc).ToString("d MMMM yyyy", Ng);

    private static string FormatWhen(DateTime startUtc, DateTime? endUtc)
    {
        var start = ToWat(startUtc);
        var text = start.ToString("dddd d MMMM yyyy, h:mm tt", Ng);
        if (endUtc is { } end && end > startUtc)
        {
            var endWat = ToWat(end);
            text += endWat.Date == start.Date
                ? $" to {endWat.ToString("h:mm tt", Ng)}"
                : $" to {endWat.ToString("dddd d MMMM, h:mm tt", Ng)}";
        }
        return text + " (WAT)";
    }

    private static string FirstName(string? fullName)
    {
        var first = fullName?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrWhiteSpace(first) || first.Contains('@') ? "there" : first;
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
