namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>
/// A password check that passed but still waits for the emailed code (two-step sign-in).
/// Only hashes are stored: the browser holds the challenge token, the inbox holds the code.
/// </summary>
public class SignInChallenge : BaseEntity
{
    public long UserId { get; set; }
    public User User { get; set; } = null!;
    public string TokenHash { get; set; } = string.Empty;
    public string CodeHash { get; set; } = string.Empty;
    public DateTime DateExpired { get; set; }
    public DateTime LastSentAt { get; set; }
    public int SendCount { get; set; }
    public int FailedAttempts { get; set; }
    public bool IsUsed { get; set; }
}
