using System.Security.Cryptography;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Payments;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public interface IReconciliationService
{
    Task<ApiResponse<InboundTransferListResponse>> GetInflowsAsync(InboundTransferQuery query, CancellationToken cancellationToken = default);
    Task<ApiResponse<InboundTransferResponse>> AssignInflowAsync(long adminUserId, long id, AssignInboundTransferRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<InboundTransferResponse>> IgnoreInflowAsync(long adminUserId, long id, IgnoreInboundTransferRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pull in a Paystack payment that never reached reconciliation (a missed webhook, or a payment from
    /// before checkout payments were recorded here). Paystack is asked for the real amount; nothing is typed in.
    /// </summary>
    Task<ApiResponse<InboundTransferResponse>> RecordPaymentAsync(long adminUserId, RecordPaystackPaymentRequest request, CancellationToken cancellationToken = default);

    Task<ApiResponse<WorkspaceBalanceListResponse>> GetBalancesAsync(string? search, CancellationToken cancellationToken = default);
    Task<ApiResponse<PagedResponse<PayoutResponse>>> GetPayoutsAsync(PayoutQuery query, CancellationToken cancellationToken = default);
    Task<ApiResponse<IReadOnlyCollection<BankOptionResponse>>> GetBanksAsync(CancellationToken cancellationToken = default);
    Task<ApiResponse<ResolvedPayoutAccountResponse>> ResolvePayoutAccountAsync(ResolvePayoutAccountRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<PayoutResponse>> CreatePayoutAsync(long adminUserId, CreatePayoutRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<PayoutResponse>> FinalizePayoutAsync(long adminUserId, long id, FinalizePayoutRequest request, CancellationToken cancellationToken = default);
    /// <summary>Ask Paystack to send a payout's OTP again, e.g. when it expired or never arrived.</summary>
    Task<ApiResponse<PayoutResponse>> ResendPayoutOtpAsync(long adminUserId, long id, CancellationToken cancellationToken = default);
    /// <summary>
    /// Call off a payout that Paystack never sent (still waiting for its OTP, or Paystack has no record of it) and give
    /// the amount back to the workspace's balance. Refused while Paystack may still be sending it, or once it's paid.
    /// </summary>
    Task<ApiResponse<PayoutResponse>> CancelPayoutAsync(long adminUserId, long id, CancelPayoutRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<PayoutResponse>> RefreshPayoutAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>
    /// The workspace asks for a withdrawal. Nothing is sent: it waits, with the amount held, until an admin
    /// approves or rejects it. The caller has already checked the user may do this for the workspace.
    /// </summary>
    Task<ApiResponse<PayoutResponse>> RequestWithdrawalAsync(long userId, long businessId, RequestWithdrawalRequest request, CancellationToken cancellationToken = default);

    /// <summary>An admin approves a withdrawal request: AutVent sends the amount less the fee by Paystack transfer.</summary>
    Task<ApiResponse<PayoutResponse>> ApproveWithdrawalAsync(long adminUserId, long id, ApproveWithdrawalRequest request, CancellationToken cancellationToken = default);

    /// <summary>An admin turns a withdrawal request down; the money is available again.</summary>
    Task<ApiResponse<PayoutResponse>> RejectWithdrawalAsync(long adminUserId, long id, RejectWithdrawalRequest request, CancellationToken cancellationToken = default);

    /// <summary>A Paystack transfer.* event: ask Paystack for the real status and apply it.</summary>
    Task<ApiResponse<PayoutResponse>> SyncPayoutFromWebhookAsync(string reference, CancellationToken cancellationToken = default);

    /// <summary>The charge per workspace withdrawal and the smallest one, as the admin last set them.</summary>
    Task<WithdrawalSettingsResponse> GetWithdrawalSettingsAsync(CancellationToken cancellationToken = default);
    Task<ApiResponse<WithdrawalSettingsResponse>> SaveWithdrawalSettingsAsync(long adminUserId, SaveWithdrawalSettingsRequest request, CancellationToken cancellationToken = default);
}

/// <summary>What a workspace's withdrawal costs and the least it can ask for, in naira.</summary>
public static class WorkspaceWithdrawalRules
{
    /// <summary>Used until an admin saves their own (PlatformSetting "workspace-withdrawals").</summary>
    public const decimal DefaultFee = 200m;
    public const decimal DefaultMinimum = 2000m;
    public const string SettingsKey = "workspace-withdrawals";
    /// <summary>The least that must reach the bank after the fee.</summary>
    public const decimal LeastToSend = 100m;
    public const decimal MaxFee = 100_000m;
    public const decimal MaxMinimum = 10_000_000m;

    /// <summary>Payouts whose amount is spoken for: waiting for approval, on their way, or paid.</summary>
    /// <remarks>A List, not an array: in a database query, array.Contains binds to a span overload EF Core can't translate.</remarks>
    public static readonly List<PayoutStatus> HeldStatuses =
        [PayoutStatus.PendingApproval, PayoutStatus.Processing, PayoutStatus.AwaitingOtp, PayoutStatus.Paid];
}

/// <summary>
/// Money AutVent holds for workspaces: transfers into their Paystack virtual accounts (inflows)
/// and what we send on to their own bank accounts (payouts). Admin only.
/// </summary>
public sealed class ReconciliationService(
    IUnitOfWork unitOfWork,
    IPaystackClient paystack,
    IAuditLogService auditLogService,
    IDonationLinkService donationLinks,
    IJoinLinkService joinLinks,
    IOrgService orgService,
    AutVent.CorePlatform.Api.Services.Edu.EduService eduService,
    IConfiguration configuration,
    ILogger<ReconciliationService> logger) : IReconciliationService
{
    private const string SystemActor = "system";
    private const string VirtualAccountSortPrefix = "paystack-dva";

    /// <summary>One payout at a time per server: the API runs as a single instance.</summary>
    private static readonly SemaphoreSlim PayoutLock = new(1, 1);

    private static readonly OrgLedgerEntryType[] InboundTypes =
        [OrgLedgerEntryType.Giving, OrgLedgerEntryType.Dues, OrgLedgerEntryType.Donation, OrgLedgerEntryType.Contribution];

    // ── Inflows ───────────────────────────────────────────────────────────────

    /// <summary>AutVent Edu payments (plans and courses) are AutVent's revenue, not a workspace's money.</summary>
    private const string EduPrefix = AutVent.CorePlatform.Api.Services.Edu.EduService.PaymentReferencePrefix;

    private static bool IsEdu(string reference) => reference.StartsWith(EduPrefix, StringComparison.Ordinal);

    public async Task<ApiResponse<InboundTransferListResponse>> GetInflowsAsync(InboundTransferQuery query, CancellationToken cancellationToken = default)
    {
        var edu = string.Equals(query.Kind, "edu", StringComparison.OrdinalIgnoreCase);
        var rows = unitOfWork.Query<InboundTransfer>().Where(x => !x.IsDeleted);
        rows = edu ? rows.Where(x => x.Reference.StartsWith(EduPrefix)) : rows.Where(x => !x.Reference.StartsWith(EduPrefix));

        if (query.Status.HasValue) rows = rows.Where(x => x.Status == query.Status.Value);
        if (query.BusinessId.HasValue) rows = rows.Where(x => x.BusinessId == query.BusinessId.Value);
        if (query.From.HasValue) rows = rows.Where(x => x.ReceivedAtUtc >= query.From.Value);
        if (query.To.HasValue) rows = rows.Where(x => x.ReceivedAtUtc < query.To.Value);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLower();
            rows = rows.Where(x =>
                x.Reference.ToLower().Contains(term) ||
                x.AccountNumber.Contains(term) ||
                (x.SenderName != null && x.SenderName.ToLower().Contains(term)) ||
                (x.Business != null && x.Business.BusinessName.ToLower().Contains(term)));
        }

        var totalCount = await rows.CountAsync(cancellationToken);
        var totals = await rows
            .GroupBy(_ => 1)
            .Select(g => new { Amount = g.Sum(x => x.Amount), Fees = g.Sum(x => x.Fee), Net = g.Sum(x => x.NetAmount) })
            .FirstOrDefaultAsync(cancellationToken);

        // Edu payments never need matching to a workspace, so they never count as unmatched.
        var unmatched = unitOfWork.Query<InboundTransfer>()
            .Where(x => !x.IsDeleted && x.Status == InboundTransferStatus.Unmatched && !x.Reference.StartsWith(EduPrefix));
        var unmatchedCount = await unmatched.CountAsync(cancellationToken);
        var unmatchedAmount = unmatchedCount == 0 ? 0m : await unmatched.SumAsync(x => x.Amount, cancellationToken);

        var page = Math.Max(1, query.PageNumber);
        var size = Math.Clamp(query.PageSize, 1, 200);
        var items = await rows
            .OrderByDescending(x => x.ReceivedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * size)
            .Take(size)
            .Select(InflowProjection)
            .ToListAsync(cancellationToken);
        if (edu) await AddEduDetailsAsync(items, cancellationToken);

        return ApiResponse<InboundTransferListResponse>.Ok(new InboundTransferListResponse
        {
            PageNumber = page,
            PageSize = size,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)size),
            Items = items,
            TotalAmount = totals?.Amount ?? 0,
            TotalFees = totals?.Fees ?? 0,
            TotalNet = totals?.Net ?? 0,
            UnmatchedCount = unmatchedCount,
            UnmatchedAmount = unmatchedAmount,
        });
    }

    public async Task<ApiResponse<InboundTransferResponse>> AssignInflowAsync(
        long adminUserId, long id, AssignInboundTransferRequest request, CancellationToken cancellationToken = default)
    {
        var transfer = await unitOfWork.Query<InboundTransfer>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (transfer is null) return NotFound<InboundTransferResponse>("Transfer");
        if (transfer.Status != InboundTransferStatus.Unmatched)
            return Conflict<InboundTransferResponse>("NotUnmatched", "Only an unmatched transfer can be assigned.");
        if (IsEdu(transfer.Reference))
            return Conflict<InboundTransferResponse>("EduPayment", "This is an AutVent Edu payment, not a workspace's money. It can't be assigned to a workspace.");

        if (!InboundTypes.Contains(request.EntryType))
            return Invalid<InboundTransferResponse>("EntryType", "Choose Giving, Dues, Donation or Contribution.", "entryType");

        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.Id == request.BusinessId && !x.IsDeleted, cancellationToken);
        if (business is null) return NotFound<InboundTransferResponse>("Workspace");

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        var entry = new OrgLedgerEntry
        {
            BusinessId = business.Id,
            EntryType = request.EntryType,
            Amount = transfer.Amount,
            Currency = transfer.Currency,
            OccurredAtUtc = transfer.ReceivedAtUtc,
            Reference = transfer.Reference,
            Notes = note ?? "Bank transfer matched by AutVent support",
            Status = OrgLedgerEntryStatus.Recorded,
            IsActive = true,
            CreatedBy = adminUserId.ToString(),
            DateCreated = DateTime.UtcNow,
        };
        await unitOfWork.CreateAsync(entry, cancellationToken);

        transfer.Status = InboundTransferStatus.Matched;
        transfer.BusinessId = business.Id;
        transfer.LedgerEntry = entry;
        transfer.Note = note ?? transfer.Note;
        transfer.ResolvedByUserId = adminUserId;
        transfer.DateResolved = DateTime.UtcNow;
        transfer.UpdatedBy = adminUserId.ToString();
        transfer.DateUpdated = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            adminUserId,
            AuditAction.InboundTransferAssigned,
            nameof(InboundTransfer),
            $"Assigned transfer {transfer.Reference} ({transfer.Currency} {transfer.Amount:N2}) to '{business.BusinessName}' as {request.EntryType}.",
            businessId: business.Id,
            entityId: transfer.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<InboundTransferResponse>.Ok(await LoadInflowAsync(transfer.Id, cancellationToken), "Transfer assigned and recorded");
    }

    public async Task<ApiResponse<InboundTransferResponse>> IgnoreInflowAsync(
        long adminUserId, long id, IgnoreInboundTransferRequest request, CancellationToken cancellationToken = default)
    {
        var transfer = await unitOfWork.Query<InboundTransfer>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (transfer is null) return NotFound<InboundTransferResponse>("Transfer");
        if (transfer.Status != InboundTransferStatus.Unmatched)
            return Conflict<InboundTransferResponse>("NotUnmatched", "Only an unmatched transfer can be set aside.");
        if (IsEdu(transfer.Reference))
            return Conflict<InboundTransferResponse>("EduPayment", "This is an AutVent Edu payment. It's listed under AutVent Edu and needs nothing doing.");

        transfer.Status = InboundTransferStatus.Ignored;
        transfer.Note = request.Note.Trim();
        transfer.ResolvedByUserId = adminUserId;
        transfer.DateResolved = DateTime.UtcNow;
        transfer.UpdatedBy = adminUserId.ToString();
        transfer.DateUpdated = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            adminUserId,
            AuditAction.InboundTransferIgnored,
            nameof(InboundTransfer),
            $"Set aside transfer {transfer.Reference} ({transfer.Currency} {transfer.Amount:N2}): {transfer.Note}",
            entityId: transfer.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<InboundTransferResponse>.Ok(await LoadInflowAsync(transfer.Id, cancellationToken), "Transfer set aside");
    }

    public async Task<ApiResponse<InboundTransferResponse>> RecordPaymentAsync(
        long adminUserId, RecordPaystackPaymentRequest request, CancellationToken cancellationToken = default)
    {
        var reference = (request.Reference ?? string.Empty).Trim();
        if (reference.Length == 0) return Invalid<InboundTransferResponse>("ReferenceRequired", "Enter the Paystack reference.", "reference");

        var already = await FindInflowIdAsync(reference, cancellationToken);
        if (already is not null)
            return Conflict<InboundTransferResponse>("AlreadyRecorded", "This payment is already in reconciliation.");

        PaystackTransaction? transaction;
        try
        {
            transaction = await paystack.VerifyTransactionAsync(reference, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Couldn't verify {Reference} with Paystack.", reference);
            return Unavailable<InboundTransferResponse>("Couldn't reach Paystack. Try again in a minute.");
        }
        if (transaction is null) return NotFound<InboundTransferResponse>("Paystack payment");
        if (!string.Equals(transaction.Status, "success", StringComparison.OrdinalIgnoreCase))
            return Conflict<InboundTransferResponse>("NotPaid", $"Paystack says this payment is '{transaction.Status}', not successful.");

        string how;
        if (IsEdu(reference))
        {
            var error = await RecordEduPaymentAsync(adminUserId, reference, transaction, cancellationToken);
            if (error is not null) return error;
            how = "AutVent Edu payment";
        }
        else if (reference.StartsWith(DonationLinkService.ReferencePrefix, StringComparison.Ordinal))
        {
            var error = await RecordDonationAsync(reference, transaction, cancellationToken);
            if (error is not null) return error;
            how = "donation-link payment";
        }
        else if (reference.StartsWith(JoinLinkService.ReferencePrefix, StringComparison.Ordinal))
        {
            var error = await RecordJoinFeeAsync(reference, transaction, cancellationToken);
            if (error is not null) return error;
            how = "join-link fee";
        }
        else if (!string.IsNullOrWhiteSpace(transaction.ReceiverAccountNumber))
        {
            // A transfer into a virtual account whose webhook never arrived: the normal path matches
            // it to the workspace, or keeps it as unmatched when the account is unknown.
            var result = await orgService.RecordInboundGivingByAccountAsync(new InboundGivingRequest
            {
                AccountNumber = transaction.ReceiverAccountNumber,
                Amount = transaction.AmountMinor / 100m,
                Currency = transaction.Currency,
                Reference = reference,
                Fee = (transaction.FeesMinor ?? 0) / 100m,
                Channel = transaction.Channel,
                SenderName = transaction.SenderName,
                OccurredAtUtc = transaction.PaidAtUtc,
            }, cancellationToken);
            if (!result.Success && result.StatusCode != StatusCodes.Status202Accepted)
                return ApiResponse<InboundTransferResponse>.Failed(result.StatusCode, result.Message, result.Errors);
            how = "virtual-account transfer";
        }
        else
        {
            // Not something AutVent started: keep it for an admin to assign to a workspace.
            var amount = transaction.AmountMinor / 100m;
            var fee = (transaction.FeesMinor ?? 0) / 100m;
            await unitOfWork.CreateAsync(new InboundTransfer
            {
                Reference = reference,
                AccountNumber = string.Empty,
                Amount = amount,
                Fee = fee,
                NetAmount = amount - fee,
                Currency = string.IsNullOrWhiteSpace(transaction.Currency) ? "NGN" : transaction.Currency.ToUpperInvariant(),
                ReceivedAtUtc = transaction.PaidAtUtc ?? DateTime.UtcNow,
                Channel = transaction.Channel,
                SenderName = transaction.SenderName,
                Status = InboundTransferStatus.Unmatched,
                Note = "Recorded by AutVent support",
                IsActive = true,
                CreatedBy = adminUserId.ToString(),
                DateCreated = DateTime.UtcNow,
            }, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            how = "Paystack payment";
        }

        var id = await FindInflowIdAsync(reference, cancellationToken);
        if (id is null)
            return Conflict<InboundTransferResponse>("NotRecorded", "Paystack confirmed the payment, but it couldn't be recorded. Check the API logs.");

        var inflow = await LoadInflowAsync(id.Value, cancellationToken);
        await auditLogService.LogAsync(
            adminUserId,
            AuditAction.InboundTransferRecorded,
            nameof(InboundTransfer),
            $"Recorded {how} {reference} ({inflow.Currency} {inflow.Amount:N2}) from Paystack.",
            businessId: inflow.BusinessId,
            entityId: inflow.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<InboundTransferResponse>.Ok(inflow,
            inflow.IsEdu
                ? "AutVent Edu payment recorded. It's under the AutVent Edu tab."
                : inflow.Status == nameof(InboundTransferStatus.Matched)
                ? "Payment recorded"
                : "Payment recorded as unmatched. Assign it to a workspace.");
    }

    /// <summary>
    /// An AutVent Edu plan or course payment. Gives the student what they paid for if that never happened,
    /// then keeps the payment as AutVent revenue: matched, with no workspace, so it never counts towards a payout.
    /// </summary>
    private async Task<ApiResponse<InboundTransferResponse>?> RecordEduPaymentAsync(
        long adminUserId, string reference, PaystackTransaction transaction, CancellationToken cancellationToken)
    {
        var payment = await unitOfWork.Query<EduPayment>()
            .FirstOrDefaultAsync(x => x.Reference == reference && !x.IsDeleted, cancellationToken);
        if (payment is null) return NotFound<InboundTransferResponse>("AutVent Edu payment");
        if (payment.Status != "Paid")
        {
            var (result, _) = await eduService.ConfirmPaymentAsync(reference, cancellationToken);
            if (!result.Success)
                return ApiResponse<InboundTransferResponse>.Failed(result.StatusCode, result.Message ?? "The Edu payment couldn't be confirmed.", result.Errors);
        }

        var amount = transaction.AmountMinor / 100m;
        var fee = (transaction.FeesMinor ?? 0) / 100m;
        await unitOfWork.CreateAsync(new InboundTransfer
        {
            Reference = reference,
            AccountNumber = string.Empty,
            Amount = amount,
            Fee = fee,
            NetAmount = amount - fee,
            Currency = string.IsNullOrWhiteSpace(transaction.Currency) ? "NGN" : transaction.Currency.ToUpperInvariant(),
            ReceivedAtUtc = transaction.PaidAtUtc ?? DateTime.UtcNow,
            Channel = transaction.Channel,
            SenderName = transaction.SenderName,
            Status = InboundTransferStatus.Matched,
            Note = $"AutVent Edu: {payment.PlanName}",
            IsActive = true,
            CreatedBy = adminUserId.ToString(),
            DateCreated = DateTime.UtcNow,
        }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>What each Edu payment on the page bought and for whom, from the Edu payment with the same reference.</summary>
    private async Task AddEduDetailsAsync(List<InboundTransferResponse> items, CancellationToken cancellationToken)
    {
        var references = items.Select(x => x.Reference).ToList();
        if (references.Count == 0) return;
        var payments = await unitOfWork.Query<EduPayment>()
            .Where(x => references.Contains(x.Reference) && !x.IsDeleted)
            .Join(unitOfWork.Query<User>(), p => p.UserId, u => u.Id,
                (p, u) => new { p.Reference, p.PlanName, p.Days, p.CourseId, p.Status, Student = u.FullName })
            .ToListAsync(cancellationToken);
        foreach (var item in items)
        {
            var p = payments.FirstOrDefault(x => x.Reference == item.Reference);
            if (p is null) continue;
            item.EduItem = p.CourseId is null ? $"{p.PlanName} plan ({p.Days} days)" : $"Course: {p.PlanName}";
            item.EduStudent = p.Student;
            item.EduPaymentStatus = p.Status;
        }
    }

    private async Task<ApiResponse<InboundTransferResponse>?> RecordDonationAsync(
        string reference, PaystackTransaction transaction, CancellationToken cancellationToken)
    {
        var donation = await unitOfWork.Query<OrgDonation>()
            .Include(x => x.Link)
            .FirstOrDefaultAsync(x => x.PaymentReference == reference && !x.IsDeleted, cancellationToken);
        if (donation is null) return NotFound<InboundTransferResponse>("Donation");

        if (donation.Status != OrgDonationStatus.Paid)
        {
            // Not confirmed yet: the normal confirmation records the gift, the ledger entry and the inflow.
            var (result, _) = await donationLinks.ConfirmPaymentAsync(reference, cancellationToken);
            return result.Data?.Status == "paid"
                ? null
                : Conflict<InboundTransferResponse>("NotConfirmed", result.Message ?? "The donation couldn't be confirmed.");
        }

        // Paid before checkout payments were recorded here: add the inflow against its ledger entry.
        var entry = await LedgerEntryAsync(donation.LedgerEntryId, cancellationToken);
        if (entry is null) return Conflict<InboundTransferResponse>("NoLedgerEntry", "The donation has no ledger entry to record against.");
        await CheckoutInflows.RecordAsync(unitOfWork, reference, transaction, donation.BusinessId, entry,
            donation.DonorName, $"Donation link: {donation.Link.Title}", cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return null;
    }

    private async Task<ApiResponse<InboundTransferResponse>?> RecordJoinFeeAsync(
        string reference, PaystackTransaction transaction, CancellationToken cancellationToken)
    {
        var joinRequest = await unitOfWork.Query<WorkspaceJoinRequest>()
            .Include(x => x.Link)
            .FirstOrDefaultAsync(x => x.PaymentReference == reference && !x.IsDeleted, cancellationToken);
        if (joinRequest is null) return NotFound<InboundTransferResponse>("Join payment");

        if (joinRequest.PaidAtUtc is null)
        {
            var (result, _) = await joinLinks.ConfirmPaymentAsync(reference, cancellationToken);
            return result.Data?.Status == "paid"
                ? null
                : Conflict<InboundTransferResponse>("NotConfirmed", result.Message ?? "The join fee couldn't be confirmed.");
        }

        var entry = await LedgerEntryAsync(joinRequest.LedgerEntryId, cancellationToken);
        if (entry is null) return Conflict<InboundTransferResponse>("NoLedgerEntry", "The join fee has no ledger entry to record against.");
        await CheckoutInflows.RecordAsync(unitOfWork, reference, transaction, joinRequest.BusinessId, entry,
            joinRequest.FullName, $"Join fee: {joinRequest.Link.Title}", cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return null;
    }

    private Task<OrgLedgerEntry?> LedgerEntryAsync(long? id, CancellationToken cancellationToken) =>
        id is null
            ? Task.FromResult<OrgLedgerEntry?>(null)
            : unitOfWork.Query<OrgLedgerEntry>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);

    private async Task<long?> FindInflowIdAsync(string reference, CancellationToken cancellationToken) =>
        await unitOfWork.Query<InboundTransfer>()
            .Where(x => x.Reference == reference && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);

    // ── Balances and payouts ───────────────────────────────────────────────────

    public async Task<ApiResponse<WorkspaceBalanceListResponse>> GetBalancesAsync(string? search, CancellationToken cancellationToken = default)
    {
        var inflows = await unitOfWork.Query<InboundTransfer>()
            .Where(x => !x.IsDeleted && x.Status == InboundTransferStatus.Matched && x.BusinessId != null)
            .GroupBy(x => x.BusinessId!.Value)
            .Select(g => new
            {
                BusinessId = g.Key,
                Gross = g.Sum(x => x.Amount),
                Fees = g.Sum(x => x.Fee),
                Net = g.Sum(x => x.NetAmount),
                Count = g.Count(),
                Last = g.Max(x => x.ReceivedAtUtc),
            })
            .ToListAsync(cancellationToken);

        var payouts = await unitOfWork.Query<OrgPayout>()
            .Where(x => !x.IsDeleted)
            .GroupBy(x => x.BusinessId)
            .Select(g => new
            {
                BusinessId = g.Key,
                Paid = g.Where(x => x.Status == PayoutStatus.Paid).Sum(x => (decimal?)x.Amount) ?? 0,
                InFlight = g.Where(x => x.Status == PayoutStatus.Processing || x.Status == PayoutStatus.AwaitingOtp).Sum(x => (decimal?)x.Amount) ?? 0,
                Pending = g.Where(x => x.Status == PayoutStatus.PendingApproval).Sum(x => (decimal?)x.Amount) ?? 0,
                PendingCount = g.Count(x => x.Status == PayoutStatus.PendingApproval),
                Last = g.Max(x => (DateTime?)x.DateCreated),
            })
            .ToListAsync(cancellationToken);

        var ids = inflows.Select(x => x.BusinessId).Union(payouts.Select(x => x.BusinessId)).ToList();
        var businessQuery = unitOfWork.Query<Business>().Where(x => ids.Contains(x.Id));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            businessQuery = businessQuery.Where(x => x.BusinessName.ToLower().Contains(term));
        }
        var businesses = await businessQuery
            .Select(x => new { x.Id, x.BusinessName, x.OrganizationType })
            .ToListAsync(cancellationToken);

        var shownIds = businesses.Select(x => x.Id).ToList();
        var accounts = await unitOfWork.Query<BusinessBankAccount>()
            .Where(x => shownIds.Contains(x.BusinessId) && !x.IsDeleted && x.IsActive &&
                        (x.SortCode == null || !x.SortCode.ToLower().StartsWith(VirtualAccountSortPrefix)))
            .OrderByDescending(x => x.IsDefault).ThenBy(x => x.Id)
            .Select(x => new { x.BusinessId, Option = new PayoutAccountOption
            {
                Id = x.Id,
                BankName = x.BankName,
                AccountNumber = x.AccountNumber,
                AccountName = x.AccountName,
                IsDefault = x.IsDefault,
            } })
            .ToListAsync(cancellationToken);

        var items = businesses.Select(b =>
        {
            var inflow = inflows.FirstOrDefault(x => x.BusinessId == b.Id);
            var payout = payouts.FirstOrDefault(x => x.BusinessId == b.Id);
            var net = inflow?.Net ?? 0;
            var paid = payout?.Paid ?? 0;
            var inFlight = payout?.InFlight ?? 0;
            var pending = payout?.Pending ?? 0;
            return new WorkspaceBalanceResponse
            {
                BusinessId = b.Id,
                BusinessName = b.BusinessName,
                OrganizationType = b.OrganizationType.ToString(),
                InflowGross = inflow?.Gross ?? 0,
                Fees = inflow?.Fees ?? 0,
                InflowNet = net,
                PaidOut = paid,
                InFlight = inFlight,
                PendingApproval = pending,
                PendingApprovalCount = payout?.PendingCount ?? 0,
                Available = net - paid - inFlight - pending,
                InflowCount = inflow?.Count ?? 0,
                LastInflowAtUtc = inflow?.Last,
                LastPayoutAtUtc = payout?.Last,
                PayoutAccounts = accounts.Where(a => a.BusinessId == b.Id).Select(a => a.Option).ToList(),
            };
        })
        .OrderByDescending(x => x.Available)
        .ThenBy(x => x.BusinessName)
        .ToList();

        var (enabled, reason) = PayoutsAvailability();
        return ApiResponse<WorkspaceBalanceListResponse>.Ok(new WorkspaceBalanceListResponse
        {
            Items = items,
            TotalHeld = items.Sum(x => x.InflowNet - x.PaidOut),
            TotalAvailable = items.Sum(x => x.Available),
            TotalInFlight = items.Sum(x => x.InFlight),
            TotalPendingApproval = items.Sum(x => x.PendingApproval),
            TotalPendingApprovalCount = items.Sum(x => x.PendingApprovalCount),
            TotalPaidOut = items.Sum(x => x.PaidOut),
            LiveMode = paystack.IsConfigured && paystack.IsLiveMode,
            PayoutsEnabled = enabled,
            PayoutsDisabledReason = reason,
        });
    }

    public async Task<ApiResponse<PagedResponse<PayoutResponse>>> GetPayoutsAsync(PayoutQuery query, CancellationToken cancellationToken = default)
    {
        var rows = unitOfWork.Query<OrgPayout>().Where(x => !x.IsDeleted);
        if (query.Status.HasValue) rows = rows.Where(x => x.Status == query.Status.Value);
        if (query.BusinessId.HasValue) rows = rows.Where(x => x.BusinessId == query.BusinessId.Value);

        // Requests waiting for a decision come first, oldest first, so the queue reads in order.
        var page = Math.Max(1, query.PageNumber);
        var size = Math.Clamp(query.PageSize, 1, 200);
        var total = await rows.CountAsync(cancellationToken);
        var payoutRows = await rows
            .OrderByDescending(x => x.Status == PayoutStatus.PendingApproval)
            .ThenBy(x => x.Status == PayoutStatus.PendingApproval ? x.DateCreated : DateTime.MaxValue)
            .ThenByDescending(x => x.DateCreated)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * size)
            .Take(size)
            .Select(x => new { Payout = x, x.Business.BusinessName })
            .ToListAsync(cancellationToken);

        var userIds = payoutRows.Select(x => x.Payout.RequestedByUserId)
            .Concat(payoutRows.Where(x => x.Payout.DecidedByUserId != null).Select(x => x.Payout.DecidedByUserId!.Value))
            .Distinct().ToList();
        var emails = await unitOfWork.Query<User>()
            .Where(x => userIds.Contains(x.Id))
            .Select(x => new { x.Id, x.EmailAddress })
            .ToDictionaryAsync(x => x.Id, x => x.EmailAddress, cancellationToken);

        return ApiResponse<PagedResponse<PayoutResponse>>.Ok(new PagedResponse<PayoutResponse>
        {
            PageNumber = page,
            PageSize = size,
            TotalCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)size),
            Items = payoutRows.Select(x => MapPayout(x.Payout, x.BusinessName, emails.GetValueOrDefault(x.Payout.RequestedByUserId),
                x.Payout.DecidedByUserId is long d ? emails.GetValueOrDefault(d) : null)).ToList(),
        });
    }

    public async Task<ApiResponse<IReadOnlyCollection<BankOptionResponse>>> GetBanksAsync(CancellationToken cancellationToken = default)
    {
        if (!paystack.IsConfigured)
            return Unavailable<IReadOnlyCollection<BankOptionResponse>>("Paystack isn't set up on this server.");

        try
        {
            var banks = await paystack.ListBanksAsync(cancellationToken);
            return ApiResponse<IReadOnlyCollection<BankOptionResponse>>.Ok(
                banks.Select(b => new BankOptionResponse { Name = b.Name, Code = b.Code }).ToList());
        }
        catch (Exception ex) when (ex is PaystackApiException or HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Could not load the Paystack bank list.");
            return Unavailable<IReadOnlyCollection<BankOptionResponse>>("Couldn't load the bank list from Paystack. Try again.");
        }
    }

    public async Task<ApiResponse<ResolvedPayoutAccountResponse>> ResolvePayoutAccountAsync(
        ResolvePayoutAccountRequest request, CancellationToken cancellationToken = default)
    {
        var (enabled, reason) = PayoutsAvailability();
        if (!enabled) return Unavailable<ResolvedPayoutAccountResponse>(reason!);

        var account = await FindPayoutAccountAsync(request.BusinessId, request.BankAccountId, cancellationToken);
        if (account is null)
            return NotFound<ResolvedPayoutAccountResponse>("Payout bank account");

        try
        {
            var bankName = await BankNameAsync(request.BankCode.Trim(), cancellationToken);
            if (bankName is null)
                return Invalid<ResolvedPayoutAccountResponse>("BankCode", "Choose a bank from the list.", "bankCode");

            var name = await paystack.ResolveAccountNameAsync(account.AccountNumber.Trim(), request.BankCode.Trim(), cancellationToken);
            return ApiResponse<ResolvedPayoutAccountResponse>.Ok(new ResolvedPayoutAccountResponse
            {
                BankName = bankName,
                BankCode = request.BankCode.Trim(),
                AccountNumber = account.AccountNumber.Trim(),
                AccountName = name,
                SavedAccountName = account.AccountName,
            });
        }
        catch (PaystackApiException ex)
        {
            return Invalid<ResolvedPayoutAccountResponse>("AccountNotResolved",
                $"The bank didn't confirm this account: {ex.Message}", "bankCode");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Account resolve failed for business {BusinessId}.", request.BusinessId);
            return Unavailable<ResolvedPayoutAccountResponse>("Couldn't reach Paystack to check the account. Try again.");
        }
    }

    public async Task<ApiResponse<PayoutResponse>> CreatePayoutAsync(
        long adminUserId, CreatePayoutRequest request, CancellationToken cancellationToken = default)
    {
        var (enabled, reason) = PayoutsAvailability();
        if (!enabled) return Unavailable<PayoutResponse>(reason!);

        var amount = Math.Round(request.Amount, 2, MidpointRounding.ToZero);
        if (amount < 1) return Invalid<PayoutResponse>("Amount", "Enter at least 1 naira.", "amount");

        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.Id == request.BusinessId && !x.IsDeleted, cancellationToken);
        if (business is null) return NotFound<PayoutResponse>("Workspace");

        var account = await FindPayoutAccountAsync(business.Id, request.BankAccountId, cancellationToken);
        if (account is null) return NotFound<PayoutResponse>("Payout bank account");

        // Quick check before calling Paystack; checked again under the lock before saving.
        var availableNow = await AvailableAsync(business.Id, cancellationToken);
        if (amount > availableNow)
            return Invalid<PayoutResponse>("AmountTooHigh",
                $"Only NGN {availableNow:N2} is available for {business.BusinessName}.", "amount");

        var bankCode = request.BankCode.Trim();
        string bankName;
        string accountName;
        string recipientCode;
        try
        {
            bankName = await BankNameAsync(bankCode, cancellationToken)
                ?? throw new PaystackApiException("Choose a bank from the list.", 400);
            accountName = await paystack.ResolveAccountNameAsync(account.AccountNumber.Trim(), bankCode, cancellationToken);
            recipientCode = await paystack.CreateTransferRecipientAsync(accountName, account.AccountNumber.Trim(), bankCode, cancellationToken);
        }
        catch (PaystackApiException ex) when (ex.StatusCode == 403)
        {
            // Seen when the Paystack business can't send transfers yet (feature off or not approved).
            return Invalid<PayoutResponse>("TransfersUnavailable",
                $"Paystack won't send transfers from this account yet. Check that Transfers are turned on in the Paystack dashboard. Paystack said: {ex.Message}",
                "bankCode");
        }
        catch (PaystackApiException ex)
        {
            return Invalid<PayoutResponse>("AccountNotResolved", $"Paystack refused the account: {ex.Message}", "bankCode");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Payout setup failed for business {BusinessId}.", business.Id);
            return Unavailable<PayoutResponse>("Couldn't reach Paystack. Nothing was sent; try again.");
        }

        // Check the balance and save the payout as one step, so two admins can't both spend it.
        // Saved before the transfer call, so a crash between the two still leaves a record to check.
        await PayoutLock.WaitAsync(cancellationToken);
        OrgPayout payout;
        try
        {
            var available = await AvailableAsync(business.Id, cancellationToken);
            if (amount > available)
                return Invalid<PayoutResponse>("AmountTooHigh",
                    $"Only NGN {available:N2} is available for {business.BusinessName}.", "amount");

            payout = new OrgPayout
            {
                BusinessId = business.Id,
                BankAccountId = account.Id,
                BankName = bankName,
                BankCode = bankCode,
                AccountNumber = account.AccountNumber.Trim(),
                AccountName = accountName,
                Amount = amount,
                Currency = "NGN",
                Reference = NewReference(),
                RecipientCode = recipientCode,
                Status = PayoutStatus.Processing,
                Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
                RequestedByUserId = adminUserId,
                IsActive = true,
                CreatedBy = adminUserId.ToString(),
                DateCreated = DateTime.UtcNow,
            };
            await unitOfWork.CreateAsync(payout, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            PayoutLock.Release();
        }

        await SendAsync(payout, business.BusinessName, adminUserId, cancellationToken);

        await auditLogService.LogAsync(
            adminUserId,
            payout.Status == PayoutStatus.Failed ? AuditAction.PayoutFailed : AuditAction.PayoutRequested,
            nameof(OrgPayout),
            $"Payout {payout.Reference}: NGN {amount:N2} to {accountName} ({bankName} {Mask(payout.AccountNumber)}) for '{business.BusinessName}'. Status {payout.Status}.",
            businessId: business.Id,
            entityId: payout.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<PayoutResponse>.Ok(await LoadPayoutAsync(payout.Id, cancellationToken), SentMessage(payout));
    }

    /// <summary>
    /// Asks Paystack to move Amount − Fee to the payout's recipient, then saves what Paystack said.
    /// The payout must already be saved as Processing, so a crash or second click can't send it twice.
    /// </summary>
    private async Task SendAsync(OrgPayout payout, string businessName, long actorUserId, CancellationToken cancellationToken)
    {
        try
        {
            var transfer = await paystack.InitiateTransferAsync(
                (long)((payout.Amount - payout.Fee) * 100),
                payout.RecipientCode!,
                payout.Reference,
                $"AutVent payout to {businessName}",
                cancellationToken);
            payout.TransferCode = transfer.TransferCode;
            ApplyTransferStatus(payout, transfer);
        }
        catch (PaystackApiException ex)
        {
            // Paystack said no, so no money moved.
            payout.Status = PayoutStatus.Failed;
            payout.FailureReason = ex.Message;
            payout.DateCompleted = DateTime.UtcNow;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // We don't know if Paystack got it. Leave it processing: the webhook or Refresh settles it.
            logger.LogWarning(ex, "Payout {Reference}: no answer from Paystack.", payout.Reference);
            payout.FailureReason = "No answer from Paystack yet. Use Refresh to check.";
        }

        payout.UpdatedBy = actorUserId.ToString();
        payout.DateUpdated = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static string SentMessage(OrgPayout payout) => payout.Status switch
    {
        PayoutStatus.Paid => "Payout sent",
        PayoutStatus.AwaitingOtp => "Paystack sent an OTP to the Paystack account owner. Enter it to release the payout.",
        PayoutStatus.Failed => $"Paystack refused the payout: {payout.FailureReason}",
        _ => "Payout sent to Paystack. It will show as paid when the bank confirms.",
    };

    // ── Withdrawal requests from workspaces ─────────────────────────────────────

    public async Task<ApiResponse<PayoutResponse>> RequestWithdrawalAsync(
        long userId, long businessId, RequestWithdrawalRequest request, CancellationToken cancellationToken = default)
    {
        var rules = await GetWithdrawalSettingsAsync(cancellationToken);
        var amount = Math.Round(request.Amount, 2, MidpointRounding.ToZero);
        if (amount < rules.Minimum)
            return Invalid<PayoutResponse>("BelowMinimum",
                $"The smallest withdrawal is NGN {rules.Minimum:N0}.", "amount");

        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.Id == businessId && !x.IsDeleted, cancellationToken);
        if (business is null) return NotFound<PayoutResponse>("Workspace");

        var account = await FindPayoutAccountAsync(business.Id, request.BankAccountId, cancellationToken);
        if (account is null)
            return Invalid<PayoutResponse>("NoBankAccount", "Choose one of your bank accounts.", "bankAccountId");

        // Check the balance and save the request as one step, so two requests can't both spend it.
        await PayoutLock.WaitAsync(cancellationToken);
        OrgPayout payout;
        try
        {
            var open = await unitOfWork.Query<OrgPayout>().AnyAsync(x =>
                !x.IsDeleted && x.BusinessId == business.Id && x.Status == PayoutStatus.PendingApproval, cancellationToken);
            if (open)
                return Conflict<PayoutResponse>("AlreadyRequested",
                    "You already have a withdrawal waiting for approval. You can ask again once AutVent has dealt with it.");

            var available = await AvailableAsync(business.Id, cancellationToken);
            if (amount > available)
                return Invalid<PayoutResponse>("AmountTooHigh",
                    available < rules.Minimum
                        ? $"Your balance is NGN {Math.Max(0, available):N2}. You can withdraw once it reaches NGN {rules.Minimum:N0}."
                        : $"You can withdraw up to NGN {available:N2}.",
                    "amount");

            payout = new OrgPayout
            {
                BusinessId = business.Id,
                BankAccountId = account.Id,
                BankName = account.BankName.Trim(),
                // Filled in when an admin confirms the bank from Paystack's list.
                BankCode = string.Empty,
                AccountNumber = account.AccountNumber.Trim(),
                AccountName = account.AccountName.Trim(),
                Amount = amount,
                // Kept on the request, so changing the charge later never changes one already asked for.
                Fee = rules.Fee,
                Currency = "NGN",
                Reference = NewReference(),
                Status = PayoutStatus.PendingApproval,
                Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
                RequestedByUserId = userId,
                RequestedByWorkspace = true,
                IsActive = true,
                CreatedBy = userId.ToString(),
                DateCreated = DateTime.UtcNow,
            };
            await unitOfWork.CreateAsync(payout, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            PayoutLock.Release();
        }

        await auditLogService.LogAsync(
            userId,
            AuditAction.WithdrawalRequested,
            nameof(OrgPayout),
            $"'{business.BusinessName}' asked to withdraw NGN {amount:N2} (NGN {payout.Amount - payout.Fee:N2} after the NGN {payout.Fee:N0} fee) to {payout.AccountName} ({payout.BankName} {Mask(payout.AccountNumber)}). Ref {payout.Reference}.",
            businessId: business.Id,
            entityId: payout.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<PayoutResponse>.Ok(await LoadPayoutAsync(payout.Id, cancellationToken),
            $"Withdrawal requested. Once AutVent approves it, NGN {payout.Amount - payout.Fee:N2} will be sent to {payout.AccountName}.");
    }

    public async Task<ApiResponse<PayoutResponse>> ApproveWithdrawalAsync(
        long adminUserId, long id, ApproveWithdrawalRequest request, CancellationToken cancellationToken = default)
    {
        var (enabled, reason) = PayoutsAvailability();
        if (!enabled) return Unavailable<PayoutResponse>(reason!);

        var payout = await unitOfWork.Query<OrgPayout>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (payout is null) return NotFound<PayoutResponse>("Withdrawal request");
        if (payout.Status != PayoutStatus.PendingApproval)
            return Conflict<PayoutResponse>("NotPending", "This withdrawal isn't waiting for approval any more.");

        var business = await unitOfWork.Query<Business>().FirstAsync(x => x.Id == payout.BusinessId, cancellationToken);

        // Check the account with the bank before anything is marked as approved.
        var bankCode = request.BankCode.Trim();
        string bankName;
        string accountName;
        string recipientCode;
        try
        {
            bankName = await BankNameAsync(bankCode, cancellationToken)
                ?? throw new PaystackApiException("Choose a bank from the list.", 400);
            accountName = await paystack.ResolveAccountNameAsync(payout.AccountNumber, bankCode, cancellationToken);
            recipientCode = await paystack.CreateTransferRecipientAsync(accountName, payout.AccountNumber, bankCode, cancellationToken);
        }
        catch (PaystackApiException ex) when (ex.StatusCode == 403)
        {
            return Invalid<PayoutResponse>("TransfersUnavailable",
                $"Paystack won't send transfers from this account yet. Check that Transfers are turned on in the Paystack dashboard. Paystack said: {ex.Message}",
                "bankCode");
        }
        catch (PaystackApiException ex)
        {
            return Invalid<PayoutResponse>("AccountNotResolved", $"Paystack refused the account: {ex.Message}", "bankCode");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Withdrawal {Reference}: account check failed.", payout.Reference);
            return Unavailable<PayoutResponse>("Couldn't reach Paystack. Nothing was sent; try again.");
        }

        // Marked as approved before calling Paystack, so a second click (or a second admin) can't send it twice.
        await PayoutLock.WaitAsync(cancellationToken);
        try
        {
            // Read the status fresh: another admin may have decided while we were checking the account.
            var current = await unitOfWork.Query<OrgPayout>().AsNoTracking()
                .Where(x => x.Id == payout.Id).Select(x => x.Status).FirstAsync(cancellationToken);
            if (current != PayoutStatus.PendingApproval)
                return Conflict<PayoutResponse>("NotPending", "Another admin has already dealt with this withdrawal.");

            payout.BankCode = bankCode;
            payout.BankName = bankName;
            payout.AccountName = accountName;
            payout.RecipientCode = recipientCode;
            payout.Status = PayoutStatus.Processing;
            payout.DecidedByUserId = adminUserId;
            payout.DateDecided = DateTime.UtcNow;
            payout.UpdatedBy = adminUserId.ToString();
            payout.DateUpdated = DateTime.UtcNow;
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            PayoutLock.Release();
        }

        await SendAsync(payout, business.BusinessName, adminUserId, cancellationToken);

        await auditLogService.LogAsync(
            adminUserId,
            payout.Status == PayoutStatus.Failed ? AuditAction.PayoutFailed : AuditAction.WithdrawalApproved,
            nameof(OrgPayout),
            $"Approved withdrawal {payout.Reference} for '{business.BusinessName}': NGN {payout.Amount - payout.Fee:N2} (NGN {payout.Amount:N2} less the NGN {payout.Fee:N0} fee) to {accountName} ({bankName} {Mask(payout.AccountNumber)}). Status {payout.Status}.",
            businessId: business.Id,
            entityId: payout.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<PayoutResponse>.Ok(await LoadPayoutAsync(payout.Id, cancellationToken), SentMessage(payout));
    }

    public async Task<WithdrawalSettingsResponse> GetWithdrawalSettingsAsync(CancellationToken cancellationToken = default)
    {
        var row = await unitOfWork.Query<PlatformSetting>().AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == WorkspaceWithdrawalRules.SettingsKey && !x.IsDeleted, cancellationToken);
        WithdrawalSettingsResponse? saved = null;
        if (row is not null)
        {
            try { saved = System.Text.Json.JsonSerializer.Deserialize<WithdrawalSettingsResponse>(row.ValueJson, SettingsJson); }
            catch (System.Text.Json.JsonException ex) { logger.LogWarning(ex, "Workspace withdrawal settings could not be read; using the defaults."); }
        }
        if (saved is null || saved.Fee < 0 || saved.Minimum - saved.Fee < WorkspaceWithdrawalRules.LeastToSend)
            return new WithdrawalSettingsResponse { Fee = WorkspaceWithdrawalRules.DefaultFee, Minimum = WorkspaceWithdrawalRules.DefaultMinimum };
        return saved;
    }

    public async Task<ApiResponse<WithdrawalSettingsResponse>> SaveWithdrawalSettingsAsync(
        long adminUserId, SaveWithdrawalSettingsRequest request, CancellationToken cancellationToken = default)
    {
        var fee = Math.Round(request.Fee, 2);
        var minimum = Math.Round(request.Minimum, 2);
        if (fee < 0 || fee > WorkspaceWithdrawalRules.MaxFee)
            return Invalid<WithdrawalSettingsResponse>("Fee", $"The charge must be between NGN 0 and NGN {WorkspaceWithdrawalRules.MaxFee:N0}.", "fee");
        if (minimum > WorkspaceWithdrawalRules.MaxMinimum)
            return Invalid<WithdrawalSettingsResponse>("Minimum", $"The smallest withdrawal can be at most NGN {WorkspaceWithdrawalRules.MaxMinimum:N0}.", "minimum");
        if (minimum - fee < WorkspaceWithdrawalRules.LeastToSend)
            return Invalid<WithdrawalSettingsResponse>("Minimum",
                $"The smallest withdrawal must be at least NGN {WorkspaceWithdrawalRules.LeastToSend:N0} more than the charge, so something always reaches the bank. With a NGN {fee:N0} charge, that's NGN {fee + WorkspaceWithdrawalRules.LeastToSend:N0} or more.",
                "minimum");

        var before = await GetWithdrawalSettingsAsync(cancellationToken);
        var actor = adminUserId.ToString();
        var settings = new WithdrawalSettingsResponse { Fee = fee, Minimum = minimum, UpdatedAt = DateTime.UtcNow, UpdatedBy = actor };
        var json = System.Text.Json.JsonSerializer.Serialize(settings, SettingsJson);

        var row = await unitOfWork.Query<PlatformSetting>()
            .FirstOrDefaultAsync(x => x.Key == WorkspaceWithdrawalRules.SettingsKey, cancellationToken);
        if (row is null)
        {
            await unitOfWork.CreateAsync(new PlatformSetting
            {
                Key = WorkspaceWithdrawalRules.SettingsKey, ValueJson = json, IsActive = true, CreatedBy = actor, DateCreated = DateTime.UtcNow
            }, cancellationToken);
        }
        else
        {
            row.ValueJson = json;
            row.IsDeleted = false;
            row.DateUpdated = DateTime.UtcNow;
            row.UpdatedBy = actor;
            unitOfWork.Update(row);
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(
            adminUserId,
            AuditAction.WithdrawalSettingsChanged,
            nameof(PlatformSetting),
            $"Workspace withdrawals: charge NGN {before.Fee:N2} -> NGN {fee:N2}, smallest NGN {before.Minimum:N2} -> NGN {minimum:N2}",
            cancellationToken: cancellationToken);

        return ApiResponse<WithdrawalSettingsResponse>.Ok(settings, "Saved. New withdrawal requests use these from now on.");
    }

    private static readonly System.Text.Json.JsonSerializerOptions SettingsJson = new(System.Text.Json.JsonSerializerDefaults.Web);

    public async Task<ApiResponse<PayoutResponse>> RejectWithdrawalAsync(
        long adminUserId, long id, RejectWithdrawalRequest request, CancellationToken cancellationToken = default)
    {
        var reason = request.Reason.Trim();
        if (reason.Length < 3) return Invalid<PayoutResponse>("Reason", "Say why, so the workspace knows what to fix.", "reason");

        await PayoutLock.WaitAsync(cancellationToken);
        OrgPayout? payout;
        try
        {
            payout = await unitOfWork.Query<OrgPayout>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
            if (payout is null) return NotFound<PayoutResponse>("Withdrawal request");
            if (payout.Status != PayoutStatus.PendingApproval)
                return Conflict<PayoutResponse>("NotPending", "This withdrawal isn't waiting for approval any more.");

            payout.Status = PayoutStatus.Rejected;
            payout.FailureReason = reason;
            payout.DecidedByUserId = adminUserId;
            payout.DateDecided = DateTime.UtcNow;
            payout.DateCompleted = DateTime.UtcNow;
            payout.UpdatedBy = adminUserId.ToString();
            payout.DateUpdated = DateTime.UtcNow;
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            PayoutLock.Release();
        }

        await auditLogService.LogAsync(
            adminUserId,
            AuditAction.WithdrawalRejected,
            nameof(OrgPayout),
            $"Rejected withdrawal {payout.Reference} (NGN {payout.Amount:N2}): {reason}",
            businessId: payout.BusinessId,
            entityId: payout.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<PayoutResponse>.Ok(await LoadPayoutAsync(payout.Id, cancellationToken), "Withdrawal rejected. The money is back in the workspace's balance.");
    }

    public async Task<ApiResponse<PayoutResponse>> FinalizePayoutAsync(
        long adminUserId, long id, FinalizePayoutRequest request, CancellationToken cancellationToken = default)
    {
        var payout = await unitOfWork.Query<OrgPayout>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (payout is null) return NotFound<PayoutResponse>("Payout");
        if (payout.Status != PayoutStatus.AwaitingOtp || string.IsNullOrWhiteSpace(payout.TransferCode))
            return Conflict<PayoutResponse>("NoOtpNeeded", "This payout isn't waiting for an OTP.");

        try
        {
            var transfer = await paystack.FinalizeTransferAsync(payout.TransferCode, request.Otp.Trim(), cancellationToken);
            ApplyTransferStatus(payout, transfer);
        }
        catch (PaystackApiException ex)
        {
            return Invalid<PayoutResponse>("OtpRejected", $"Paystack didn't accept that OTP: {ex.Message}", "otp");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Payout {Reference}: OTP finalize got no answer.", payout.Reference);
            return Unavailable<PayoutResponse>("Couldn't reach Paystack. Use Refresh before trying the OTP again.");
        }

        payout.UpdatedBy = adminUserId.ToString();
        payout.DateUpdated = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await LogOutcomeAsync(payout, adminUserId, cancellationToken);
        return ApiResponse<PayoutResponse>.Ok(await LoadPayoutAsync(payout.Id, cancellationToken), "OTP accepted");
    }

    public async Task<ApiResponse<PayoutResponse>> ResendPayoutOtpAsync(long adminUserId, long id, CancellationToken cancellationToken = default)
    {
        var payout = await unitOfWork.Query<OrgPayout>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (payout is null) return NotFound<PayoutResponse>("Payout");
        if (payout.Status != PayoutStatus.AwaitingOtp || string.IsNullOrWhiteSpace(payout.TransferCode))
            return Conflict<PayoutResponse>("NoOtpNeeded", "This payout isn't waiting for an OTP.");

        try
        {
            await paystack.ResendTransferOtpAsync(payout.TransferCode, cancellationToken);
        }
        catch (PaystackApiException ex)
        {
            return Invalid<PayoutResponse>("OtpNotResent", $"Paystack didn't send a new OTP: {ex.Message}", "otp");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Payout {Reference}: OTP resend got no answer.", payout.Reference);
            return Unavailable<PayoutResponse>("Couldn't reach Paystack. Try again.");
        }

        logger.LogInformation("Payout {Reference}: admin {AdminUserId} asked Paystack to resend the OTP.", payout.Reference, adminUserId);
        return ApiResponse<PayoutResponse>.Ok(await LoadPayoutAsync(payout.Id, cancellationToken),
            "Paystack is sending a new OTP to the Paystack account owner.");
    }

    public async Task<ApiResponse<PayoutResponse>> CancelPayoutAsync(
        long adminUserId, long id, CancelPayoutRequest request, CancellationToken cancellationToken = default)
    {
        var reason = request.Reason.Trim();
        if (reason.Length < 3) return Invalid<PayoutResponse>("Reason", "Say why, so the workspace knows what happened.", "reason");

        var payout = await unitOfWork.Query<OrgPayout>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (payout is null) return NotFound<PayoutResponse>("Payout");
        if (payout.Status == PayoutStatus.PendingApproval)
            return Conflict<PayoutResponse>("UseReject", "This request hasn't been approved yet: use Reject instead.");
        if (payout.Status is not (PayoutStatus.Processing or PayoutStatus.AwaitingOtp))
            return Conflict<PayoutResponse>("NotInFlight", payout.Status is PayoutStatus.Paid
                ? "This payout is paid: the money has left Paystack and can't be called back from here."
                : "This payout isn't on its way, so its amount is already back in the workspace's balance.");
        if (!paystack.IsConfigured) return Unavailable<PayoutResponse>("Paystack isn't set up on this server.");

        // Only Paystack can say whether money left, so ask it first, every time.
        PaystackTransfer? transfer;
        try
        {
            transfer = await paystack.VerifyTransferAsync(payout.Reference, cancellationToken);
        }
        catch (Exception ex) when (ex is PaystackApiException or HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Payout {Reference}: verify before cancel failed.", payout.Reference);
            return Unavailable<PayoutResponse>("Couldn't reach Paystack to check this payout, so nothing was changed. Try again.");
        }

        if (transfer is null && payout.TransferCode is not null)
            return Unavailable<PayoutResponse>("Paystack has this transfer but couldn't find it just now, so nothing was changed. Try again shortly.");

        if (transfer is not null && transfer.Status != "otp")
        {
            var before = payout.Status;
            payout.TransferCode ??= transfer.TransferCode;
            ApplyTransferStatus(payout, transfer);
            if (payout.Status != before)
            {
                payout.UpdatedBy = adminUserId.ToString();
                payout.DateUpdated = DateTime.UtcNow;
                await unitOfWork.SaveChangesAsync(cancellationToken);
                await LogOutcomeAsync(payout, adminUserId, cancellationToken);
            }
            return payout.Status switch
            {
                PayoutStatus.Failed or PayoutStatus.Reversed => ApiResponse<PayoutResponse>.Ok(await LoadPayoutAsync(payout.Id, cancellationToken),
                    $"Paystack had already marked it {transfer.Status}, so the money is back in the workspace's balance. Nothing else to do."),
                PayoutStatus.Paid => Conflict<PayoutResponse>("AlreadyPaid", "Paystack says this payout was paid, so it can't be cancelled."),
                _ => Conflict<PayoutResponse>("StillSending",
                    $"Paystack is still sending this payout (status \"{transfer.Status}\"), so the money may still reach the bank. Wait for Paystack to finish: if it fails, the money comes back to the workspace on its own."),
            };
        }

        // Paystack is holding it for an OTP that was never entered, or never got it at all: no money moved.
        await PayoutLock.WaitAsync(cancellationToken);
        try
        {
            var current = await unitOfWork.Query<OrgPayout>().AsNoTracking()
                .Where(x => x.Id == payout.Id).Select(x => x.Status).FirstAsync(cancellationToken);
            if (current is not (PayoutStatus.Processing or PayoutStatus.AwaitingOtp))
                return Conflict<PayoutResponse>("Changed", "This payout changed while we were checking it. Refresh and look again.");
            payout.Status = PayoutStatus.Cancelled;
            payout.FailureReason = reason;
            payout.DateCompleted = DateTime.UtcNow;
            payout.UpdatedBy = adminUserId.ToString();
            payout.DateUpdated = DateTime.UtcNow;
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            PayoutLock.Release();
        }

        await auditLogService.LogAsync(
            adminUserId,
            AuditAction.PayoutCancelled,
            nameof(OrgPayout),
            $"Cancelled payout {payout.Reference} (NGN {payout.Amount:N2}); Paystack {(transfer is null ? "had no record of it" : "was still waiting for its OTP")}. Reason: {reason}",
            businessId: payout.BusinessId,
            entityId: payout.Id,
            cancellationToken: cancellationToken);

        return ApiResponse<PayoutResponse>.Ok(await LoadPayoutAsync(payout.Id, cancellationToken),
            $"Cancelled. {payout.Amount:N2} is back in the workspace's balance.");
    }

    public async Task<ApiResponse<PayoutResponse>> RefreshPayoutAsync(long id, CancellationToken cancellationToken = default)
    {
        var payout = await unitOfWork.Query<OrgPayout>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (payout is null) return NotFound<PayoutResponse>("Payout");
        return await SyncAsync(payout, cancellationToken);
    }

    public async Task<ApiResponse<PayoutResponse>> SyncPayoutFromWebhookAsync(string reference, CancellationToken cancellationToken = default)
    {
        var payout = await unitOfWork.Query<OrgPayout>()
            .FirstOrDefaultAsync(x => x.Reference == reference.Trim() && !x.IsDeleted, cancellationToken);
        if (payout is null) return NotFound<PayoutResponse>("Payout");
        return await SyncAsync(payout, cancellationToken);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>Asks Paystack (never the webhook body) what happened, then applies it.</summary>
    private async Task<ApiResponse<PayoutResponse>> SyncAsync(OrgPayout payout, CancellationToken cancellationToken)
    {
        // Never sent to Paystack, so there's nothing to ask about.
        if (payout.Status is PayoutStatus.PendingApproval or PayoutStatus.Rejected)
            return ApiResponse<PayoutResponse>.Ok(await LoadPayoutAsync(payout.Id, cancellationToken), "Not sent to Paystack");
        if (!paystack.IsConfigured) return Unavailable<PayoutResponse>("Paystack isn't set up on this server.");

        PaystackTransfer? transfer;
        try
        {
            transfer = await paystack.VerifyTransferAsync(payout.Reference, cancellationToken);
        }
        catch (Exception ex) when (ex is PaystackApiException or HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Payout {Reference}: verify failed.", payout.Reference);
            return Unavailable<PayoutResponse>("Couldn't reach Paystack. Try again shortly.");
        }

        if (transfer is null)
        {
            // Paystack never got it (our call failed before it landed): nothing moved.
            if (payout.Status == PayoutStatus.Processing && payout.TransferCode is null &&
                payout.DateCreated < DateTime.UtcNow.AddMinutes(-10))
            {
                payout.Status = PayoutStatus.Failed;
                payout.FailureReason = "Paystack has no record of this transfer, so no money moved.";
                payout.DateCompleted = DateTime.UtcNow;
                await unitOfWork.SaveChangesAsync(cancellationToken);
                await LogOutcomeAsync(payout, null, cancellationToken);
            }
            return ApiResponse<PayoutResponse>.Ok(await LoadPayoutAsync(payout.Id, cancellationToken), "Paystack has no transfer with this reference");
        }

        // Cancelled while Paystack held it for an OTP. Paystack can't cancel that, so if someone still finished it
        // (e.g. in the Paystack dashboard) the money did leave: record that, and only that.
        if (payout.Status == PayoutStatus.Cancelled)
        {
            if (transfer.Status != "success")
                return ApiResponse<PayoutResponse>.Ok(await LoadPayoutAsync(payout.Id, cancellationToken), "Cancelled; Paystack didn't send it");
            logger.LogWarning("Payout {Reference} was cancelled in AutVent but Paystack says it was paid. Marking it paid.", payout.Reference);
            payout.FailureReason = null;
        }

        var before = payout.Status;
        payout.TransferCode ??= transfer.TransferCode;
        ApplyTransferStatus(payout, transfer);
        if (payout.Status != before)
        {
            payout.UpdatedBy = SystemActor;
            payout.DateUpdated = DateTime.UtcNow;
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await LogOutcomeAsync(payout, null, cancellationToken);
        }

        return ApiResponse<PayoutResponse>.Ok(await LoadPayoutAsync(payout.Id, cancellationToken), $"Payout is {payout.Status}");
    }

    private static void ApplyTransferStatus(OrgPayout payout, PaystackTransfer transfer)
    {
        switch (transfer.Status)
        {
            case "success":
                payout.Status = PayoutStatus.Paid;
                payout.FailureReason = null;
                payout.DateCompleted ??= DateTime.UtcNow;
                break;
            case "otp":
                payout.Status = PayoutStatus.AwaitingOtp;
                break;
            case "failed":
            case "abandoned":
            case "rejected":
            case "blocked":
                payout.Status = PayoutStatus.Failed;
                payout.FailureReason = transfer.Reason ?? $"Paystack marked the transfer {transfer.Status}.";
                payout.DateCompleted = DateTime.UtcNow;
                break;
            case "reversed":
                payout.Status = PayoutStatus.Reversed;
                payout.FailureReason = transfer.Reason ?? "The receiving bank sent the money back.";
                payout.DateCompleted = DateTime.UtcNow;
                break;
            default:
                // pending, processing, queued, received: still on its way.
                if (payout.Status is not PayoutStatus.Paid) payout.Status = PayoutStatus.Processing;
                break;
        }
    }

    private async Task LogOutcomeAsync(OrgPayout payout, long? actorUserId, CancellationToken cancellationToken)
    {
        if (payout.Status is not (PayoutStatus.Paid or PayoutStatus.Failed or PayoutStatus.Reversed)) return;
        await auditLogService.LogAsync(
            actorUserId ?? payout.RequestedByUserId,
            payout.Status == PayoutStatus.Paid ? AuditAction.PayoutCompleted : AuditAction.PayoutFailed,
            nameof(OrgPayout),
            $"Payout {payout.Reference} (NGN {payout.Amount:N2}) is {payout.Status}{(payout.FailureReason is null ? "" : $": {payout.FailureReason}")}.",
            businessId: payout.BusinessId,
            entityId: payout.Id,
            cancellationToken: cancellationToken);
    }

    private (bool Enabled, string? Reason) PayoutsAvailability()
    {
        if (!paystack.IsConfigured) return (false, "Paystack isn't set up on this server.");
        if (paystack.IsLiveMode && !configuration.GetValue<bool>("Payouts:AllowLive"))
            return (false, "Payouts are test-mode only for now. Set Payouts__AllowLive=true on the server to send real money.");
        return (true, null);
    }

    /// <summary>Net inflows minus payouts that hold money (waiting for approval, sent or paid). Failed, reversed and rejected ones give it back.</summary>
    private async Task<decimal> AvailableAsync(long businessId, CancellationToken cancellationToken)
    {
        var net = await unitOfWork.Query<InboundTransfer>()
            .Where(x => !x.IsDeleted && x.BusinessId == businessId && x.Status == InboundTransferStatus.Matched)
            .SumAsync(x => (decimal?)x.NetAmount, cancellationToken) ?? 0;
        var held = await unitOfWork.Query<OrgPayout>()
            .Where(x => !x.IsDeleted && x.BusinessId == businessId && WorkspaceWithdrawalRules.HeldStatuses.Contains(x.Status))
            .SumAsync(x => (decimal?)x.Amount, cancellationToken) ?? 0;
        return net - held;
    }

    private Task<BusinessBankAccount?> FindPayoutAccountAsync(long businessId, long bankAccountId, CancellationToken cancellationToken) =>
        unitOfWork.Query<BusinessBankAccount>()
            .FirstOrDefaultAsync(x =>
                x.Id == bankAccountId &&
                x.BusinessId == businessId &&
                !x.IsDeleted &&
                x.IsActive &&
                (x.SortCode == null || !x.SortCode.ToLower().StartsWith(VirtualAccountSortPrefix)),
                cancellationToken);

    private async Task<string?> BankNameAsync(string bankCode, CancellationToken cancellationToken)
    {
        var banks = await paystack.ListBanksAsync(cancellationToken);
        return banks.FirstOrDefault(b => b.Code == bankCode)?.Name;
    }

    /// <summary>Paystack wants 16–50 lowercase letters, digits, '-' or '_'.</summary>
    private static string NewReference() =>
        $"avpo_{DateTime.UtcNow:yyyyMMddHHmmss}_{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}";

    private static string Mask(string accountNumber) =>
        accountNumber.Length <= 4 ? accountNumber : $"••••{accountNumber[^4..]}";

    private static readonly System.Linq.Expressions.Expression<Func<InboundTransfer, InboundTransferResponse>> InflowProjection = x => new InboundTransferResponse
    {
        Id = x.Id,
        Reference = x.Reference,
        AccountNumber = x.AccountNumber,
        BusinessId = x.BusinessId,
        BusinessName = x.Business != null ? x.Business.BusinessName : null,
        AccountName = x.BankAccount != null ? x.BankAccount.AccountName : null,
        LedgerEntryId = x.LedgerEntryId,
        LedgerType = x.LedgerEntry != null ? x.LedgerEntry.EntryType.ToString() : null,
        Amount = x.Amount,
        Fee = x.Fee,
        NetAmount = x.NetAmount,
        Currency = x.Currency,
        ReceivedAtUtc = x.ReceivedAtUtc,
        Channel = x.Channel,
        SenderName = x.SenderName,
        SenderBank = x.SenderBank,
        SenderAccountNumber = x.SenderAccountNumber,
        Status = x.Status.ToString(),
        Note = x.Note,
        DateResolved = x.DateResolved,
        IsEdu = x.Reference.StartsWith(EduPrefix),
    };

    private async Task<InboundTransferResponse> LoadInflowAsync(long id, CancellationToken cancellationToken) =>
        await unitOfWork.Query<InboundTransfer>().Where(x => x.Id == id).Select(InflowProjection).FirstAsync(cancellationToken);

    private async Task<PayoutResponse> LoadPayoutAsync(long id, CancellationToken cancellationToken)
    {
        var row = await unitOfWork.Query<OrgPayout>()
            .Where(x => x.Id == id)
            .Select(x => new { Payout = x, x.Business.BusinessName })
            .FirstAsync(cancellationToken);
        var ids = new[] { row.Payout.RequestedByUserId, row.Payout.DecidedByUserId ?? 0 };
        var emails = await unitOfWork.Query<User>()
            .Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.EmailAddress })
            .ToDictionaryAsync(x => x.Id, x => x.EmailAddress, cancellationToken);
        return MapPayout(row.Payout, row.BusinessName, emails.GetValueOrDefault(row.Payout.RequestedByUserId),
            row.Payout.DecidedByUserId is long d ? emails.GetValueOrDefault(d) : null);
    }

    private static PayoutResponse MapPayout(OrgPayout x, string businessName, string? requestedByEmail, string? decidedByEmail) => new()
    {
        Id = x.Id,
        BusinessId = x.BusinessId,
        BusinessName = businessName,
        BankName = x.BankName,
        BankCode = x.BankCode,
        AccountNumber = x.AccountNumber,
        AccountName = x.AccountName,
        Amount = x.Amount,
        Fee = x.Fee,
        AmountToSend = x.Amount - x.Fee,
        Currency = x.Currency,
        Reference = x.Reference,
        TransferCode = x.TransferCode,
        Status = x.Status.ToString(),
        FailureReason = x.FailureReason,
        Note = x.Note,
        BankAccountId = x.BankAccountId,
        RequestedByUserId = x.RequestedByUserId,
        RequestedByEmail = requestedByEmail,
        RequestedByWorkspace = x.RequestedByWorkspace,
        DecidedByEmail = decidedByEmail,
        DateDecided = x.DateDecided,
        DateCreated = x.DateCreated,
        DateCompleted = x.DateCompleted,
    };

    private static ApiResponse<T> NotFound<T>(string label) =>
        ApiResponse<T>.Failed(StatusCodes.Status404NotFound, $"{label} not found", [new ApiError("NotFound", $"{label} not found")]);

    private static ApiResponse<T> Conflict<T>(string code, string message) =>
        ApiResponse<T>.Failed(StatusCodes.Status409Conflict, message, [new ApiError(code, message)]);

    private static ApiResponse<T> Invalid<T>(string code, string message, string field) =>
        ApiResponse<T>.Failed(StatusCodes.Status400BadRequest, message, [new ApiError(code, message, field)]);

    private static ApiResponse<T> Unavailable<T>(string message) =>
        ApiResponse<T>.Failed(StatusCodes.Status503ServiceUnavailable, message, [new ApiError("Unavailable", message)]);
}
