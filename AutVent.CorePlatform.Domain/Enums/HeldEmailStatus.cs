namespace AutVent.CorePlatform.Domain.Enums;

public enum HeldEmailStatus
{
    /// <summary>Waiting for an admin.</summary>
    Held = 0,

    /// <summary>Sent on after all.</summary>
    Released = 1,

    /// <summary>Dropped: never sent.</summary>
    Discarded = 2,
}
