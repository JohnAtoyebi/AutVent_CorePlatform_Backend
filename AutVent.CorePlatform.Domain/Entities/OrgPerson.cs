using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

public class OrgPerson : BaseEntity
{
    public long BusinessId { get; set; }
    public string FullName { get; set; } = string.Empty;

    /// <summary>Their title or position in the organization, e.g. "Programme Coordinator" or "Dr.".</summary>
    public string? Title { get; set; }
    public string? Occupation { get; set; }
    public string? Address { get; set; }
    public DateTime? DateOfBirth { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public OrgPersonRole Role { get; set; } = OrgPersonRole.Member;
    public OrgRecordStatus Status { get; set; } = OrgRecordStatus.Active;
    public OrgMembershipStatus? MembershipStatus { get; set; }
    public string? Tags { get; set; }
    public string? Notes { get; set; }

    /// <summary>Answers to the organization's custom fields: a JSON object of field id to value.</summary>
    public string? CustomFieldsJson { get; set; }

    public virtual Business Business { get; set; } = null!;
}
