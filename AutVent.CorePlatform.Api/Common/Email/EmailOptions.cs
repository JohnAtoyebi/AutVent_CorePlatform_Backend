namespace AutVent.CorePlatform.Api.Common.Email;

public sealed class EmailOptions
{
    /// <summary>When true, failed sends throw instead of silently logging.</summary>
    public bool FailOnError { get; set; }

    /// <summary>
    /// Development safety net: when set, every email goes to this address instead of the real
    /// recipient (e.g. delivered@resend.dev). Leave empty in production.
    /// </summary>
    public string? RedirectAllTo { get; set; }

    public string Provider { get; init; } = "Resend";
    public string FromAddress { get; init; } = string.Empty;
    public string FromName { get; init; } = string.Empty;
    public string SupportEmail { get; init; } = string.Empty;
    public ResendOptions Resend { get; init; } = new();
}

public sealed class ResendOptions
{
    public string ApiKey { get; init; } = string.Empty;
    public string BaseUrl { get; init; } = "https://api.resend.com";
    public ResendTemplates Templates { get; init; } = new();
}

public sealed class ResendTemplates
{
    public string OtpVerification { get; init; } = string.Empty;
    public string PasswordReset { get; init; } = string.Empty;
    public string ForgotPassword { get; init; } = string.Empty;
    public string BusinessWelcome { get; init; } = string.Empty;
    public string ContactSupport { get; init; } = string.Empty;
    public string WaitlistConfirmation { get; init; } = string.Empty;
    public string InvoiceNotification { get; init; } = string.Empty;
    public string StaffInvite { get; init; } = string.Empty;
    public string MerchantCredentials { get; init; } = string.Empty;
    public string OperatorInvite { get; init; } = string.Empty;
    public string OrgMemberWelcome { get; init; } = "org-member-welcome";
    public string OrgPaymentReceipt { get; init; } = "org-payment-receipt";
    public string OrgDuesReminder { get; init; } = "org-dues-reminder";
    public string OrgEventNotice { get; init; } = "org-event-notice";
    public string OrgAnnouncement { get; init; } = "org-announcement";
    public string OrgWeeklySummary { get; init; } = "org-weekly-summary";
    public string SubscriptionExtended { get; init; } = "subscription-extended";
    public string SignInCode { get; init; } = "sign-in-code";
    public string EduWelcome { get; init; } = "edu-welcome";
    public string EduNotice { get; init; } = "edu-notice";
    public string EduCode { get; init; } = "edu-code";
}
