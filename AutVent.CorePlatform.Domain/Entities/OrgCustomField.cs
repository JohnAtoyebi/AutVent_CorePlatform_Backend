using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

/// <summary>
/// An extra detail an organization records about its people, e.g. "Next of kin" or
/// "Baptism date". Each field belongs to one list (members, volunteers, ...). Answers are
/// kept on <see cref="OrgPerson.CustomFieldsJson"/>, keyed by this field's id.
/// </summary>
public class OrgCustomField : BaseEntity
{
    public long BusinessId { get; set; }
    public OrgPersonRole AppliesTo { get; set; } = OrgPersonRole.Member;
    public string Label { get; set; } = string.Empty;
    public OrgCustomFieldKind Kind { get; set; } = OrgCustomFieldKind.Text;

    /// <summary>For <see cref="OrgCustomFieldKind.Select"/>: the choices, one per line.</summary>
    public string? Options { get; set; }
    public bool Required { get; set; }
    public int SortOrder { get; set; }

    public virtual Business Business { get; set; } = null!;
}
