namespace AutVent.CorePlatform.Domain.Enums;

public enum JoinRequestStatus
{
    /// <summary>Paid link: sent to Paystack, no confirmed payment yet.</summary>
    AwaitingPayment = 1,

    /// <summary>Invite email sent; waiting for the person to confirm it.</summary>
    Invited = 2,

    /// <summary>Confirmed the email and is in the workspace.</summary>
    Joined = 3,

    Cancelled = 4
}
