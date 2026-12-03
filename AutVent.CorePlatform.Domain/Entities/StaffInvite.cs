namespace AutVent.CorePlatform.Domain.Entities;

public class StaffInvite : BaseEntity
{
    public long StaffId { get; set; }
    public long BusinessId { get; set; }
    public long InvitedByUserId { get; set; }
    public string Token { get; set; } = string.Empty;
    public string EmailAddress { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? AcceptedAtUtc { get; set; }

    public virtual Staff Staff { get; set; } = null!;
    public virtual Business Business { get; set; } = null!;
}
