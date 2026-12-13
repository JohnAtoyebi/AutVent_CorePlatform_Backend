using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public interface IOrgTransactionService
{
    Task<ApiResponse<OrgTransactionsResponse>> GetAsync(long userId, OrgTransactionQuery query, CancellationToken cancellationToken = default);

    /// <summary>The workspace owner asks for a withdrawal; it waits for an AutVent admin to approve it.</summary>
    Task<ApiResponse<WorkspaceWithdrawalResponse>> RequestWithdrawalAsync(long userId, RequestWithdrawalRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// The workspace's own view of the money AutVent holds for it: payments received through Paystack
/// (donation links, join fees, transfers into its virtual accounts) and payouts to its bank account.
/// The same figures admin reconciliation uses. The owner can ask for a withdrawal, which an admin approves.
/// </summary>
public sealed class OrgTransactionService(
    IUnitOfWork unitOfWork,
    IPermissionAccessService permissionAccess,
    IReconciliationService reconciliation) : IOrgTransactionService
{
    private const string VirtualAccountSortPrefix = "paystack-dva";

    public async Task<ApiResponse<WorkspaceWithdrawalResponse>> RequestWithdrawalAsync(
        long userId, RequestWithdrawalRequest request, CancellationToken cancellationToken = default)
    {
        var business = await permissionAccess.ResolveBusinessAsync(userId, cancellationToken);
        if (business is null)
        {
            return ApiResponse<WorkspaceWithdrawalResponse>.Failed(StatusCodes.Status404NotFound, "Workspace not found",
                [new ApiError("BusinessNotFound", "No workspace for this user", null)]);
        }
        if (!await IsOwnerAsync(userId, cancellationToken))
        {
            return ApiResponse<WorkspaceWithdrawalResponse>.Failed(StatusCodes.Status403Forbidden, "Only the workspace owner can ask for a withdrawal.",
                [new ApiError("OwnerOnly", "Only the workspace owner can ask for a withdrawal.", null)]);
        }
        // Only what the workspace needs: no transfer codes, staff emails or failure text.
        var result = await reconciliation.RequestWithdrawalAsync(userId, business.Id, request, cancellationToken);
        if (!result.Success || result.Data is null)
            return ApiResponse<WorkspaceWithdrawalResponse>.Failed(result.StatusCode, result.Message, result.Errors);
        var p = result.Data;
        return ApiResponse<WorkspaceWithdrawalResponse>.Ok(new WorkspaceWithdrawalResponse
        {
            Id = p.Id,
            Reference = p.Reference,
            Amount = p.Amount,
            Fee = p.Fee,
            AmountToSend = p.AmountToSend,
            Status = PayoutLabel(Enum.Parse<PayoutStatus>(p.Status)),
            BankName = p.BankName,
            AccountNumber = Mask(p.AccountNumber),
            AccountName = p.AccountName,
            DateCreated = p.DateCreated,
        }, result.Message);
    }

    private async Task<bool> IsOwnerAsync(long userId, CancellationToken cancellationToken) =>
        string.Equals(await permissionAccess.GetRoleNameAsync(userId, cancellationToken), "Owner", StringComparison.Ordinal);

    public async Task<ApiResponse<OrgTransactionsResponse>> GetAsync(
        long userId, OrgTransactionQuery query, CancellationToken cancellationToken = default)
    {
        var business = await permissionAccess.ResolveBusinessAsync(userId, cancellationToken);
        if (business is null)
        {
            return ApiResponse<OrgTransactionsResponse>.Failed(StatusCodes.Status404NotFound, "Workspace not found",
                [new ApiError("BusinessNotFound", "No workspace for this user", null)]);
        }
        if (!await permissionAccess.HasPermissionAsync(userId, business.Id, OrgPermissionNames.View, cancellationToken))
        {
            return ApiResponse<OrgTransactionsResponse>.Failed(StatusCodes.Status403Forbidden, "Permission denied",
                [new ApiError("PermissionDenied", $"Missing permission: {OrgPermissionNames.View}", "permission")]);
        }

        var businessId = business.Id;
        var allIn = unitOfWork.Query<InboundTransfer>()
            .Where(x => !x.IsDeleted && x.BusinessId == businessId && x.Status == InboundTransferStatus.Matched);
        var allOut = unitOfWork.Query<OrgPayout>()
            .Where(x => !x.IsDeleted && x.BusinessId == businessId);

        // The summary covers everything, whatever the filters, so the balance is always the real one.
        var received = await allIn
            .GroupBy(_ => 1)
            .Select(g => new { Gross = g.Sum(x => x.Amount), Fees = g.Sum(x => x.Fee), Net = g.Sum(x => x.NetAmount) })
            .FirstOrDefaultAsync(cancellationToken);
        var paidOut = await allOut.Where(x => x.Status == PayoutStatus.Paid).SumAsync(x => (decimal?)x.Amount, cancellationToken) ?? 0;
        var inFlight = await allOut
            .Where(x => x.Status == PayoutStatus.Processing || x.Status == PayoutStatus.AwaitingOtp)
            .SumAsync(x => (decimal?)x.Amount, cancellationToken) ?? 0;
        var pendingApproval = await allOut
            .Where(x => x.Status == PayoutStatus.PendingApproval)
            .SumAsync(x => (decimal?)x.Amount, cancellationToken) ?? 0;
        var net = received?.Net ?? 0;

        var withdrawalAccounts = (await unitOfWork.Query<BusinessBankAccount>()
            .Where(x => x.BusinessId == businessId && !x.IsDeleted && x.IsActive &&
                        (x.SortCode == null || !x.SortCode.ToLower().StartsWith(VirtualAccountSortPrefix)))
            .OrderByDescending(x => x.IsDefault).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.BankName, x.AccountNumber, x.AccountName, x.IsDefault })
            .ToListAsync(cancellationToken))
            .Select(x => new WithdrawalAccountResponse
            {
                Id = x.Id,
                BankName = x.BankName,
                AccountNumber = Mask(x.AccountNumber),
                AccountName = x.AccountName,
                IsDefault = x.IsDefault,
            })
            .ToList();

        var inflows = allIn;
        var payouts = allOut;
        if (query.From.HasValue)
        {
            var from = DateTime.SpecifyKind(query.From.Value, DateTimeKind.Utc);
            inflows = inflows.Where(x => x.ReceivedAtUtc >= from);
            payouts = payouts.Where(x => (x.DateCompleted ?? x.DateCreated) >= from);
        }
        if (query.To.HasValue)
        {
            var to = DateTime.SpecifyKind(query.To.Value, DateTimeKind.Utc);
            inflows = inflows.Where(x => x.ReceivedAtUtc < to);
            payouts = payouts.Where(x => (x.DateCompleted ?? x.DateCreated) < to);
        }
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLower();
            inflows = inflows.Where(x =>
                x.Reference.ToLower().Contains(term) ||
                (x.SenderName != null && x.SenderName.ToLower().Contains(term)) ||
                (x.Note != null && x.Note.ToLower().Contains(term)));
            payouts = payouts.Where(x =>
                x.Reference.ToLower().Contains(term) ||
                x.BankName.ToLower().Contains(term) ||
                x.AccountName.ToLower().Contains(term));
        }

        var kind = (query.Kind ?? "all").Trim().ToLowerInvariant();
        var wantIn = kind is "all" or "in";
        var wantOut = kind is "all" or "out";

        var page = Math.Max(1, query.PageNumber);
        var size = Math.Clamp(query.PageSize, 1, 100);
        var window = page * size;

        // Two tables, one list newest first: take enough of each to fill this page, then merge.
        var inCount = wantIn ? await inflows.CountAsync(cancellationToken) : 0;
        var outCount = wantOut ? await payouts.CountAsync(cancellationToken) : 0;

        var inRows = wantIn
            ? await inflows
                .OrderByDescending(x => x.ReceivedAtUtc).ThenByDescending(x => x.Id)
                .Take(window)
                .Select(x => new
                {
                    x.Id,
                    x.AccountNumber,
                    x.Reference,
                    x.Note,
                    x.SenderName,
                    x.Channel,
                    x.Amount,
                    x.Fee,
                    x.NetAmount,
                    x.Currency,
                    x.ReceivedAtUtc,
                })
                .ToListAsync(cancellationToken)
            : [];

        var outRows = wantOut
            ? await payouts
                .OrderByDescending(x => x.DateCompleted ?? x.DateCreated).ThenByDescending(x => x.Id)
                .Take(window)
                .Select(x => new
                {
                    x.Id,
                    x.BankName,
                    x.AccountNumber,
                    x.AccountName,
                    x.Reference,
                    x.Amount,
                    x.Fee,
                    x.Currency,
                    x.Status,
                    x.FailureReason,
                    x.Note,
                    When = x.DateCompleted ?? x.DateCreated,
                })
                .ToListAsync(cancellationToken)
            : [];

        var items = inRows
            .Select(x => new OrgTransactionResponse
            {
                Id = $"in-{x.Id}",
                Direction = "in",
                Source = InflowSource(x.AccountNumber, x.Reference, x.Note),
                Description = CustomerText.WithoutProvider(x.Note),
                Counterparty = x.SenderName,
                Channel = x.Channel,
                Reference = x.Reference,
                Amount = x.Amount,
                Fee = x.Fee,
                Net = x.NetAmount,
                Currency = x.Currency,
                Status = "Received",
                OccurredAtUtc = x.ReceivedAtUtc,
            })
            .Concat(outRows.Select(x => new OrgTransactionResponse
            {
                Id = $"out-{x.Id}",
                Direction = "out",
                Source = x.Fee > 0 ? "Withdrawal" : "Payout",
                Description = CustomerDescription(x.Status, x.FailureReason, x.Note),
                Counterparty = $"{x.AccountName} · {x.BankName} {Mask(x.AccountNumber)}".Trim(),
                Reference = x.Reference,
                Amount = x.Amount,
                Fee = x.Fee,
                Net = x.Amount - x.Fee,
                Currency = x.Currency,
                Status = PayoutLabel(x.Status),
                OccurredAtUtc = x.When,
            }))
            .OrderByDescending(x => x.OccurredAtUtc)
            .Skip((page - 1) * size)
            .Take(size)
            .ToList();

        var total = inCount + outCount;
        var rules = await reconciliation.GetWithdrawalSettingsAsync(cancellationToken);
        return ApiResponse<OrgTransactionsResponse>.Ok(new OrgTransactionsResponse
        {
            Summary = new OrgTransactionSummaryResponse
            {
                Received = received?.Gross ?? 0,
                Fees = received?.Fees ?? 0,
                Net = net,
                PaidOut = paidOut,
                InFlight = inFlight,
                PendingApproval = pendingApproval,
                Available = net - paidOut - inFlight - pendingApproval,
                Currency = "NGN",
                WithdrawalFee = rules.Fee,
                WithdrawalMinimum = rules.Minimum,
                CanWithdraw = await IsOwnerAsync(userId, cancellationToken),
                WithdrawalAccounts = withdrawalAccounts,
            },
            Transactions = new PagedResponse<OrgTransactionResponse>
            {
                PageNumber = page,
                PageSize = size,
                TotalCount = total,
                TotalPages = (int)Math.Ceiling(total / (double)size),
                Items = items,
            },
        });
    }

    /// <summary>
    /// Checkout payments have no virtual account; their reference says which link they came from.
    /// Dues links share the donation-link reference, and their note starts "Dues link: …".
    /// </summary>
    private static string InflowSource(string accountNumber, string reference, string? note)
    {
        if (!string.IsNullOrEmpty(accountNumber)) return "Bank transfer";
        if (reference.StartsWith(DonationLinkService.ReferencePrefix, StringComparison.Ordinal))
            return note?.StartsWith("Dues link:", StringComparison.Ordinal) == true ? "Dues link" : "Donation link";
        if (reference.StartsWith(JoinLinkService.ReferencePrefix, StringComparison.Ordinal)) return "Join fee";
        return "Online payment";
    }

    /// <summary>
    /// What the workspace is told about a payout. Paystack's wording and server settings are for AutVent's admins
    /// (Reconciliation → Payouts and the logs), never the workspace. A rejection reason is written for them, so it shows.
    /// </summary>
    private static string? CustomerDescription(PayoutStatus status, string? failureReason, string? note) => status switch
    {
        PayoutStatus.Rejected => $"Not approved: {CustomerText.WithoutProvider(failureReason)}",
        PayoutStatus.Cancelled => $"Cancelled by AutVent: {CustomerText.WithoutProvider(failureReason)} The full amount is back in your balance.",
        PayoutStatus.Failed => "We couldn't send this payout. The full amount is back in your balance and our team is looking into it.",
        PayoutStatus.Reversed => "Your bank sent this payout back. The full amount is back in your balance; check your bank details, and our team will be in touch.",
        PayoutStatus.Processing or PayoutStatus.AwaitingOtp => "On its way to your bank. We'll update this when the bank confirms.",
        _ => note,
    };

    private static string PayoutLabel(PayoutStatus status) => status switch
    {
        PayoutStatus.Paid => "Paid out",
        PayoutStatus.Processing or PayoutStatus.AwaitingOtp => "Processing",
        PayoutStatus.Failed => "Not sent",
        PayoutStatus.Reversed => "Returned by bank",
        PayoutStatus.PendingApproval => "Awaiting approval",
        PayoutStatus.Rejected => "Not approved",
        PayoutStatus.Cancelled => "Cancelled",
        _ => status.ToString(),
    };

    private static string Mask(string accountNumber) =>
        accountNumber.Length <= 4 ? accountNumber : $"••••{accountNumber[^4..]}";
}
