namespace AutVent.CorePlatform.Domain.Enums;

public enum OrgCustomFieldKind
{
    Text = 1,
    Number = 2,
    Date = 3,

    /// <summary>One of a fixed list of options.</summary>
    Select = 4,
    YesNo = 5
}
