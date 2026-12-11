namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>The one chat thread between AutVent and a workspace's owner.</summary>
public class SupportConversation : BaseEntity
{
    public long BusinessId { get; set; }
    public virtual Business Business { get; set; } = null!;
    public DateTime? LastMessageAt { get; set; }
    /// <summary>Start of the latest message, for the admin inbox.</summary>
    public string? LastMessagePreview { get; set; }
    /// <summary>True when the latest message came from AutVent.</summary>
    public bool LastFromAutVent { get; set; }
    /// <summary>AutVent messages the owner hasn't read.</summary>
    public int OwnerUnread { get; set; }
    /// <summary>Owner messages no AutVent operator has read.</summary>
    public int AdminUnread { get; set; }
    public virtual ICollection<SupportMessage> Messages { get; set; } = [];
}
