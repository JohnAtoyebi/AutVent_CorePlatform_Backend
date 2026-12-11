namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>A platform-wide setting the admin portal edits, stored as JSON under a key.</summary>
public class PlatformSetting : BaseEntity
{
    public string Key { get; set; } = string.Empty;
    public string ValueJson { get; set; } = "{}";
}
