using System.Globalization;
using System.Security.Cryptography;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Payments;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

public interface IDonationLinkService
{
    /// <summary>The workspace's links; with a type, only donation links or only dues links.</summary>
    Task<ApiResponse<IReadOnlyCollection<DonationLinkResponse>>> ListAsync(long userId, OrgLedgerEntryType? type = null, CancellationToken cancellationToken = default);
    Task<ApiResponse<DonationLinkResponse>> CreateAsync(long userId, SaveDonationLinkRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<DonationLinkResponse>> UpdateAsync(long userId, long id, SaveDonationLinkRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<DonationLinkResponse>> SetActiveAsync(long userId, long id, bool active, CancellationToken cancellationToken = default);
    Task<ApiResponse<IReadOnlyCollection<DonationResponse>>> ListDonationsAsync(long userId, long id, CancellationToken cancellationToken = default);

    /// <param name="due">The signed token from a member's dues reminder, if they came from one.</param>
    Task<ApiResponse<PublicDonationLinkResponse>> GetPublicAsync(string token, string? due = null, CancellationToken cancellationToken = default);
    Task<ApiResponse<DonateResponse>> DonateAsync(string token, DonateRequest request, CancellationToken cancellationToken = default);

    /// <summary>Checks Paystack and, once paid, records the donation. Safe to call repeatedly.</summary>
    Task<(ApiResponse<DonationPaymentStatusResponse> Response, bool Retry)> ConfirmPaymentAsync(string reference, CancellationToken cancellationToken = default);
}

/// <summary>
/// Donation links: a titled page (shared as a link or QR code) where anyone can give through
/// Paystack. Each paid gift becomes a Donation in the ledger, against the link's programme if it
/// has one, and the donor gets a receipt.
/// </summary>
public sealed class DonationLinkService(
    IUnitOfWork unitOfWork,
    IPermissionAccessService permissionAccess,
    IAuditLogService auditLogService,
    INotificationService notificationService,
    IOrgEmailService orgEmails,
    IPaystackClient paystack,
    IOptions<AppOptions> appOptions,
    IConfiguration configuration,
    ILogger<DonationLinkService> logger) : IDonationLinkService
{
    private const string SystemActor = "system";
    public const string ReferencePrefix = "avdon_";

    /// <summary>Paystack's smallest charge in naira.</summary>
    private const decimal MinimumAmount = 100m;
    private const decimal MaximumAmount = 50_000_000m;

    /// <summary>The webhook and the donor's return page can arrive together; record each gift once.</summary>
    private static readonly SemaphoreSlim PaymentLock = new(1, 1);

    // ── Owner ──────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<IReadOnlyCollection<DonationLinkResponse>>> ListAsync(long userId, OrgLedgerEntryType? type = null, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<IReadOnlyCollection<DonationLinkResponse>>(userId, OrgPermissionNames.View, cancellationToken);
        if (error is not null) return error;

        var links = await unitOfWork.Query<OrgDonationLink>()
            .Include(x => x.Unit)
            .Where(x => x.BusinessId == business.Id && !x.IsDeleted && (type == null || x.EntryType == type))
            .OrderByDescending(x => x.Id)
            .ToListAsync(cancellationToken);
        var totals = await TotalsAsync(links.Select(x => x.Id).ToList(), cancellationToken);

        return ApiResponse<IReadOnlyCollection<DonationLinkResponse>>.Ok(
            links.Select(l => Map(l, totals.GetValueOrDefault(l.Id))).ToList());
    }

    public async Task<ApiResponse<DonationLinkResponse>> CreateAsync(long userId, SaveDonationLinkRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<DonationLinkResponse>(userId, OrgPermissionNames.Create, cancellationToken);
        if (error is not null) return error;

        var (unit, invalid) = await ValidateAsync<DonationLinkResponse>(business.Id, request, cancellationToken);
        if (invalid is not null) return invalid;

        var now = DateTime.UtcNow;
        var link = new OrgDonationLink
        {
            BusinessId = business.Id,
            CreatedByUserId = userId,
            Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant(),
            IsActive = true,
            EntryType = request.EntryType ?? OrgLedgerEntryType.Donation,
            CreatedBy = userId.ToString(CultureInfo.InvariantCulture),
            DateCreated = now
        };
        Apply(link, request, unit);
        await unitOfWork.CreateAsync(link, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(userId, AuditAction.DonationLinkCreated, nameof(OrgDonationLink),
            $"Donation link '{link.Title}' created.", businessId: business.Id, entityId: link.Id, cancellationToken: cancellationToken);

        return ApiResponse<DonationLinkResponse>.Created(Map(link, default), "Donation link ready");
    }

    public async Task<ApiResponse<DonationLinkResponse>> UpdateAsync(long userId, long id, SaveDonationLinkRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<DonationLinkResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (error is not null) return error;

        var link = await FindOwnAsync(business.Id, id, cancellationToken);
        if (link is null) return NotFound<DonationLinkResponse>("Donation link");

        var (unit, invalid) = await ValidateAsync<DonationLinkResponse>(business.Id, request, cancellationToken);
        if (invalid is not null) return invalid;

        Apply(link, request, unit);
        link.DateUpdated = DateTime.UtcNow;
        link.UpdatedBy = userId.ToString(CultureInfo.InvariantCulture);
        unitOfWork.Update(link);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(userId, AuditAction.DonationLinkUpdated, nameof(OrgDonationLink),
            $"Donation link '{link.Title}' updated.", businessId: business.Id, entityId: link.Id, cancellationToken: cancellationToken);

        var totals = await TotalsAsync([link.Id], cancellationToken);
        return ApiResponse<DonationLinkResponse>.Ok(Map(link, totals.GetValueOrDefault(link.Id)), "Donation link updated");
    }

    public async Task<ApiResponse<DonationLinkResponse>> SetActiveAsync(long userId, long id, bool active, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<DonationLinkResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (error is not null) return error;

        var link = await FindOwnAsync(business.Id, id, cancellationToken);
        if (link is null) return NotFound<DonationLinkResponse>("Donation link");

        link.IsActive = active;
        link.DateUpdated = DateTime.UtcNow;
        link.UpdatedBy = userId.ToString(CultureInfo.InvariantCulture);
        unitOfWork.Update(link);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(userId, AuditAction.DonationLinkUpdated, nameof(OrgDonationLink),
            $"Donation link '{link.Title}' turned {(active ? "on" : "off")}.", businessId: business.Id, entityId: link.Id, cancellationToken: cancellationToken);

        var totals = await TotalsAsync([link.Id], cancellationToken);
        return ApiResponse<DonationLinkResponse>.Ok(Map(link, totals.GetValueOrDefault(link.Id)),
            active ? "Donation link turned on" : "Donation link turned off");
    }

    public async Task<ApiResponse<IReadOnlyCollection<DonationResponse>>> ListDonationsAsync(long userId, long id, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<IReadOnlyCollection<DonationResponse>>(userId, OrgPermissionNames.View, cancellationToken);
        if (error is not null) return error;

        var link = await FindOwnAsync(business.Id, id, cancellationToken);
        if (link is null) return NotFound<IReadOnlyCollection<DonationResponse>>("Donation link");

        var donations = await unitOfWork.Query<OrgDonation>()
            .Where(x => x.LinkId == link.Id && x.Status == OrgDonationStatus.Paid && !x.IsDeleted)
            .OrderByDescending(x => x.PaidAtUtc)
            .Take(500)
            .Select(x => new DonationResponse
            {
                Id = x.Id,
                DonorName = x.DonorName,
                DonorEmail = x.DonorEmail,
                Message = x.Message,
                Anonymous = x.Anonymous,
                Amount = x.Amount,
                Currency = x.Currency,
                PaidAtUtc = x.PaidAtUtc
            })
            .ToListAsync(cancellationToken);
        return ApiResponse<IReadOnlyCollection<DonationResponse>>.Ok(donations);
    }

    // ── Public page ────────────────────────────────────────────────────────────

    public async Task<ApiResponse<PublicDonationLinkResponse>> GetPublicAsync(string token, string? due = null, CancellationToken cancellationToken = default)
    {
        var link = await FindOpenAsync(token, cancellationToken);
        if (link is null) return LinkClosed<PublicDonationLinkResponse>();

        PublicDueResponse? dueInfo = null;
        if (!string.IsNullOrWhiteSpace(due) && await FindMemberDuesAsync(link, due, cancellationToken) is { } member)
        {
            var owed = member.Owed;
            dueInfo = new PublicDueResponse
            {
                Items = owed.Select(e => new PublicDueItem { Label = DuesOwed.Label(e), Amount = e.Amount }).ToList(),
                Total = DuesOwed.Total(owed),
                Minimum = DuesOwed.Minimum(owed),
                Currency = owed.FirstOrDefault()?.Currency ?? link.Currency,
                FullName = member.Person.FullName,
                EmailAddress = member.Person.Email,
                Settled = owed.Count == 0
            };
        }

        var totals = link.GoalAmount is > 0
            ? (await TotalsAsync([link.Id], cancellationToken)).GetValueOrDefault(link.Id)
            : default;
        return ApiResponse<PublicDonationLinkResponse>.Ok(new PublicDonationLinkResponse
        {
            Title = link.Title,
            Description = link.Description,
            WorkspaceName = link.Business.BusinessName,
            ProgrammeName = link.Unit is { IsDeleted: false } unit ? unit.Name : null,
            FixedAmount = link.FixedAmount,
            SuggestedAmounts = ParseAmounts(link.SuggestedAmounts),
            GoalAmount = link.GoalAmount,
            Raised = link.GoalAmount is > 0 ? totals.Raised : null,
            DonationCount = link.GoalAmount is > 0 ? totals.Count : null,
            Currency = link.Currency,
            ExpiresAtUtc = link.ExpiresAtUtc,
            EntryType = link.EntryType,
            Due = dueInfo
        });
    }

    /// <summary>
    /// The member a reminder's pay link names (signed by us, on this link's organization) and what they
    /// owe of this link's kind (dues or contributions), oldest first. Null when the token isn't valid here.
    /// </summary>
    private async Task<(OrgPerson Person, List<OrgLedgerEntry> Owed)?> FindMemberDuesAsync(
        OrgDonationLink link, string due, CancellationToken cancellationToken)
    {
        var key = configuration["Jwt:Key"];
        if (key is null || DuesPayToken.Read(due, key) is not { } personId) return null;
        if (link.EntryType is not (OrgLedgerEntryType.Dues or OrgLedgerEntryType.Contribution)) return null;

        var person = await unitOfWork.Query<OrgPerson>()
            .FirstOrDefaultAsync(p => p.Id == personId && p.BusinessId == link.BusinessId && !p.IsDeleted, cancellationToken);
        if (person is null) return null;

        var owed = await OwedAsync(link.BusinessId, person.Id, link.EntryType, cancellationToken);
        return (person, owed);
    }

    private Task<List<OrgLedgerEntry>> OwedAsync(long businessId, long personId, OrgLedgerEntryType type, CancellationToken cancellationToken) =>
        unitOfWork.Query<OrgLedgerEntry>()
            .Where(e => e.BusinessId == businessId && !e.IsDeleted && e.Status == OrgLedgerEntryStatus.Pending
                        && e.PersonId == personId && e.EntryType == type)
            .OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.Id)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// A member's payment against what they owe: clears their oldest entries in full first. What's
    /// left over that doesn't cover the next one is recorded as a part payment of it, and that
    /// entry stays owed for the rest. Returns the first entry the payment recorded, and the periods it covered.
    /// </summary>
    private async Task<(OrgLedgerEntry? First, string? Covered, decimal Left)> SettleOldestFirstAsync(
        long businessId, long personId, OrgLedgerEntryType type, string currency, decimal amount,
        string reference, string paidWith, long? unitId, DateTime now, CancellationToken cancellationToken)
    {
        var owed = (await OwedAsync(businessId, personId, type, cancellationToken))
            .Where(e => string.Equals(e.Currency, currency, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var left = amount;
        OrgLedgerEntry? first = null;
        var covered = new List<string>();
        foreach (var due in owed)
        {
            if (left <= 0) break;
            var label = DuesOwed.Label(due);
            if (left >= due.Amount)
            {
                due.Status = OrgLedgerEntryStatus.Recorded;
                // A schedule's period reference stays, so the scheduler never raises the period again.
                if (!OrgDuesSchedule.IsScheduleReference(due.Reference)) due.Reference = reference;
                due.UnitId ??= unitId;
                due.Notes = string.IsNullOrWhiteSpace(due.Notes) ? $"Paid with {paidWith}" : $"{due.Notes} · Paid with {paidWith}";
                due.DateUpdated = now;
                due.UpdatedBy = SystemActor;
                unitOfWork.Update(due);
                left -= due.Amount;
                first ??= due;
                covered.Add(label);
                continue;
            }

            // Part of this period: record what was paid against it, and leave the rest owed.
            var part = new OrgLedgerEntry
            {
                BusinessId = businessId,
                EntryType = type,
                Amount = left,
                Currency = due.Currency,
                OccurredAtUtc = due.OccurredAtUtc,
                PersonId = personId,
                UnitId = due.UnitId ?? unitId,
                Reference = OrgDuesSchedule.IsScheduleReference(due.Reference) ? due.Reference : reference,
                Notes = $"{(DuesOwed.BaseNote(due) is { Length: > 0 } note ? note : label)} (part payment) · Paid with {paidWith}",
                Status = OrgLedgerEntryStatus.Recorded,
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = now
            };
            await unitOfWork.CreateAsync(part, cancellationToken);
            due.Amount -= left;
            due.DateUpdated = now;
            due.UpdatedBy = SystemActor;
            unitOfWork.Update(due);
            first ??= part;
            covered.Add($"part of {label}");
            left = 0;
        }

        return (first, covered.Count == 0 ? null : string.Join(", ", covered), left);
    }

    public async Task<ApiResponse<DonateResponse>> DonateAsync(string token, DonateRequest request, CancellationToken cancellationToken = default)
    {
        var link = await FindOpenAsync(token, cancellationToken);
        if (link is null) return LinkClosed<DonateResponse>();

        // From a member's reminder: pays what they owe (all of it, or from their oldest period up),
        // whatever email they type.
        OrgPerson? member = null;
        List<OrgLedgerEntry>? owed = null;
        if (!string.IsNullOrWhiteSpace(request.Due))
        {
            var found = await FindMemberDuesAsync(link, request.Due, cancellationToken);
            if (found is null || found.Value.Owed.Count == 0)
            {
                return ApiResponse<DonateResponse>.Failed(StatusCodes.Status409Conflict,
                    "There's nothing to pay: your dues are settled, or the link in your reminder no longer works.",
                    [new ApiError("DueSettled", "There's nothing to pay: your dues are settled, or the link in your reminder no longer works.", null)]);
            }
            (member, owed) = found.Value;
        }

        decimal amount;
        if (owed is not null)
        {
            var total = DuesOwed.Total(owed);
            var minimum = DuesOwed.Minimum(owed);
            // Owing one period, the amount is fixed; owing several, they choose from one period to all of it.
            amount = owed.Count == 1 ? total : Math.Round(request.Amount ?? total, 2);
            if (amount < minimum || amount > total)
            {
                return Invalid<DonateResponse>("Amount",
                    $"Pay between {Money(minimum, owed[0].Currency)} (your oldest dues) and {Money(total, owed[0].Currency)} (everything you owe).");
            }
        }
        else
        {
            amount = Math.Round(link.FixedAmount ?? request.Amount ?? 0m, 2);
        }
        if (amount < MinimumAmount) return Invalid<DonateResponse>("Amount", $"The smallest gift we can take is {Money(MinimumAmount, link.Currency)}.");
        if (amount > MaximumAmount) return Invalid<DonateResponse>("Amount", "That's more than we can take in one payment. Please split it.");

        var name = request.FullName.Trim();
        var email = request.EmailAddress.Trim().ToLowerInvariant();
        if (name.Length == 0) return Invalid<DonateResponse>("FullName", "Enter your name.");

        if (!paystack.IsConfigured)
        {
            return ApiResponse<DonateResponse>.Failed(StatusCodes.Status503ServiceUnavailable,
                "Payments aren't available right now. Please try again later.",
                [new ApiError("PaymentsUnavailable", "Online payments aren't available right now", null)]);
        }

        var now = DateTime.UtcNow;
        var donation = new OrgDonation
        {
            BusinessId = link.BusinessId,
            LinkId = link.Id,
            DonorName = name,
            DonorEmail = email,
            DonorPhone = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim(),
            Message = string.IsNullOrWhiteSpace(request.Message) ? null : request.Message.Trim(),
            Anonymous = request.Anonymous,
            Amount = amount,
            Currency = owed?.FirstOrDefault()?.Currency ?? link.Currency,
            PaymentReference = ReferencePrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(10)).ToLowerInvariant(),
            Status = OrgDonationStatus.AwaitingPayment,
            // Set before payment only for a reminder's link: confirming then settles this member's dues,
            // oldest first, even if they typed another email. (LedgerEntryId waits for payment: it locks entries.)
            PersonId = member?.Id,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };
        await unitOfWork.CreateAsync(donation, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var callback = $"{FrontendBase()}/donate/{link.Token}/done?reference={Uri.EscapeDataString(donation.PaymentReference)}";
        string paymentUrl;
        try
        {
            paymentUrl = await paystack.InitializeTransactionAsync(
                email,
                (long)Math.Round(amount * 100m),
                donation.PaymentReference,
                callback,
                new Dictionary<string, string>
                {
                    ["purpose"] = link.EntryType switch
                    {
                        OrgLedgerEntryType.Dues => "dues",
                        OrgLedgerEntryType.Contribution => "contribution",
                        _ => "donation"
                    },
                    ["workspace"] = link.Business.BusinessName,
                    ["link"] = link.Title
                },
                cancellationToken);
        }
        catch (Exception ex) when (ex is PaystackApiException or HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Paystack checkout for donation {DonationId} could not start.", donation.Id);
            return ApiResponse<DonateResponse>.Failed(StatusCodes.Status502BadGateway,
                "We couldn't start the payment. Please try again.",
                [new ApiError("PaymentStartFailed", "We couldn't start the payment. Please try again.", null)]);
        }

        return ApiResponse<DonateResponse>.Ok(new DonateResponse
        {
            PaymentUrl = paymentUrl,
            Reference = donation.PaymentReference
        }, "Continue to payment");
    }

    public async Task<(ApiResponse<DonationPaymentStatusResponse> Response, bool Retry)> ConfirmPaymentAsync(
        string reference, CancellationToken cancellationToken = default)
    {
        var clean = (reference ?? string.Empty).Trim();
        if (!clean.StartsWith(ReferencePrefix, StringComparison.Ordinal))
            return (NotFound<DonationPaymentStatusResponse>("Payment"), false);

        await PaymentLock.WaitAsync(cancellationToken);
        try
        {
            var donation = await unitOfWork.Query<OrgDonation>()
                .Include(x => x.Link)
                .Include(x => x.Business)
                .FirstOrDefaultAsync(x => x.PaymentReference == clean && !x.IsDeleted, cancellationToken);
            if (donation is null) return (NotFound<DonationPaymentStatusResponse>("Payment"), false);
            if (donation.Status == OrgDonationStatus.Paid) return (Status(donation, "paid"), false);

            PaystackTransaction? transaction;
            try
            {
                transaction = await paystack.VerifyTransactionAsync(clean, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                logger.LogWarning(ex, "Couldn't verify donation {Reference} with Paystack.", clean);
                return (Status(donation, "pending"), true);
            }

            if (transaction is null) return (Status(donation, "pending"), false);
            if (!string.Equals(transaction.Status, "success", StringComparison.OrdinalIgnoreCase))
            {
                var failed = transaction.Status is "failed" or "abandoned" or "reversed";
                return (Status(donation, failed ? "failed" : "pending"), false);
            }

            var expectedMinor = (long)Math.Round(donation.Amount * 100m);
            var paidMinor = transaction.RequestedAmountMinor ?? transaction.AmountMinor;
            if (paidMinor < expectedMinor || !string.Equals(transaction.Currency, donation.Currency, StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning("Donation {Reference} paid {Paid} {Currency}, expected {Expected}.", clean, paidMinor, transaction.Currency, expectedMinor);
                return (Status(donation, "failed"), false);
            }

            var business = donation.Business;
            var link = donation.Link;
            var now = DateTime.UtcNow;
            var amount = paidMinor / 100m;

            // Only a reminder's pay link names the member before payment.
            var fromReminder = donation.PersonId is not null;

            // Link the gift to someone already on the people list, so it shows on their record:
            // the member a reminder's pay link named, otherwise whoever has the donor's email.
            var person = donation.PersonId is { } namedId
                ? await unitOfWork.Query<OrgPerson>()
                    .FirstOrDefaultAsync(x => x.Id == namedId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken)
                : null;
            person ??= await unitOfWork.Query<OrgPerson>()
                .Where(x => x.BusinessId == business.Id && !x.IsDeleted && x.Email != null && x.Email.ToLower() == donation.DonorEmail)
                .OrderBy(x => x.Id)
                .FirstOrDefaultAsync(cancellationToken);

            var unitId = link.UnitId is { } id && await unitOfWork.Query<OrgUnit>().AnyAsync(u => u.Id == id && !u.IsDeleted, cancellationToken)
                ? link.UnitId
                : null;
            // Dues and contributions can settle what a member already owes; only dues are never anonymous.
            var type = link.EntryType is OrgLedgerEntryType.Dues or OrgLedgerEntryType.Contribution
                ? link.EntryType
                : OrgLedgerEntryType.Donation;
            var isMemberPayment = type != OrgLedgerEntryType.Donation;
            var kind = type switch
            {
                OrgLedgerEntryType.Dues => "dues",
                OrgLedgerEntryType.Contribution => "contribution",
                _ => "donation"
            };
            var donorLabel = donation.Anonymous && type != OrgLedgerEntryType.Dues ? "Anonymous donor" : donation.DonorName;
            var notes = string.IsNullOrWhiteSpace(donation.Message)
                ? $"{link.Title}: {donorLabel}"
                : $"{link.Title}: {donorLabel}. \"{donation.Message}\"";

            // From a reminder: clear what they owe, oldest first, splitting a period they part-pay.
            OrgLedgerEntry? entry = null;
            string? covered = null;
            if (fromReminder && isMemberPayment && person is not null)
            {
                var settled = await SettleOldestFirstAsync(business.Id, person.Id, type, donation.Currency, amount,
                    clean, notes, unitId, now, cancellationToken);
                entry = settled.First;
                covered = settled.Covered;
                if (settled.Left > 0 && entry is not null)
                {
                    // They paid more than is owed now (the owner marked something paid meanwhile): keep the rest on record.
                    await unitOfWork.CreateAsync(new OrgLedgerEntry
                    {
                        BusinessId = business.Id,
                        EntryType = type,
                        Amount = settled.Left,
                        Currency = donation.Currency,
                        OccurredAtUtc = now,
                        PersonId = person.Id,
                        UnitId = unitId,
                        Reference = clean,
                        Notes = $"{notes} (more than was owed)",
                        Status = OrgLedgerEntryStatus.Recorded,
                        IsActive = true,
                        CreatedBy = SystemActor,
                        DateCreated = now
                    }, cancellationToken);
                }
            }

            // Dues or a contribution they already owe (recorded as pending, same amount): mark that
            // one paid instead of adding a second record.
            entry ??= isMemberPayment && person is not null
                ? await unitOfWork.Query<OrgLedgerEntry>()
                    .Where(x => x.BusinessId == business.Id && !x.IsDeleted && x.PersonId == person.Id
                        && x.EntryType == type && x.Status == OrgLedgerEntryStatus.Pending
                        && x.Amount == amount && x.Currency == donation.Currency)
                    .OrderBy(x => x.OccurredAtUtc)
                    .FirstOrDefaultAsync(cancellationToken)
                : null;
            if (covered is null && entry is not null)
            {
                entry.Status = OrgLedgerEntryStatus.Recorded;
                if (!OrgDuesSchedule.IsScheduleReference(entry.Reference)) entry.Reference = clean;
                entry.UnitId ??= unitId;
                entry.Notes = string.IsNullOrWhiteSpace(entry.Notes) ? $"Paid with {notes}" : $"{entry.Notes} · Paid with {notes}";
                entry.DateUpdated = now;
                entry.UpdatedBy = SystemActor;
                unitOfWork.Update(entry);
            }
            else if (entry is null)
            {
                entry = new OrgLedgerEntry
                {
                    BusinessId = business.Id,
                    EntryType = type,
                    Amount = amount,
                    Currency = donation.Currency,
                    OccurredAtUtc = now,
                    PersonId = person?.Id,
                    UnitId = unitId,
                    Reference = clean,
                    Notes = notes,
                    Status = OrgLedgerEntryStatus.Recorded,
                    IsActive = true,
                    CreatedBy = SystemActor,
                    DateCreated = now
                };
                await unitOfWork.CreateAsync(entry, cancellationToken);
            }
            await CheckoutInflows.RecordAsync(unitOfWork, clean, transaction, business.Id, entry,
                donation.DonorName, $"{(type == OrgLedgerEntryType.Dues ? "Dues" : "Donation")} link: {link.Title}", cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            donation.Status = OrgDonationStatus.Paid;
            donation.Amount = amount;
            donation.PaidAtUtc = now;
            donation.LedgerEntryId = entry.Id;
            donation.PersonId = person?.Id;
            donation.DateUpdated = now;
            donation.UpdatedBy = SystemActor;
            unitOfWork.Update(donation);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            await SafelyAsync(() => orgEmails.DonationReceiptAsync(business, entry, donation.DonorName, donation.DonorEmail,
                covered is null ? link.Title : $"{link.Title} ({covered})",
                cancellationToken, kind, covered is null ? null : amount, clean));

            var money = Money(amount, donation.Currency);
            var what = type switch
            {
                OrgLedgerEntryType.Dues => $"{donorLabel} paid {money} dues",
                OrgLedgerEntryType.Contribution => $"{donorLabel} contributed {money}",
                _ => $"{donorLabel} gave {money}"
            };
            if (type == OrgLedgerEntryType.Dues && person is null) what += " (not on your members list yet)";
            await SafelyAsync(() => auditLogService.LogAsync(business.UserId, AuditAction.DonationReceived, nameof(OrgDonation),
                $"{what} through '{link.Title}'.",
                businessId: business.Id, entityId: donation.Id, cancellationToken: cancellationToken));
            await SafelyAsync(() => notificationService.CreateAsync(new CreateNotificationRequest
            {
                UserId = business.UserId,
                BusinessId = business.Id,
                Type = NotificationType.General,
                Title = type switch
                {
                    OrgLedgerEntryType.Dues => "Dues paid",
                    OrgLedgerEntryType.Contribution => "Contribution received",
                    _ => "Donation received"
                },
                Message = $"{what} through '{link.Title}'.",
                ActionUrl = type switch
                {
                    OrgLedgerEntryType.Dues => "/dues",
                    OrgLedgerEntryType.Contribution => "/finance",
                    _ => "/donations"
                }
            }, cancellationToken));

            return (Status(donation, "paid"), false);
        }
        finally
        {
            PaymentLock.Release();
        }
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    private async Task<(Business Business, ApiResponse<T>? Error)> ResolveAsync<T>(long userId, string permission, CancellationToken cancellationToken)
    {
        var business = await permissionAccess.ResolveBusinessAsync(userId, cancellationToken);
        if (business is null)
        {
            return (null!, ApiResponse<T>.Failed(StatusCodes.Status404NotFound, "Workspace not found",
                [new ApiError("BusinessNotFound", "No workspace for this user", null)]));
        }
        if (!await permissionAccess.HasPermissionAsync(userId, business.Id, permission, cancellationToken))
        {
            return (null!, ApiResponse<T>.Failed(StatusCodes.Status403Forbidden, "Permission denied",
                [new ApiError("PermissionDenied", $"Missing permission: {permission}", "permission")]));
        }
        return (business, null);
    }

    private async Task<(OrgUnit? Unit, ApiResponse<T>? Error)> ValidateAsync<T>(
        long businessId, SaveDonationLinkRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Title)) return (null, Invalid<T>("Title", "Give the link a title, e.g. \"School feeding drive\"."));
        if (request.EntryType is { } entryType
            && entryType is not (OrgLedgerEntryType.Donation or OrgLedgerEntryType.Dues or OrgLedgerEntryType.Contribution))
        {
            return (null, Invalid<T>("EntryType", "A payment link takes donations, dues or contributions."));
        }
        if (request.FixedAmount is { } fixedAmount && (fixedAmount < MinimumAmount || fixedAmount > MaximumAmount))
        {
            return (null, Invalid<T>("FixedAmount", $"A fixed amount must be at least {Money(MinimumAmount, "NGN")}."));
        }
        if (request.GoalAmount is { } goal && (goal <= 0 || goal > 100_000_000_000m))
        {
            return (null, Invalid<T>("GoalAmount", "Enter a goal greater than zero, or leave it empty."));
        }
        if ((request.SuggestedAmounts ?? []).Any(a => a < MinimumAmount || a > MaximumAmount))
        {
            return (null, Invalid<T>("SuggestedAmounts", $"Each suggested amount must be at least {Money(MinimumAmount, "NGN")}."));
        }
        if (request.ExpiresAtUtc is { } expires && expires <= DateTime.UtcNow)
        {
            return (null, Invalid<T>("ExpiresAtUtc", "Pick a closing date in the future, or leave it empty."));
        }

        if (request.UnitId is not { } unitId) return (null, null);
        var unit = await unitOfWork.Query<OrgUnit>()
            .FirstOrDefaultAsync(x => x.Id == unitId && x.BusinessId == businessId && !x.IsDeleted, cancellationToken);
        return unit is null
            ? (null, Invalid<T>("UnitId", "Pick one of your programmes, or leave it for the organization in general."))
            : (unit, null);
    }

    private static void Apply(OrgDonationLink link, SaveDonationLinkRequest request, OrgUnit? unit)
    {
        link.Title = request.Title.Trim();
        link.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        link.UnitId = unit?.Id;
        link.Unit = unit;
        link.FixedAmount = request.FixedAmount is { } amount ? Math.Round(amount, 2) : null;
        var suggested = (request.SuggestedAmounts ?? [])
            .Select(a => Math.Round(a, 2))
            .Distinct()
            .OrderBy(a => a)
            .Take(6)
            .ToList();
        link.SuggestedAmounts = link.FixedAmount is null && suggested.Count > 0
            ? string.Join(',', suggested.Select(a => a.ToString(CultureInfo.InvariantCulture)))
            : null;
        link.GoalAmount = request.GoalAmount is > 0 ? Math.Round(request.GoalAmount.Value, 2) : null;
        link.ExpiresAtUtc = request.ExpiresAtUtc is { } expires ? DateTime.SpecifyKind(expires, DateTimeKind.Utc) : null;
    }

    private static IReadOnlyList<decimal> ParseAmounts(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? []
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => decimal.TryParse(x, NumberStyles.Number, CultureInfo.InvariantCulture, out var a) ? a : 0)
                .Where(a => a > 0)
                .ToList();

    private async Task<Dictionary<long, (decimal Raised, int Count)>> TotalsAsync(List<long> linkIds, CancellationToken cancellationToken) =>
        (await unitOfWork.Query<OrgDonation>()
            .Where(x => linkIds.Contains(x.LinkId) && x.Status == OrgDonationStatus.Paid && !x.IsDeleted)
            .GroupBy(x => x.LinkId)
            .Select(g => new { g.Key, Raised = g.Sum(x => x.Amount), Count = g.Count() })
            .ToListAsync(cancellationToken))
        .ToDictionary(x => x.Key, x => (x.Raised, x.Count));

    private Task<OrgDonationLink?> FindOwnAsync(long businessId, long id, CancellationToken cancellationToken) =>
        unitOfWork.Query<OrgDonationLink>()
            .Include(x => x.Unit)
            .FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == businessId && !x.IsDeleted, cancellationToken);

    private async Task<OrgDonationLink?> FindOpenAsync(string token, CancellationToken cancellationToken)
    {
        var clean = (token ?? string.Empty).Trim().ToLowerInvariant();
        if (clean.Length == 0) return null;
        var link = await unitOfWork.Query<OrgDonationLink>()
            .Include(x => x.Business)
            .Include(x => x.Unit)
            .FirstOrDefaultAsync(x => x.Token == clean && !x.IsDeleted && x.IsActive, cancellationToken);
        if (link is null || link.Business is null || link.Business.IsDeleted || !link.Business.IsActive) return null;
        if (link.ExpiresAtUtc is { } expires && expires <= DateTime.UtcNow) return null;
        return link;
    }

    private static DonationLinkResponse Map(OrgDonationLink link, (decimal Raised, int Count) totals) => new()
    {
        Id = link.Id,
        Token = link.Token,
        Title = link.Title,
        Description = link.Description,
        UnitId = link.UnitId,
        UnitName = link.Unit is { IsDeleted: false } unit ? unit.Name : null,
        FixedAmount = link.FixedAmount,
        SuggestedAmounts = ParseAmounts(link.SuggestedAmounts),
        GoalAmount = link.GoalAmount,
        Currency = link.Currency,
        ExpiresAtUtc = link.ExpiresAtUtc,
        IsActive = link.IsActive,
        Raised = totals.Raised,
        DonationCount = totals.Count,
        DateCreated = link.DateCreated,
        EntryType = link.EntryType
    };

    private static ApiResponse<DonationPaymentStatusResponse> Status(OrgDonation donation, string status) =>
        ApiResponse<DonationPaymentStatusResponse>.Ok(new DonationPaymentStatusResponse
        {
            Status = status,
            WorkspaceName = donation.Business.BusinessName,
            Title = donation.Link.Title,
            DonorName = donation.DonorName,
            Amount = donation.Amount,
            Currency = donation.Currency,
            EntryType = donation.Link.EntryType
        });

    private string FrontendBase() =>
        string.IsNullOrWhiteSpace(appOptions.Value.FrontendBaseUrl) ? "http://localhost:3000" : appOptions.Value.FrontendBaseUrl.TrimEnd('/');

    private async Task SafelyAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "A donation follow-up (email, log or notification) failed.");
        }
    }

    private static string Money(decimal amount, string currency) =>
        (string.Equals(currency, "NGN", StringComparison.OrdinalIgnoreCase) ? "₦" : currency + " ")
        + amount.ToString(amount % 1 == 0 ? "N0" : "N2", CultureInfo.GetCultureInfo("en-NG"));

    private static ApiResponse<T> Invalid<T>(string field, string message) =>
        ApiResponse<T>.Failed(StatusCodes.Status400BadRequest, message, [new ApiError("Invalid" + field, message, field)]);

    private static ApiResponse<T> NotFound<T>(string label) =>
        ApiResponse<T>.Failed(StatusCodes.Status404NotFound, $"{label} not found", [new ApiError("NotFound", $"{label} was not found", "id")]);

    private static ApiResponse<T> LinkClosed<T>() =>
        ApiResponse<T>.Failed(StatusCodes.Status404NotFound, "This donation link has closed or been turned off",
            [new ApiError("DonationLinkClosed", "Donation link is invalid, expired or turned off", "token")]);
}
