namespace AutVent.CorePlatform.Api.Common;

public sealed class AppOptions
{
    public string PasswordResetBaseUrl { get; init; } = string.Empty;
    public string AutVentLoginUrl { get; init; } = string.Empty;
    /// <summary>Base URL of the Next app, e.g. http://localhost:3000 — used for invite links.</summary>
    public string FrontendBaseUrl { get; init; } = "http://localhost:3000";
    /// <summary>Admin control-plane login URL, e.g. http://localhost:3001/admin/login.</summary>
    public string AdminLoginUrl { get; init; } = "http://localhost:3001/admin/login";
    public int PasswordResetExpiryMinutes { get; init; } = 30;
    public int StaffInviteExpiryDays { get; init; } = 7;
}
