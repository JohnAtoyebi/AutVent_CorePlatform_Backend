namespace AutVent.CorePlatform.Domain.Entities;

public static class EduEarningSource
{
    /// <summary>Someone who signed up with the earner's referral code paid for a plan.</summary>
    public const string Referral = "Referral";
    /// <summary>A student paid for one of the earner's (a tutor's) courses.</summary>
    public const string CourseFee = "CourseFee";
}

/// <summary>
/// Money a person earned on Edu, from a referral or a course fee. One per payment and source.
/// A person's balance is what they earned minus what they've withdrawn (or asked to).
/// </summary>
public class EduEarning : BaseEntity
{
    public long UserId { get; set; }
    public string Source { get; set; } = EduEarningSource.Referral;
    /// <summary>Who paid: the referred person, or the student who bought the course.</summary>
    public long SourceUserId { get; set; }
    public long PaymentId { get; set; }
    public long? CourseId { get; set; }
    /// <summary>What was paid.</summary>
    public decimal GrossAmount { get; set; }
    /// <summary>What the earner gets.</summary>
    public decimal Amount { get; set; }
    /// <summary>How it was worked out, e.g. "10% of NGN 1,500" or "NGN 5,000 less AutVent's 20%".</summary>
    public string Basis { get; set; } = string.Empty;
}

public static class EduWithdrawalStatus
{
    /// <summary>Requested by the earner; waiting for AutVent's admin to authorise and send it.</summary>
    public const string PendingApproval = "PendingApproval";
    public const string Processing = "Processing";
    public const string AwaitingOtp = "AwaitingOtp";
    public const string Paid = "Paid";
    /// <summary>Paystack didn't send it; the amount is back in the balance.</summary>
    public const string Failed = "Failed";
    /// <summary>The admin turned it down; the amount is back in the balance.</summary>
    public const string Rejected = "Rejected";
    public const string Reversed = "Reversed";

    /// <summary>Statuses that take money out of the balance.</summary>
    public static readonly string[] Counted = [PendingApproval, Processing, AwaitingOtp, Paid];
    public static readonly string[] Open = [PendingApproval, Processing, AwaitingOtp];
}

/// <summary>A withdrawal: requested by the earner, authorised by AutVent's admin on Friday, sent by Paystack transfer.</summary>
public class EduWithdrawal : BaseEntity
{
    public long UserId { get; set; }
    /// <summary>The Friday it is due (date only, Lagos time).</summary>
    public DateTime DueDate { get; set; }
    /// <summary>Taken from the balance in full; the earner receives Amount − Fee.</summary>
    public decimal Amount { get; set; }
    /// <summary>The payout fee AutVent keeps, fixed when it was requested.</summary>
    public decimal Fee { get; set; }
    public string Status { get; set; } = EduWithdrawalStatus.PendingApproval;
    /// <summary>avedu_wd_…, the Paystack transfer reference.</summary>
    public string Reference { get; set; } = string.Empty;
    public string? TransferCode { get; set; }
    public string BankCode { get; set; } = string.Empty;
    public string BankName { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string? FailureReason { get; set; }
    public string? DecidedBy { get; set; }
    public DateTime? DecidedAtUtc { get; set; }
    public DateTime? PaidAtUtc { get; set; }
}

/// <summary>Where a person's withdrawals go. Name checked with Paystack when saved.</summary>
public class EduPayoutAccount : BaseEntity
{
    public long UserId { get; set; }
    public string BankCode { get; set; } = string.Empty;
    public string BankName { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    /// <summary>Paystack transfer recipient, made the first time we pay this account.</summary>
    public string? RecipientCode { get; set; }
}
