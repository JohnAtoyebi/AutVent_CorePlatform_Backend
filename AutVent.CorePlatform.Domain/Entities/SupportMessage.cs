namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>One message in a workspace's chat with AutVent.</summary>
public class SupportMessage : BaseEntity
{
    public long ConversationId { get; set; }
    public virtual SupportConversation Conversation { get; set; } = null!;
    public long SenderUserId { get; set; }
    public virtual User SenderUser { get; set; } = null!;
    /// <summary>True when an AutVent operator sent it; false when the owner did.</summary>
    public bool FromAutVent { get; set; }
    public string Body { get; set; } = string.Empty;
}
