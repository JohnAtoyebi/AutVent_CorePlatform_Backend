namespace AutVent.CorePlatform.Domain.Enums;

/// <summary>What happened to a transfer that arrived in one of our Paystack virtual accounts.</summary>
public enum InboundTransferStatus
{
    /// <summary>Matched to a workspace and recorded in its ledger.</summary>
    Matched = 1,

    /// <summary>No active virtual account matched; waiting for an admin to assign or ignore it.</summary>
    Unmatched = 2,

    /// <summary>An admin decided it doesn't belong to any workspace (test, refund, mistake).</summary>
    Ignored = 3,
}

/// <summary>Where a payout to a workspace's bank account stands.</summary>
public enum PayoutStatus
{
    /// <summary>Sent to Paystack; waiting for transfer.success or transfer.failed.</summary>
    Processing = 1,

    /// <summary>Paystack wants the OTP it sent to the Paystack account owner before it moves the money.</summary>
    AwaitingOtp = 2,

    Paid = 3,
    Failed = 4,

    /// <summary>Paid, then the bank sent it back. The money is available again.</summary>
    Reversed = 5,

    /// <summary>The workspace asked for it; nothing is sent until an AutVent admin approves it. The amount is held.</summary>
    PendingApproval = 6,

    /// <summary>An AutVent admin turned the workspace's request down. Nothing moved; the money is available again.</summary>
    Rejected = 7,

    /// <summary>An admin called it off after Paystack confirmed no money left (e.g. its OTP was never entered). The amount is available again.</summary>
    Cancelled = 8,
}
