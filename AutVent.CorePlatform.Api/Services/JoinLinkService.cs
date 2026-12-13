using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Api.Infrastructure.Payments;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

public interface IJoinLinkService
{
    Task<ApiResponse<IReadOnlyCollection<JoinLinkResponse>>> ListAsync(long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<JoinLinkResponse>> CreateAsync(long userId, SaveJoinLinkRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<JoinLinkResponse>> UpdateAsync(long userId, long id, SaveJoinLinkRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<bool>> DisableAsync(long userId, long id, CancellationToken cancellationToken = default);
    Task<ApiResponse<IReadOnlyCollection<JoinRequestResponse>>> ListRequestsAsync(long userId, long id, CancellationToken cancellationToken = default);

    Task<ApiResponse<PublicJoinLinkResponse>> GetPublicAsync(string token, CancellationToken cancellationToken = default);
    Task<ApiResponse<JoinWithLinkResponse>> JoinAsync(string token, JoinWithLinkRequest request, CancellationToken cancellationToken = default);

    /// <summary>Checks Paystack and, once paid, records the fee and sends the invite. Safe to call repeatedly.</summary>
    Task<(ApiResponse<JoinPaymentStatusResponse> Response, bool Retry)> ConfirmPaymentAsync(string reference, CancellationToken cancellationToken = default);

    /// <summary>Null when the invite may be accepted; otherwise why not (the link filled up or closed).</summary>
    Task<string?> CheckCanAcceptAsync(long joinRequestId, CancellationToken cancellationToken = default);

    /// <summary>Called once the person has confirmed their email and has a login.</summary>
    Task CompleteJoinAsync(long joinRequestId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Workspace join links: anyone with the link can ask to join. Free links send the email invite
/// straight away; paid links send the person to Paystack first and the invite follows the payment.
/// Joiners confirm by email, get a login with the limited Member role and are added to the people list.
/// </summary>
public sealed class JoinLinkService(
    IUnitOfWork unitOfWork,
    IPermissionAccessService permissionAccess,
    IAuditLogService auditLogService,
    INotificationService notificationService,
    IOrgEmailService orgEmails,
    IOrgEmailQueue emailQueue,
    IEmailProvider emailProvider,
    IPaystackClient paystack,
    IOptions<EmailOptions> emailOptions,
    IOptions<AppOptions> appOptions,
    ILogger<JoinLinkService> logger) : IJoinLinkService
{
    private const string SystemActor = "system";
    private const string ManagePermission = "staff.manage";
    public const string MemberRoleName = "Member";
    private const string OwnerRoleName = "Owner";
    private const string MemberPermission = "dashboard.view";
    public const string ReferencePrefix = "avjoin_";

    /// <summary>When each link last emailed its owner about their own email being used, so the form can't flood them.</summary>
    private static readonly ConcurrentDictionary<long, DateTime> OwnerNoticeSentAt = new();
    private static readonly TimeSpan OwnerNoticeInterval = TimeSpan.FromMinutes(30);

    private static bool ShouldNoticeOwner(long linkId, DateTime now)
    {
        var last = OwnerNoticeSentAt.GetValueOrDefault(linkId, DateTime.MinValue);
        if (now - last < OwnerNoticeInterval) return false;
        return OwnerNoticeSentAt.TryUpdate(linkId, now, last) || OwnerNoticeSentAt.TryAdd(linkId, now);
    }

    /// <summary>The webhook and the payer's return page can arrive together; record each payment once.</summary>
    private static readonly SemaphoreSlim PaymentLock = new(1, 1);

    private static readonly OrgLedgerEntryType[] FeeTypes =
        [OrgLedgerEntryType.Dues, OrgLedgerEntryType.Contribution, OrgLedgerEntryType.Donation, OrgLedgerEntryType.Giving];

    // ── Owner ──────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<IReadOnlyCollection<JoinLinkResponse>>> ListAsync(long userId, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveManagerAsync<IReadOnlyCollection<JoinLinkResponse>>(userId, cancellationToken);
        if (error is not null) return error;

        var links = await unitOfWork.Query<WorkspaceInviteLink>()
            .Include(x => x.Role)
            .Include(x => x.Unit)
            .Where(x => x.BusinessId == business.Id && !x.IsDeleted)
            .OrderByDescending(x => x.Id)
            .ToListAsync(cancellationToken);

        var pending = await PendingCountsAsync(links.Select(x => x.Id).ToList(), cancellationToken);
        var reserved = await ReservedCountsAsync(links.Select(x => x.Id).ToList(), cancellationToken);
        var groupFull = new HashSet<long>();
        foreach (var unit in links.Select(x => LiveUnit(x)).OfType<OrgUnit>().DistinctBy(x => x.Id))
        {
            if (await GroupCapacity.IsFullAsync(unitOfWork, unit, cancellationToken)) groupFull.Add(unit.Id);
        }
        return ApiResponse<IReadOnlyCollection<JoinLinkResponse>>.Ok(
            links.Select(l => MapLink(l, pending.GetValueOrDefault(l.Id), reserved.GetValueOrDefault(l.Id),
                l.UnitId is { } unitId && groupFull.Contains(unitId))).ToList());
    }

    public async Task<ApiResponse<JoinLinkResponse>> CreateAsync(long userId, SaveJoinLinkRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveManagerAsync<JoinLinkResponse>(userId, cancellationToken);
        if (error is not null) return error;

        var invalid = Validate<JoinLinkResponse>(request);
        if (invalid is not null) return invalid;

        var (role, roleError) = await ResolveLinkRoleAsync<JoinLinkResponse>(business.Id, request.RoleId, cancellationToken);
        if (roleError is not null) return roleError;

        var (unit, unitError) = await ResolveLinkUnitAsync<JoinLinkResponse>(business.Id, request.UnitId, cancellationToken);
        if (unitError is not null) return unitError;

        var now = DateTime.UtcNow;
        var link = new WorkspaceInviteLink
        {
            BusinessId = business.Id,
            CreatedByUserId = userId,
            Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
            IsActive = true,
            CreatedBy = userId.ToString(),
            DateCreated = now
        };
        Apply(link, request);
        link.RoleId = role?.Id;
        link.Role = role;
        link.UnitId = unit?.Id;
        link.Unit = unit;
        link.IsActive = true;
        await unitOfWork.CreateAsync(link, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(userId, AuditAction.JoinLinkCreated, nameof(WorkspaceInviteLink),
            $"Join link '{link.Title}' created{(IsPaid(link) ? $" with a {Money(link.FeeAmount!.Value, link.Currency)} fee" : string.Empty)}.",
            businessId: business.Id, entityId: link.Id, cancellationToken: cancellationToken);

        var full = unit is not null && await GroupCapacity.IsFullAsync(unitOfWork, unit, cancellationToken);
        return ApiResponse<JoinLinkResponse>.Created(MapLink(link, 0, 0, full), "Join link ready");
    }

    public async Task<ApiResponse<JoinLinkResponse>> UpdateAsync(long userId, long id, SaveJoinLinkRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveManagerAsync<JoinLinkResponse>(userId, cancellationToken);
        if (error is not null) return error;

        var invalid = Validate<JoinLinkResponse>(request, isUpdate: true);
        if (invalid is not null) return invalid;

        var (role, roleError) = await ResolveLinkRoleAsync<JoinLinkResponse>(business.Id, request.RoleId, cancellationToken);
        if (roleError is not null) return roleError;

        var (unit, unitError) = await ResolveLinkUnitAsync<JoinLinkResponse>(business.Id, request.UnitId, cancellationToken);
        if (unitError is not null) return unitError;

        var link = await unitOfWork.Query<WorkspaceInviteLink>()
            .Include(x => x.Role)
            .FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (link is null) return NotFound<JoinLinkResponse>("Join link");

        // Changing the price under someone who is already paying would confuse them.
        var awaitingPayment = await unitOfWork.Query<WorkspaceJoinRequest>()
            .AnyAsync(x => x.LinkId == link.Id && !x.IsDeleted && x.Status == JoinRequestStatus.AwaitingPayment
                           && x.DateCreated > DateTime.UtcNow.AddHours(-1), cancellationToken);
        if (awaitingPayment && (request.FeeAmount ?? 0) != (link.FeeAmount ?? 0))
        {
            return ApiResponse<JoinLinkResponse>.Failed(StatusCodes.Status409Conflict,
                "Someone is paying with this link right now. Try changing the fee again in an hour.",
                [new ApiError("PaymentInProgress", "A payment on this link is in progress", nameof(request.FeeAmount))]);
        }

        Apply(link, request);
        link.RoleId = role?.Id;
        link.Role = role;
        link.UnitId = unit?.Id;
        link.Unit = unit;
        link.IsActive = request.IsActive;
        link.DateUpdated = DateTime.UtcNow;
        link.UpdatedBy = userId.ToString();
        unitOfWork.Update(link);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(userId, AuditAction.JoinLinkUpdated, nameof(WorkspaceInviteLink),
            $"Join link '{link.Title}' updated.", businessId: business.Id, entityId: link.Id, cancellationToken: cancellationToken);

        var pending = await PendingCountsAsync([link.Id], cancellationToken);
        var reserved = await ReservedCountsAsync([link.Id], cancellationToken);
        var groupIsFull = unit is not null && await GroupCapacity.IsFullAsync(unitOfWork, unit, cancellationToken);
        return ApiResponse<JoinLinkResponse>.Ok(
            MapLink(link, pending.GetValueOrDefault(link.Id), reserved.GetValueOrDefault(link.Id), groupIsFull), "Join link updated");
    }

    public async Task<ApiResponse<bool>> DisableAsync(long userId, long id, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveManagerAsync<bool>(userId, cancellationToken);
        if (error is not null) return error;

        var link = await unitOfWork.Query<WorkspaceInviteLink>()
            .FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (link is null) return NotFound<bool>("Join link");

        link.IsActive = false;
        link.DateUpdated = DateTime.UtcNow;
        link.UpdatedBy = userId.ToString();
        unitOfWork.Update(link);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(userId, AuditAction.JoinLinkDisabled, nameof(WorkspaceInviteLink),
            $"Join link '{link.Title}' turned off.", businessId: business.Id, entityId: link.Id, cancellationToken: cancellationToken);

        return ApiResponse<bool>.Ok(true, "Join link turned off");
    }

    public async Task<ApiResponse<IReadOnlyCollection<JoinRequestResponse>>> ListRequestsAsync(long userId, long id, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveManagerAsync<IReadOnlyCollection<JoinRequestResponse>>(userId, cancellationToken);
        if (error is not null) return error;

        var rows = await unitOfWork.Query<WorkspaceJoinRequest>()
            .Where(x => x.LinkId == id && x.BusinessId == business.Id && !x.IsDeleted)
            .OrderByDescending(x => x.Id)
            .Take(500)
            .Select(x => new JoinRequestResponse
            {
                Id = x.Id,
                LinkId = x.LinkId,
                FullName = x.FullName,
                EmailAddress = x.EmailAddress,
                PhoneNumber = x.PhoneNumber,
                Status = x.Status,
                AmountPaid = x.AmountPaid,
                PaymentReference = x.PaymentReference,
                PaidAtUtc = x.PaidAtUtc,
                JoinedAtUtc = x.JoinedAtUtc,
                PersonId = x.PersonId,
                DateCreated = x.DateCreated,
                Answers = JoinLinkFields.ReadAnswers(x.AnswersJson)
            })
            .ToListAsync(cancellationToken);

        return ApiResponse<IReadOnlyCollection<JoinRequestResponse>>.Ok(rows);
    }

    // ── Public ─────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<PublicJoinLinkResponse>> GetPublicAsync(string token, CancellationToken cancellationToken = default)
    {
        var link = await FindOpenLinkAsync(token, cancellationToken);
        if (link is null) return LinkClosed<PublicJoinLinkResponse>();

        var taken = await SpotsTakenAsync(link, cancellationToken);
        if (link.MaxJoins is { } max && taken >= max) return LinkFull<PublicJoinLinkResponse>();

        var group = LiveUnit(link);
        int? groupSpots = group is null ? null : await GroupCapacity.SpotsLeftAsync(unitOfWork, group, cancellationToken);
        if (groupSpots is 0) return GroupFull<PublicJoinLinkResponse>(group!);
        int? linkSpots = link.MaxJoins is { } m ? Math.Max(0, m - taken) : null;

        return ApiResponse<PublicJoinLinkResponse>.Ok(new PublicJoinLinkResponse
        {
            Title = link.Title,
            Description = link.Description,
            WorkspaceName = link.Business.BusinessName,
            OrganizationType = link.Business.OrganizationType.ToString(),
            PersonRole = link.PersonRole,
            GrantsLogin = link.GrantsLogin,
            ExpiresAtUtc = link.ExpiresAtUtc,
            FeeAmount = IsPaid(link) ? link.FeeAmount : null,
            Currency = link.Currency,
            SpotsLeft = (linkSpots, groupSpots) switch
            {
                ({ } a, { } b) => Math.Min(a, b),
                ({ } a, null) => a,
                (null, { } b) => b,
                _ => null
            },
            GroupName = group?.Name,
            CustomFields = JoinLinkFields.ReadFields(link.CustomFieldsJson)
        });
    }

    public async Task<ApiResponse<JoinWithLinkResponse>> JoinAsync(string token, JoinWithLinkRequest request, CancellationToken cancellationToken = default)
    {
        var link = await FindOpenLinkAsync(token, cancellationToken);
        if (link is null) return LinkClosed<JoinWithLinkResponse>();
        if (link.MaxJoins is { } max && await SpotsTakenAsync(link, cancellationToken) >= max) return LinkFull<JoinWithLinkResponse>();
        if (LiveUnit(link) is { } group && await GroupCapacity.IsFullAsync(unitOfWork, group, cancellationToken)) return GroupFull<JoinWithLinkResponse>(group);

        var (answers, answerField, answerError) = JoinLinkFields.Validate(JoinLinkFields.ReadFields(link.CustomFieldsJson), request.Answers);
        if (answerError is not null) return Invalid<JoinWithLinkResponse>($"Answers.{answerField}", answerError);
        var answersJson = JoinLinkFields.Write(answers);

        var business = link.Business;
        var email = request.EmailAddress.Trim().ToLowerInvariant();
        var now = DateTime.UtcNow;

        // Same answer whatever happens next, so the form can't be used to learn who is in a workspace.
        var invited = ApiResponse<JoinWithLinkResponse>.Ok(new JoinWithLinkResponse { Next = "invited" }, "Check your email to finish joining.");

        var ownerEmail = await unitOfWork.Query<User>()
            .Where(x => x.Id == business.UserId)
            .Select(x => x.EmailAddress)
            .FirstOrDefaultAsync(cancellationToken);
        if (string.Equals(ownerEmail, email, StringComparison.OrdinalIgnoreCase))
        {
            // The page still gives the usual answer, so it reveals nothing about who owns the workspace.
            // The owner is usually testing their own link: tell them by email why nothing happened.
            if (ShouldNoticeOwner(link.Id, now))
            {
                await SafelyAsync(() => EmailOwnerAsync(business,
                    $"You used your own join link for {business.BusinessName}",
                    $"Someone just filled in your join link \"{link.Title}\" with your own email address, {ownerEmail}.\n\n"
                    + "As the owner you're already in this workspace, so nothing was sent"
                    + (IsPaid(link) ? " and no payment was started" : "")
                    + ". The page still said \"Check your email\" so it never shows who owns a workspace.\n\n"
                    + "To try the link yourself, open it in a private window and use a different email address.",
                    cancellationToken));
            }
            return invited;
        }

        var joinRequest = await unitOfWork.Query<WorkspaceJoinRequest>()
            .Where(x => x.LinkId == link.Id && !x.IsDeleted && x.EmailAddress == email && x.Status != JoinRequestStatus.Cancelled)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (joinRequest is { Status: JoinRequestStatus.Joined }) return invited;

        if (joinRequest is { Status: JoinRequestStatus.Invited })
        {
            // Asked again: resend the email, but not more than once every few minutes.
            var lastInvite = await unitOfWork.Query<StaffInvite>()
                .Where(x => x.JoinRequestId == joinRequest.Id)
                .OrderByDescending(x => x.Id)
                .Select(x => (DateTime?)x.DateCreated)
                .FirstOrDefaultAsync(cancellationToken);
            if (lastInvite is null || lastInvite < now.AddMinutes(-3))
            {
                await SendInviteAsync(joinRequest, link, business, cancellationToken);
            }
            return invited;
        }

        if (joinRequest is null)
        {
            // Check the plan before anyone pays: a workspace at its limit can't take them in.
            var limitReached = await PlanLimitReachedAsync(link, business, email, cancellationToken);
            if (limitReached is not null)
            {
                // Negative key: a separate throttle from the owner-used-own-link notice.
                if (ShouldNoticeOwner(-link.Id, now))
                {
                    var name = request.FullName.Trim();
                    await NotifyOwnerAsync(business, "Join link turned someone away",
                        $"{name} tried to join with '{link.Title}', but {limitReached}", cancellationToken);
                    // Email too: the owner may not open the dashboard while people are being turned away.
                    await SafelyAsync(() => EmailOwnerAsync(business,
                        $"{name} couldn't join {business.BusinessName}: your plan is full",
                        $"{name} ({email}) just tried to join {business.BusinessName} with your join link \"{link.Title}\", "
                        + $"but {limitReached}\n\n"
                        + "They were told the organization can't take new members right now, and nothing was added or charged. "
                        + "Once you upgrade, they can open the same link and join.\n\n"
                        + $"Upgrade your plan: {FrontendBase()}/settings/billing\n\n"
                        + "If more people are turned away we'll email you again, at most every 30 minutes for this link.",
                        cancellationToken));
                }
                return ApiResponse<JoinWithLinkResponse>.Failed(StatusCodes.Status409Conflict,
                    $"{business.BusinessName} can't take new members right now. Please contact them directly.",
                    [new ApiError("WorkspaceFull", "This workspace has reached its plan limit", "token")]);
            }

            joinRequest = new WorkspaceJoinRequest
            {
                LinkId = link.Id,
                BusinessId = business.Id,
                FullName = request.FullName.Trim(),
                EmailAddress = email,
                PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim(),
                AnswersJson = answersJson,
                Status = IsPaid(link) ? JoinRequestStatus.AwaitingPayment : JoinRequestStatus.Invited,
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = now
            };
            await unitOfWork.CreateAsync(joinRequest, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        if (!IsPaid(link) && !link.GrantsLogin)
        {
            await CompleteJoinAsync(joinRequest.Id, cancellationToken);
            return ApiResponse<JoinWithLinkResponse>.Ok(new JoinWithLinkResponse { Next = "joined" }, $"You've joined {business.BusinessName}.");
        }

        if (!IsPaid(link))
        {
            await SendInviteAsync(joinRequest, link, business, cancellationToken);
            await NotifyOwnerAsync(business, "Someone used your join link",
                $"{joinRequest.FullName} asked to join with '{link.Title}'. They're in once they confirm their email.",
                cancellationToken);
            return invited;
        }

        // Paid link: a fresh Paystack reference each attempt, so an abandoned checkout can be retried.
        if (!paystack.IsConfigured)
        {
            return ApiResponse<JoinWithLinkResponse>.Failed(StatusCodes.Status503ServiceUnavailable,
                "Payments aren't available right now. Please try again later.",
                [new ApiError("PaymentsUnavailable", "Online payments aren't available right now", null)]);
        }

        joinRequest.PaymentReference = ReferencePrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(10)).ToLowerInvariant();
        joinRequest.Status = JoinRequestStatus.AwaitingPayment;
        joinRequest.AnswersJson = answersJson;
        joinRequest.DateUpdated = now;
        joinRequest.UpdatedBy = SystemActor;
        unitOfWork.Update(joinRequest);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var callback = $"{FrontendBase()}/join/{link.Token}/done?reference={Uri.EscapeDataString(joinRequest.PaymentReference)}";
        string paymentUrl;
        try
        {
            paymentUrl = await paystack.InitializeTransactionAsync(
                email,
                (long)Math.Round(link.FeeAmount!.Value * 100m),
                joinRequest.PaymentReference,
                callback,
                new Dictionary<string, string>
                {
                    ["purpose"] = "workspace_join",
                    ["workspace"] = business.BusinessName,
                    ["link"] = link.Title
                },
                cancellationToken);
        }
        catch (Exception ex) when (ex is PaystackApiException or HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Paystack checkout for join request {JoinRequestId} could not start.", joinRequest.Id);
            return ApiResponse<JoinWithLinkResponse>.Failed(StatusCodes.Status502BadGateway,
                "We couldn't start the payment. Please try again.",
                [new ApiError("PaymentStartFailed", "We couldn't start the payment. Please try again.", null)]);
        }

        return ApiResponse<JoinWithLinkResponse>.Ok(new JoinWithLinkResponse
        {
            Next = "payment",
            PaymentUrl = paymentUrl,
            Reference = joinRequest.PaymentReference
        }, "Continue to payment");
    }

    public async Task<(ApiResponse<JoinPaymentStatusResponse> Response, bool Retry)> ConfirmPaymentAsync(
        string reference, CancellationToken cancellationToken = default)
    {
        var clean = (reference ?? string.Empty).Trim();
        if (!clean.StartsWith(ReferencePrefix, StringComparison.Ordinal))
            return (NotFound<JoinPaymentStatusResponse>("Payment"), false);

        await PaymentLock.WaitAsync(cancellationToken);
        try
        {
            var joinRequest = await unitOfWork.Query<WorkspaceJoinRequest>()
                .Include(x => x.Link)
                .Include(x => x.Business)
                .FirstOrDefaultAsync(x => x.PaymentReference == clean && !x.IsDeleted, cancellationToken);
            if (joinRequest is null) return (NotFound<JoinPaymentStatusResponse>("Payment"), false);

            if (joinRequest.PaidAtUtc.HasValue) return (Status(joinRequest, "paid"), false);

            PaystackTransaction? transaction;
            try
            {
                transaction = await paystack.VerifyTransactionAsync(clean, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                logger.LogWarning(ex, "Couldn't verify join payment {Reference} with Paystack.", clean);
                return (Status(joinRequest, "pending"), true);
            }

            if (transaction is null) return (Status(joinRequest, "pending"), false);
            if (!string.Equals(transaction.Status, "success", StringComparison.OrdinalIgnoreCase))
            {
                var failed = transaction.Status is "failed" or "abandoned" or "reversed";
                return (Status(joinRequest, failed ? "failed" : "pending"), false);
            }

            var link = joinRequest.Link;
            var expectedMinor = (long)Math.Round((link.FeeAmount ?? 0m) * 100m);
            var paidMinor = transaction.RequestedAmountMinor ?? transaction.AmountMinor;
            if (paidMinor < expectedMinor || !string.Equals(transaction.Currency, link.Currency, StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning("Join payment {Reference} paid {Paid} {Currency}, expected {Expected}.", clean, paidMinor, transaction.Currency, expectedMinor);
                return (Status(joinRequest, "failed"), false);
            }

            var business = joinRequest.Business;
            var now = DateTime.UtcNow;
            var amount = paidMinor / 100m;
            var person = await EnsurePersonAsync(business, link, joinRequest, cancellationToken);

            var entry = new OrgLedgerEntry
            {
                BusinessId = business.Id,
                EntryType = link.FeeEntryType,
                Amount = amount,
                Currency = link.Currency,
                OccurredAtUtc = now,
                PersonId = person.Id,
                Reference = clean,
                Notes = $"Join fee: {link.Title}",
                Status = OrgLedgerEntryStatus.Recorded,
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = now
            };
            await unitOfWork.CreateAsync(entry, cancellationToken);
            await CheckoutInflows.RecordAsync(unitOfWork, clean, transaction, business.Id, entry,
                joinRequest.FullName, $"Join fee: {link.Title}", cancellationToken);

            joinRequest.AmountPaid = amount;
            joinRequest.PaidAtUtc = now;
            joinRequest.Status = JoinRequestStatus.Invited;
            joinRequest.PersonId = person.Id;
            joinRequest.DateUpdated = now;
            joinRequest.UpdatedBy = SystemActor;
            unitOfWork.Update(joinRequest);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            joinRequest.LedgerEntryId = entry.Id;
            unitOfWork.Update(joinRequest);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            if (link.GrantsLogin) await SendInviteAsync(joinRequest, link, business, cancellationToken);
            else await CompleteJoinAsync(joinRequest.Id, cancellationToken);
            await SafelyAsync(() => orgEmails.PaymentReceiptAsync(business, entry, cancellationToken, ignoreSettings: true));

            var money = Money(amount, link.Currency);
            await auditLogService.LogAsync(business.UserId, AuditAction.JoinLinkPaid, nameof(WorkspaceJoinRequest),
                $"{joinRequest.FullName} paid {money} to join with '{link.Title}'.",
                businessId: business.Id, entityId: joinRequest.Id, cancellationToken: cancellationToken);
            await NotifyOwnerAsync(business, "Join fee received",
                link.GrantsLogin
                    ? $"{joinRequest.FullName} paid {money} with '{link.Title}'. We've emailed them an invite to finish joining."
                    : $"{joinRequest.FullName} paid {money} with '{link.Title}' and is now on your people list.",
                cancellationToken);
            await SafelyAsync(() => EmailOwnerAsync(business,
                $"{joinRequest.FullName} paid {money} to join {business.BusinessName}",
                $"{joinRequest.FullName} ({joinRequest.EmailAddress}) paid {money} through your join link \"{link.Title}\".\n\n"
                + $"It's recorded in your ledger as {link.FeeEntryType.ToString().ToLowerInvariant()} (reference {clean}) and will be included in your next payout.\n\n"
                + (link.GrantsLogin
                    ? "We've emailed them an invite to set up their login."
                    : "They're on your people list now."),
                cancellationToken));

            return (Status(joinRequest, "paid"), false);
        }
        finally
        {
            PaymentLock.Release();
        }
    }

    // ── Accepting the invite ───────────────────────────────────────────────────

    public async Task<string?> CheckCanAcceptAsync(long joinRequestId, CancellationToken cancellationToken = default)
    {
        var joinRequest = await unitOfWork.Query<WorkspaceJoinRequest>()
            .Include(x => x.Link).ThenInclude(x => x.Unit)
            .FirstOrDefaultAsync(x => x.Id == joinRequestId && !x.IsDeleted, cancellationToken);
        if (joinRequest is null || joinRequest.Status == JoinRequestStatus.Cancelled) return "This invite is no longer valid.";
        if (joinRequest.Status == JoinRequestStatus.Joined) return null;

        // Paid joiners already hold a place; free ones need one left.
        if (joinRequest.PaidAtUtc.HasValue) return null;
        var link = joinRequest.Link;
        if (link.IsDeleted || !link.IsActive || link.ExpiresAtUtc <= DateTime.UtcNow) return "This join link has closed.";
        if (link.MaxJoins is { } max && await SpotsTakenAsync(link, cancellationToken) >= max) return "This join link is full.";
        if (LiveUnit(link) is { } group
            && !(joinRequest.PersonId is { } personId && await GroupCapacity.IsMemberAsync(unitOfWork, group.Id, personId, cancellationToken))
            && await GroupCapacity.IsFullAsync(unitOfWork, group, cancellationToken))
        {
            return $"{group.Name} is full.";
        }
        return null;
    }

    public async Task CompleteJoinAsync(long joinRequestId, CancellationToken cancellationToken = default)
    {
        var joinRequest = await unitOfWork.Query<WorkspaceJoinRequest>()
            .Include(x => x.Link).ThenInclude(x => x.Unit)
            .Include(x => x.Business)
            .FirstOrDefaultAsync(x => x.Id == joinRequestId && !x.IsDeleted, cancellationToken);
        if (joinRequest is null || joinRequest.Status == JoinRequestStatus.Joined) return;

        var link = joinRequest.Link;
        var business = joinRequest.Business;
        var now = DateTime.UtcNow;
        var person = await EnsurePersonAsync(business, link, joinRequest, cancellationToken);

        joinRequest.Status = JoinRequestStatus.Joined;
        joinRequest.JoinedAtUtc = now;
        joinRequest.PersonId = person.Id;
        joinRequest.DateUpdated = now;
        joinRequest.UpdatedBy = SystemActor;
        unitOfWork.Update(joinRequest);

        link.JoinedCount += 1;
        link.DateUpdated = now;
        link.UpdatedBy = SystemActor;
        unitOfWork.Update(link);

        // A group link also puts them in the group. The limit was checked before they could join or pay,
        // so someone who got through (or paid) is added even if the group filled up in between.
        var group = LiveUnit(link);
        // A person can be in any number of groups; only the same group twice is ruled out.
        var membership = group is null
            ? null
            : await unitOfWork.Query<OrgUnitMembership>()
                .FirstOrDefaultAsync(x => x.UnitId == group.Id && x.PersonId == person.Id, cancellationToken);
        if (membership is { IsDeleted: true })
        {
            // Removed from the group earlier and back through the link: bring the old row back
            // ((UnitId, PersonId) is unique, removed rows included).
            membership.IsDeleted = false;
            membership.IsActive = true;
            membership.DateDeleted = null;
            membership.Notes = $"Rejoined with the link \"{link.Title}\"";
            membership.DateUpdated = now;
            membership.UpdatedBy = SystemActor;
            unitOfWork.Update(membership);
        }
        else if (group is not null && membership is null)
        {
            await unitOfWork.CreateAsync(new OrgUnitMembership
            {
                BusinessId = business.Id,
                UnitId = group.Id,
                PersonId = person.Id,
                Notes = $"Joined with the link \"{link.Title}\"",
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = now
            }, cancellationToken);
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await SafelyAsync(() => orgEmails.WelcomeAsync(business, person, cancellationToken));
        await auditLogService.LogAsync(business.UserId, AuditAction.JoinLinkJoined, nameof(WorkspaceJoinRequest),
            $"{joinRequest.FullName} joined with '{link.Title}'.",
            businessId: business.Id, entityId: joinRequest.Id, cancellationToken: cancellationToken);
        await NotifyOwnerAsync(business, "New member joined",
            group is null
                ? $"{joinRequest.FullName} joined with '{link.Title}'."
                : $"{joinRequest.FullName} joined {group.Name} with '{link.Title}'.",
            cancellationToken);
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    /// <summary>Gives the person a Member login in this workspace (as a pending staff record) and emails the invite.</summary>
    private async Task SendInviteAsync(WorkspaceJoinRequest joinRequest, WorkspaceInviteLink link, Business business, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var email = joinRequest.EmailAddress;

        var staff = await unitOfWork.Query<Staff>()
            .FirstOrDefaultAsync(x => x.BusinessId == business.Id && !x.IsDeleted && x.EmailAddress.ToLower() == email, cancellationToken);

        if (staff is not null && string.Equals(staff.InviteStatus, "Accepted", StringComparison.OrdinalIgnoreCase))
        {
            // Already has a login here: nothing to confirm, they're in.
            joinRequest.StaffId = staff.Id;
            unitOfWork.Update(joinRequest);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await CompleteJoinAsync(joinRequest.Id, cancellationToken);
            return;
        }

        if (staff is null)
        {
            var memberRole = await JoinerRoleAsync(link, business.Id, now, cancellationToken);

            staff = new Staff
            {
                FullName = joinRequest.FullName,
                EmailAddress = email,
                PhoneNumber = joinRequest.PhoneNumber,
                BusinessId = business.Id,
                RoleId = memberRole.Id,
                HasAccessToAllStores = false,
                Notes = $"Joined with the link \"{link.Title}\"",
                InviteStatus = "Pending",
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = now
            };
            await unitOfWork.CreateAsync(staff, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        var open = await unitOfWork.Query<StaffInvite>()
            .Where(x => x.StaffId == staff.Id && !x.IsDeleted && x.AcceptedAtUtc == null)
            .ToListAsync(cancellationToken);
        foreach (var old in open)
        {
            old.IsDeleted = true;
            old.IsActive = false;
            old.DateDeleted = now;
            old.UpdatedBy = SystemActor;
            unitOfWork.Update(old);
        }

        var invite = new StaffInvite
        {
            StaffId = staff.Id,
            BusinessId = business.Id,
            InvitedByUserId = link.CreatedByUserId,
            EmailAddress = email,
            Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(),
            ExpiresAtUtc = now.AddDays(Math.Max(1, appOptions.Value.StaffInviteExpiryDays)),
            JoinRequestId = joinRequest.Id,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };
        await unitOfWork.CreateAsync(invite, cancellationToken);

        joinRequest.StaffId = staff.Id;
        joinRequest.Status = JoinRequestStatus.Invited;
        joinRequest.DateUpdated = now;
        joinRequest.UpdatedBy = SystemActor;
        unitOfWork.Update(joinRequest);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        try
        {
            await emailProvider.SendAsync(
                EmailTemplates.StaffInvite(email, joinRequest.FullName, business.BusinessName,
                    $"{FrontendBase()}/invite/{invite.Token}", invite.ExpiresAtUtc, emailOptions),
                cancellationToken);
        }
        catch (Exception ex)
        {
            // The invite stays valid; the person can ask again from the link to get a new email.
            logger.LogError(ex, "Join invite email for request {JoinRequestId} failed.", joinRequest.Id);
            if (emailOptions.Value.FailOnError) throw;
        }
    }

    /// <summary>The person's entry in the workspace's people list, matched by email or created.</summary>
    /// <summary>Why the plan can't take this person in, or null if it can. Someone already on the list doesn't add to it.</summary>
    private async Task<string?> PlanLimitReachedAsync(WorkspaceInviteLink link, Business business, string email, CancellationToken cancellationToken)
    {
        var limits = await PlanLimits.ForBusinessAsync(unitOfWork, business.Id, cancellationToken);

        if (limits.MaxPeople is { } maxPeople
            && !await unitOfWork.Query<OrgPerson>().AnyAsync(x => x.BusinessId == business.Id && !x.IsDeleted && x.Email != null && x.Email.ToLower() == email, cancellationToken)
            && await PlanLimits.CountPeopleAsync(unitOfWork, business.Id, cancellationToken) >= maxPeople)
        {
            return $"your plan's limit of {maxPeople:N0} {(maxPeople == 1 ? "person" : "people")} has been reached. Upgrade your plan to let more people join.";
        }

        if (link.GrantsLogin && limits.MaxStaff is { } maxStaff
            && !await unitOfWork.Query<Staff>().AnyAsync(x => x.BusinessId == business.Id && !x.IsDeleted && x.EmailAddress.ToLower() == email, cancellationToken)
            && await PlanLimits.CountStaffAsync(unitOfWork, business, cancellationToken) >= maxStaff)
        {
            return $"your plan's limit of {maxStaff:N0} team {(maxStaff == 1 ? "member" : "members")} has been reached. Upgrade your plan to let more people join.";
        }

        return null;
    }

    private async Task<OrgPerson> EnsurePersonAsync(Business business, WorkspaceInviteLink link, WorkspaceJoinRequest joinRequest, CancellationToken cancellationToken)
    {
        if (joinRequest.PersonId is { } personId)
        {
            var linked = await unitOfWork.Query<OrgPerson>()
                .FirstOrDefaultAsync(x => x.Id == personId && !x.IsDeleted, cancellationToken);
            if (linked is not null) return linked;
        }

        var email = joinRequest.EmailAddress;
        var existing = await unitOfWork.Query<OrgPerson>()
            .FirstOrDefaultAsync(x => x.BusinessId == business.Id && !x.IsDeleted && x.Email != null && x.Email.ToLower() == email, cancellationToken);
        if (existing is not null)
        {
            var extra = AnswerNotes(joinRequest, existing.Notes);
            if (extra.Length > 0)
            {
                existing.Notes = string.IsNullOrWhiteSpace(existing.Notes) ? extra : $"{existing.Notes}\n{extra}";
                existing.DateUpdated = DateTime.UtcNow;
                existing.UpdatedBy = SystemActor;
                unitOfWork.Update(existing);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            if (existing.Status != OrgRecordStatus.Active || existing.MembershipStatus is OrgMembershipStatus.Lapsed or OrgMembershipStatus.Pending or OrgMembershipStatus.Inactive)
            {
                existing.Status = OrgRecordStatus.Active;
                if (existing.MembershipStatus.HasValue) existing.MembershipStatus = OrgMembershipStatus.Active;
                existing.DateUpdated = DateTime.UtcNow;
                existing.UpdatedBy = SystemActor;
                unitOfWork.Update(existing);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
            return existing;
        }

        var person = new OrgPerson
        {
            BusinessId = business.Id,
            FullName = joinRequest.FullName,
            Email = email,
            Phone = joinRequest.PhoneNumber,
            Role = link.PersonRole,
            Status = OrgRecordStatus.Active,
            MembershipStatus = link.PersonRole == OrgPersonRole.Member ? OrgMembershipStatus.Active : null,
            Notes = $"Joined with the link \"{link.Title}\"",
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow
        };
        var answerNotes = AnswerNotes(joinRequest, person.Notes);
        if (answerNotes.Length > 0) person.Notes = $"{person.Notes}\n{answerNotes}";
        await unitOfWork.CreateAsync(person, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return person;
    }

    /// <summary>People who have joined, plus paid joiners who haven't confirmed yet (they've bought a place).</summary>
    private async Task<int> SpotsTakenAsync(WorkspaceInviteLink link, CancellationToken cancellationToken)
    {
        var reserved = await unitOfWork.Query<WorkspaceJoinRequest>()
            .CountAsync(x => x.LinkId == link.Id && !x.IsDeleted && x.Status == JoinRequestStatus.Invited && x.PaidAtUtc != null, cancellationToken);
        return link.JoinedCount + reserved;
    }

    private async Task<Dictionary<long, int>> PendingCountsAsync(List<long> linkIds, CancellationToken cancellationToken) =>
        await unitOfWork.Query<WorkspaceJoinRequest>()
            .Where(x => linkIds.Contains(x.LinkId) && !x.IsDeleted
                        && (x.Status == JoinRequestStatus.Invited || x.Status == JoinRequestStatus.AwaitingPayment))
            .GroupBy(x => x.LinkId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

    private async Task<Dictionary<long, int>> ReservedCountsAsync(List<long> linkIds, CancellationToken cancellationToken) =>
        await unitOfWork.Query<WorkspaceJoinRequest>()
            .Where(x => linkIds.Contains(x.LinkId) && !x.IsDeleted && x.Status == JoinRequestStatus.Invited && x.PaidAtUtc != null)
            .GroupBy(x => x.LinkId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

    private Task<WorkspaceInviteLink?> FindOpenLinkAsync(string token, CancellationToken cancellationToken)
    {
        var clean = (token ?? string.Empty).Trim().ToLowerInvariant();
        var now = DateTime.UtcNow;
        return unitOfWork.Query<WorkspaceInviteLink>()
            .Include(x => x.Business)
            .Include(x => x.Unit)
            .FirstOrDefaultAsync(x => x.Token == clean && x.IsActive && !x.IsDeleted && x.ExpiresAtUtc > now
                                      && !x.Business.IsDeleted && x.Business.IsActive, cancellationToken);
    }

    private async Task<(Business Business, ApiResponse<T>? Error)> ResolveManagerAsync<T>(long userId, CancellationToken cancellationToken)
    {
        var business = await permissionAccess.ResolveBusinessAsync(userId, cancellationToken);
        if (business is null)
        {
            return (null!, ApiResponse<T>.Failed(StatusCodes.Status404NotFound, "Workspace not found",
                [new ApiError("BusinessNotFound", "No workspace for this user", null)]));
        }

        if (!await permissionAccess.HasPermissionAsync(userId, business.Id, ManagePermission, cancellationToken))
        {
            return (null!, ApiResponse<T>.Failed(StatusCodes.Status403Forbidden, "Permission denied",
                [new ApiError("PermissionDenied", $"Missing permission: {ManagePermission}", "permission")]));
        }

        return (business, null);
    }

    private static ApiResponse<T>? Validate<T>(SaveJoinLinkRequest request, bool isUpdate = false)
    {
        var expires = DateTime.SpecifyKind(request.ExpiresAtUtc, DateTimeKind.Utc);
        if (!isUpdate && expires <= DateTime.UtcNow.AddMinutes(5))
            return Invalid<T>("ExpiresAtUtc", "Pick an end date in the future.");
        if (expires > DateTime.UtcNow.AddYears(1).AddDays(1))
            return Invalid<T>("ExpiresAtUtc", "A link can stay open for up to a year.");
        if (request.FeeAmount is > 0 and < 100)
            return Invalid<T>("FeeAmount", "The smallest fee is ₦100.");
        if (request.FeeAmount is > 0 && !FeeTypes.Contains(request.FeeEntryType))
            return Invalid<T>("FeeEntryType", "Record the fee as dues, a contribution, a donation or giving.");
        if (!Enum.IsDefined(request.PersonRole))
            return Invalid<T>("PersonRole", "Pick who joiners become.");
        if (request.CustomFields is not null && JoinLinkFields.Normalize(request.CustomFields).Error is { } fieldError)
            return Invalid<T>("CustomFields", fieldError);
        return null;
    }

    private static void Apply(WorkspaceInviteLink link, SaveJoinLinkRequest request)
    {
        link.Title = request.Title.Trim();
        link.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        link.PersonRole = request.PersonRole;
        link.GrantsLogin = request.GrantsLogin;
        link.ExpiresAtUtc = DateTime.SpecifyKind(request.ExpiresAtUtc, DateTimeKind.Utc);
        link.MaxJoins = request.MaxJoins;
        link.FeeAmount = request.FeeAmount is > 0 ? Math.Round(request.FeeAmount.Value, 2) : null;
        link.FeeEntryType = request.FeeAmount is > 0 ? request.FeeEntryType : OrgLedgerEntryType.Dues;
        link.Currency = "NGN";
        // Null leaves the questions as they are, so older clients don't wipe them.
        if (request.CustomFields is not null)
            link.CustomFieldsJson = JoinLinkFields.Write(JoinLinkFields.Normalize(request.CustomFields).Fields);
    }

    private static bool IsPaid(WorkspaceInviteLink link) => link.FeeAmount is > 0;

    /// <summary>Notes stop at 2,000 characters, so the answers get whatever room is left.</summary>
    private const int PersonNotesLimit = 2000;

    private static string AnswerNotes(WorkspaceJoinRequest joinRequest, string? currentNotes)
    {
        var answers = JoinLinkFields.ReadAnswers(joinRequest.AnswersJson);
        if (answers.Count == 0) return string.Empty;
        var used = string.IsNullOrWhiteSpace(currentNotes) ? 0 : currentNotes.Length + 1;
        return JoinLinkFields.AsNotes(answers, PersonNotesLimit - used);
    }

    private JoinLinkResponse MapLink(WorkspaceInviteLink link, int pending, int reserved, bool groupFull = false) => new()
    {
        Id = link.Id,
        Title = link.Title,
        Description = link.Description,
        Token = link.Token,
        Url = $"{FrontendBase()}/join/{link.Token}",
        PersonRole = link.PersonRole,
        GrantsLogin = link.GrantsLogin,
        ExpiresAtUtc = link.ExpiresAtUtc,
        MaxJoins = link.MaxJoins,
        JoinedCount = link.JoinedCount,
        PendingCount = pending,
        FeeAmount = link.FeeAmount,
        Currency = link.Currency,
        FeeEntryType = link.FeeEntryType,
        IsActive = link.IsActive,
        IsOpen = link.IsActive && link.ExpiresAtUtc > DateTime.UtcNow && !groupFull
                 && (link.MaxJoins is not { } max || link.JoinedCount + reserved < max),
        DateCreated = link.DateCreated,
        CustomFields = JoinLinkFields.ReadFields(link.CustomFieldsJson),
        RoleId = link.Role is { IsDeleted: false } ? link.RoleId : null,
        RoleName = link.Role is { IsDeleted: false } role ? role.Name : MemberRoleName,
        UnitId = LiveUnit(link)?.Id,
        UnitName = LiveUnit(link)?.Name
    };

    /// <summary>The link's group, unless it has since been deleted (then the link adds people to the workspace only).</summary>
    private static OrgUnit? LiveUnit(WorkspaceInviteLink link) => link.Unit is { IsDeleted: false } unit ? unit : null;

    private async Task<(OrgUnit? Unit, ApiResponse<T>? Error)> ResolveLinkUnitAsync<T>(
        long businessId, long? unitId, CancellationToken cancellationToken)
    {
        if (unitId is null or <= 0) return (null, null);
        var unit = await unitOfWork.Query<OrgUnit>()
            .FirstOrDefaultAsync(x => x.Id == unitId && x.BusinessId == businessId && !x.IsDeleted, cancellationToken);
        return unit is null
            ? (null, Invalid<T>(nameof(SaveJoinLinkRequest.UnitId), "Pick one of your workspace's groups."))
            : (unit, null);
    }

    private static ApiResponse<JoinPaymentStatusResponse> Status(WorkspaceJoinRequest joinRequest, string status) =>
        ApiResponse<JoinPaymentStatusResponse>.Ok(new JoinPaymentStatusResponse
        {
            Status = status,
            GrantsLogin = joinRequest.Link.GrantsLogin,
            WorkspaceName = joinRequest.Business.BusinessName,
            EmailAddress = MaskEmail(joinRequest.EmailAddress),
            AmountPaid = joinRequest.AmountPaid,
            Currency = joinRequest.Link.Currency
        });

    private string FrontendBase() =>
        string.IsNullOrWhiteSpace(appOptions.Value.FrontendBaseUrl) ? "http://localhost:3000" : appOptions.Value.FrontendBaseUrl.TrimEnd('/');

    private async Task NotifyOwnerAsync(Business business, string title, string message, CancellationToken cancellationToken) =>
        await SafelyAsync(() => notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = business.UserId,
            BusinessId = business.Id,
            Type = NotificationType.StaffAdded,
            Title = title,
            Message = message,
            ActionUrl = "/join-links"
        }, cancellationToken));

    private async Task EmailOwnerAsync(Business business, string subject, string body, CancellationToken cancellationToken)
    {
        var template = emailOptions.Value.Resend.Templates.OrgAnnouncement;
        if (string.IsNullOrWhiteSpace(template)) return;

        var owner = await unitOfWork.Query<User>()
            .Where(u => u.Id == business.UserId && !u.IsDeleted)
            .Select(u => new { u.EmailAddress, u.FullName })
            .FirstOrDefaultAsync(cancellationToken);
        if (owner is null || string.IsNullOrWhiteSpace(owner.EmailAddress)) return;

        var first = owner.FullName?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "there";
        emailQueue.Enqueue(new EmailMessage
        {
            To = owner.EmailAddress,
            Subject = subject,
            TemplateAlias = template,
            Kind = "join-link-owner",
            BusinessId = business.Id,
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = WebUtility.HtmlEncode(first),
                ["organizationName"] = "AutVent",
                ["year"] = DateTime.UtcNow.Year,
                ["title"] = WebUtility.HtmlEncode(subject),
                ["bodyHtml"] = WebUtility.HtmlEncode(body).Replace("\n", "<br />")
            }
        });
    }

    private async Task SafelyAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "A join-link follow-up (email or notification) failed.");
        }
    }

    private static string Money(decimal amount, string currency) =>
        (string.Equals(currency, "NGN", StringComparison.OrdinalIgnoreCase) ? "₦" : currency + " ")
        + amount.ToString(amount % 1 == 0 ? "N0" : "N2", System.Globalization.CultureInfo.GetCultureInfo("en-NG"));

    private static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 1) return email;
        return email[0] + new string('•', Math.Min(6, at - 1)) + email[at..];
    }

    private static ApiResponse<T> Invalid<T>(string field, string message) =>
        ApiResponse<T>.Failed(StatusCodes.Status400BadRequest, message, [new ApiError("Invalid" + field, message, field)]);

    private static ApiResponse<T> NotFound<T>(string label) =>
        ApiResponse<T>.Failed(StatusCodes.Status404NotFound, $"{label} not found", [new ApiError("NotFound", $"{label} was not found", "id")]);

    private static ApiResponse<T> LinkClosed<T>() =>
        ApiResponse<T>.Failed(StatusCodes.Status404NotFound, "This join link has expired or been turned off",
            [new ApiError("JoinLinkClosed", "Join link is invalid, expired or turned off", "token")]);

    private static ApiResponse<T> LinkFull<T>() =>
        ApiResponse<T>.Failed(StatusCodes.Status410Gone, "This join link is full",
            [new ApiError("JoinLinkFull", "Join link has reached its limit", "token")]);

    /// <summary>The link still has room, but the group it adds people to doesn't.</summary>
    private static ApiResponse<T> GroupFull<T>(OrgUnit group) =>
        ApiResponse<T>.Failed(StatusCodes.Status410Gone, $"{group.Name} is full",
            [new ApiError("JoinGroupFull", $"{group.Name} is full", "token")]);

    /// <summary>
    /// The workspace's own Member role, made the first time someone joins with a login.
    /// It only opens the dashboard; owners can widen it under roles like any other.
    /// </summary>
    /// <summary>
    /// The role a link may hand out: one of this workspace's own roles, never Owner. Null in, null out
    /// (the limited Member role is used).
    /// </summary>
    private async Task<(Role? Role, ApiResponse<T>? Error)> ResolveLinkRoleAsync<T>(
        long businessId, long? roleId, CancellationToken cancellationToken)
    {
        if (roleId is null or <= 0) return (null, null);
        var role = await unitOfWork.Query<Role>()
            .FirstOrDefaultAsync(x => x.Id == roleId && x.BusinessId == businessId && !x.IsDeleted && x.IsActive, cancellationToken);
        if (role is null || string.Equals(role.Name, OwnerRoleName, StringComparison.OrdinalIgnoreCase))
            return (null, Invalid<T>(nameof(SaveJoinLinkRequest.RoleId), "Pick one of your workspace's roles for joiners."));
        return (role, null);
    }

    /// <summary>The link's role if it's still there, otherwise the limited Member role.</summary>
    private async Task<Role> JoinerRoleAsync(WorkspaceInviteLink link, long businessId, DateTime now, CancellationToken cancellationToken)
    {
        if (link.RoleId is { } roleId)
        {
            var role = await unitOfWork.Query<Role>()
                .FirstOrDefaultAsync(x => x.Id == roleId && x.BusinessId == businessId && !x.IsDeleted && x.IsActive, cancellationToken);
            if (role is not null && !string.Equals(role.Name, OwnerRoleName, StringComparison.OrdinalIgnoreCase)) return role;
        }
        return await EnsureMemberRoleAsync(businessId, now, cancellationToken);
    }

    private async Task<Role> EnsureMemberRoleAsync(long businessId, DateTime now, CancellationToken cancellationToken)
    {
        var role = await unitOfWork.Query<Role>()
            .FirstOrDefaultAsync(x => x.BusinessId == businessId && x.Name == MemberRoleName && !x.IsDeleted, cancellationToken);
        if (role is not null) return role;

        role = new Role
        {
            BusinessId = businessId,
            Name = MemberRoleName,
            Description = "Joined with a workspace link. Can sign in and see the dashboard.",
            IsDefault = false,
            // Opens no modules until the owner chooses what members can see.
            AllowedModulesJson = "[]",
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now
        };
        await unitOfWork.CreateAsync(role, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var permissionId = await unitOfWork.Query<Permission>()
            .Where(x => x.Name == MemberPermission && x.IsActive && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (permissionId is not null)
        {
            await unitOfWork.CreateAsync(new RolePermission
            {
                RoleId = role.Id,
                PermissionId = permissionId.Value,
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = now
            }, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return role;
    }
}
