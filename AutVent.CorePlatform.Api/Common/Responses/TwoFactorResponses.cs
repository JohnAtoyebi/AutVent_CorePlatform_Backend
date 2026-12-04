namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class ResendTwoFactorResponse
{
    public DateTime TwoFactorExpiresAtUtc { get; init; }
}

public sealed class TwoFactorSettingResponse
{
    public bool Enabled { get; init; }
}
