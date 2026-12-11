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
    /// <summary>When the project is due to finish.</summary>
    public DateTime? EndDateUtc { get; set; }

    /// <summary>When it was marked Completed. Set automatically; cleared if it reopens.</summary>
    public DateTime? CompletedAtUtc { get; set; }

    public virtual Business Business { get; set; } = null!;
    public virtual OrgUnit? Unit { get; set; }
}
