using AutVent.CorePlatform.Api.Infrastructure.Payments;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>
/// Card and checkout payments (donation links, join-link fees) land in AutVent's Paystack balance just like
/// transfers into a virtual account, so reconciliation has to see them: each one becomes a matched inflow,
/// which is what workspace balances and payouts are worked out from.
/// </summary>
internal static class CheckoutInflows
{
    private const string SystemActor = "system";

    /// <summary>
    /// Add the matched inflow for a confirmed checkout payment, unless one already exists for this reference.
    /// Doesn't save: the caller saves it with the ledger entry.
    /// </summary>
    public static async Task RecordAsync(
        IUnitOfWork unitOfWork,
        string reference,
        PaystackTransaction transaction,
        long businessId,
        OrgLedgerEntry entry,
        string payerName,
        string note,
        CancellationToken cancellationToken)
    {
        var existing = await unitOfWork.Query<InboundTransfer>()
            .FirstOrDefaultAsync(x => x.Reference == reference && !x.IsDeleted, cancellationToken);
        var now = DateTime.UtcNow;

        if (existing is not null)
        {
            // An admin may have logged it by hand before the payment was confirmed: match that row.
            if (existing.Status == InboundTransferStatus.Matched) return;
            existing.Status = InboundTransferStatus.Matched;
            existing.BusinessId = businessId;
            existing.LedgerEntry = entry;
            existing.Note = note;
            existing.DateUpdated = now;
            existing.UpdatedBy = SystemActor;
            return;
        }

        var amount = transaction.AmountMinor / 100m;
        var fee = (transaction.FeesMinor ?? 0) / 100m;
        await unitOfWork.CreateAsync(new InboundTransfer
        {
            Reference = reference,
            AccountNumber = string.Empty,
            BusinessId = businessId,
            LedgerEntry = entry,
            Amount = amount,
            Fee = fee,
            NetAmount = amount - fee,
            Currency = string.IsNullOrWhiteSpace(transaction.Currency) ? entry.Currency : transaction.Currency.ToUpperInvariant(),
            ReceivedAtUtc = transaction.PaidAtUtc ?? now,
            Channel = transaction.Channel,
            SenderName = payerName,
            Status = InboundTransferStatus.Matched,
            Note = note,
            IsActive = true,
            CreatedBy = SystemActor,
            DateCreated = now,
        }, cancellationToken);
    }
}
