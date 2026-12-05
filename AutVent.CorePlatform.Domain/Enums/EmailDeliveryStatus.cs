namespace AutVent.CorePlatform.Domain.Enums;

public enum EmailDeliveryStatus
{
    /// <summary>The provider accepted it.</summary>
    Sent = 0,

    /// <summary>The provider refused it or could not be reached.</summary>
    Failed = 1,

    /// <summary>Never sent: no API key or template configured.</summary>
    Skipped = 2,
}
