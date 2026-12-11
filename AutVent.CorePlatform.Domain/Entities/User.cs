namespace AutVent.CorePlatform.Domain.Entities;

public class User : BaseEntity
{
    public string FullName { get; set; } = string.Empty;
    public string EmailAddress { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string? ReferralCode { get; set; }
    public bool IsEmailVerified { get; set; }
    public string? ProfilePhotoUrl { get; set; }
    public long? RoleId { get; set; }
    public virtual Role? Role { get; set; }
    /// <summary>UTC time the user was suspended; null when active.</summary>
    public DateTime? DateSuspended { get; set; }
    /// <summary>When on, signing in also needs a code emailed to the user. On by default.</summary>
    public bool TwoFactorEnabled { get; set; } = true;

    /// <summary>Signed in with a password someone else set (an admin): they must choose their own first.</summary>
    public bool MustChangePassword { get; set; }

    /// <summary>Where they signed up when it wasn't AutVent itself: "edu" for AutVent Edu. Null otherwise.</summary>
    public string? SignUpApp { get; set; }
}
