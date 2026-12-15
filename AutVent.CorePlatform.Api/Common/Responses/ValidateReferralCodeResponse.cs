namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class ValidateReferralCodeResponse
{
    public string ReferralCode { get; init; } = string.Empty;
    public bool IsValid { get; init; }
    /// <summary>First name only.</summary>
    public string ReferrerName { get; init; } = string.Empty;
}
