using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

public class OrgProject : BaseEntity
{
    public long BusinessId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public OrgProjectStatus Status { get; set; } = OrgProjectStatus.Planned;
    public long? UnitId { get; set; }
    public DateTime? StartDateUtc { get; set; }
    public DateTime? EndDateUtc { get; set; }

    public virtual Business Business { get; set; } = null!;
    public virtual OrgUnit? Unit { get; set; }
}
